using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>Conexão direta ao SQLite usada pela sincronização (as tabelas Sync* não fazem parte do modelo do EF).</summary>
internal sealed class ConexaoSync : IDisposable
{
    private readonly AppDbContext _db;
    private SqliteTransaction? _transacao;

    private ConexaoSync(AppDbContext db)
    {
        _db = db;
        Conexao = (SqliteConnection)db.Database.GetDbConnection();
        Conexao.Open();
        Executar("PRAGMA foreign_keys = ON"); // exclusões em cascata iguais às do aparelho de origem
    }

    public SqliteConnection Conexao { get; }

    public static ConexaoSync Abrir(IDbContextFactory<AppDbContext> fabrica) => new(fabrica.CreateDbContext());

    public void Iniciar() => _transacao = Conexao.BeginTransaction(deferred: false);

    public void Confirmar()
    {
        _transacao?.Commit();
        _transacao = null;
    }

    public SqliteCommand Comando(string sql, params (string Nome, object? Valor)[] parametros)
    {
        var comando = Conexao.CreateCommand();
        comando.CommandText = sql;
        comando.Transaction = _transacao;
        foreach (var (nome, valor) in parametros)
            comando.Parameters.AddWithValue(nome, valor ?? DBNull.Value);
        return comando;
    }

    public int Executar(string sql, params (string Nome, object? Valor)[] parametros)
    {
        using var comando = Comando(sql, parametros);
        return comando.ExecuteNonQuery();
    }

    public object? Escalar(string sql, params (string Nome, object? Valor)[] parametros)
    {
        using var comando = Comando(sql, parametros);
        var valor = comando.ExecuteScalar();
        return valor is DBNull ? null : valor;
    }

    public List<object?[]> Consultar(string sql, params (string Nome, object? Valor)[] parametros)
    {
        using var comando = Comando(sql, parametros);
        using var leitor = comando.ExecuteReader();
        var linhas = new List<object?[]>();
        while (leitor.Read())
        {
            var valores = new object?[leitor.FieldCount];
            for (var i = 0; i < leitor.FieldCount; i++) valores[i] = leitor.IsDBNull(i) ? null : leitor.GetValue(i);
            linhas.Add(valores);
        }

        return linhas;
    }

    public string? LerEstado(string chave) => Escalar("SELECT \"Valor\" FROM \"SyncEstado\" WHERE \"Chave\" = $c", ("$c", chave)) as string;

    public void GravarEstado(string chave, string valor) =>
        Executar("INSERT OR REPLACE INTO \"SyncEstado\" (\"Chave\", \"Valor\") VALUES ($c, $v)", ("$c", chave), ("$v", valor));

    public void Dispose()
    {
        _transacao?.Dispose();
        _db.Dispose();
    }
}
