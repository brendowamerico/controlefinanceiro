using System.Globalization;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Backups do banco SQLite usando a API de backup do próprio SQLite: a cópia é consistente
/// mesmo com o aplicativo aberto (inclui o que ainda está no arquivo -wal).
/// </summary>
public sealed partial class BackupService(IDbContextFactory<AppDbContext> fabrica, string caminhoBanco, TimeProvider relogio) : IBackupService
{
    private const string FormatoData = "yyyy-MM-dd_HHmmss";

    /// <summary>Quantos backups automáticos de cada tipo são mantidos. Os manuais não têm limite.</summary>
    private static readonly IReadOnlyDictionary<TipoBackup, int> Limites = new Dictionary<TipoBackup, int>
    {
        [TipoBackup.Diario] = 10,
        [TipoBackup.AntesDaAtualizacao] = 5,
        [TipoBackup.AntesDeRestaurar] = 5,
    };

    private static readonly IReadOnlyDictionary<TipoBackup, string> Sufixos = new Dictionary<TipoBackup, string>
    {
        [TipoBackup.Diario] = "diario",
        [TipoBackup.AntesDaAtualizacao] = "atualizacao",
        [TipoBackup.AntesDeRestaurar] = "restauracao",
        [TipoBackup.Manual] = "manual",
    };

    // financas_2026-11-27_143005_diario.db (com "-2", "-3"... se dois backups caírem no mesmo segundo)
    [GeneratedRegex(@"^financas_(?<data>\d{4}-\d{2}-\d{2}_\d{6})_(?<tipo>[a-z]+)(-\d+)?\.db$")]
    private static partial Regex NomeBackup();

    public string PastaBackups { get; } = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(caminhoBanco))!, "backups");

    private DateTime Agora => relogio.GetLocalNow().DateTime;

    public async Task<Backup> CriarAsync(TipoBackup tipo)
    {
        if (!File.Exists(caminhoBanco)) throw new RegraNegocioException("Ainda não há banco de dados para copiar.");

        Directory.CreateDirectory(PastaBackups);
        var agora = Agora;
        var destino = NomeLivre($"financas_{agora.ToString(FormatoData, CultureInfo.InvariantCulture)}_{Sufixos[tipo]}");

        // Grava num temporário e só depois renomeia: um backup interrompido nunca aparece na lista.
        var temporario = destino + ".tmp";
        await Task.Run(() => Copiar(ConexaoBanco(), temporario));
        File.Move(temporario, destino);

        AplicarLimite(tipo);
        return new Backup(destino, agora, tipo, new FileInfo(destino).Length);
    }

    public async Task<Backup?> CriarDiarioSeNecessarioAsync()
    {
        if (!File.Exists(caminhoBanco)) return null;
        var hoje = Agora.Date;
        return Listar().Any(b => b.CriadoEm.Date == hoje) ? null : await CriarAsync(TipoBackup.Diario);
    }

    public IReadOnlyList<Backup> Listar()
    {
        if (!Directory.Exists(PastaBackups)) return [];

        return Directory.EnumerateFiles(PastaBackups, "financas_*.db")
            .Select(Interpretar)
            .OfType<Backup>()
            .OrderByDescending(b => b.CriadoEm)
            .ThenByDescending(b => b.NomeArquivo, StringComparer.Ordinal)
            .ToList();
    }

    public async Task SalvarCopiaAsync(string destino)
    {
        if (Path.GetFullPath(destino).Equals(Path.GetFullPath(caminhoBanco), StringComparison.OrdinalIgnoreCase))
            throw new RegraNegocioException("Escolha um arquivo diferente do banco em uso.");

        var temporario = destino + ".tmp";
        await Task.Run(() => Copiar(ConexaoBanco(), temporario));
        File.Move(temporario, destino, overwrite: true);
    }

    public async Task RestaurarAsync(string arquivo)
    {
        if (!File.Exists(arquivo)) throw new RegraNegocioException("Arquivo de backup não encontrado.");
        await ValidarAsync(arquivo);

        // Rede de segurança: os dados atuais viram um backup antes de serem substituídos.
        await CriarAsync(TipoBackup.AntesDeRestaurar);

        await Task.Run(() =>
        {
            using var origem = new SqliteConnection($"Data Source={arquivo};Mode=ReadOnly;Pooling=False");
            using var destino = new SqliteConnection(ConexaoBanco());
            origem.Open();
            destino.Open();
            origem.BackupDatabase(destino);
        });

        // Conexões abertas guardam páginas do banco antigo; o backup pode ser de uma versão anterior da estrutura.
        SqliteConnection.ClearAllPools();
        await InicializadorBanco.InicializarAsync(fabrica, this);
    }

    /// <summary>Confere se o arquivo é um banco deste aplicativo, íntegro e de uma versão que ele conhece.</summary>
    private async Task ValidarAsync(string arquivo)
    {
        List<string> migracoes;
        try
        {
            await using var conexao = new SqliteConnection($"Data Source={arquivo};Mode=ReadOnly;Pooling=False");
            await conexao.OpenAsync();

            var integridade = await Escalar(conexao, "PRAGMA quick_check;");
            if (!string.Equals(integridade, "ok", StringComparison.OrdinalIgnoreCase))
                throw new RegraNegocioException("O arquivo de backup está danificado e não pode ser restaurado.");

            var tabelas = await Escalar(conexao,
                "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('__EFMigrationsHistory', 'Transacoes', 'Categorias', 'Contas');");
            if (tabelas != "4")
                throw new RegraNegocioException("O arquivo escolhido não é um backup do Controle Financeiro.");

            migracoes = [];
            await using var comando = conexao.CreateCommand();
            comando.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";
            await using var leitor = await comando.ExecuteReaderAsync();
            while (await leitor.ReadAsync()) migracoes.Add(leitor.GetString(0));
        }
        catch (SqliteException)
        {
            throw new RegraNegocioException("O arquivo escolhido não é um banco de dados válido.");
        }

        await using var db = await fabrica.CreateDbContextAsync();
        var conhecidas = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        if (migracoes.Any(m => !conhecidas.Contains(m)))
            throw new RegraNegocioException("Este backup é de uma versão mais nova do aplicativo. Atualize o aplicativo antes de restaurá-lo.");
    }

    private static async Task<string?> Escalar(SqliteConnection conexao, string sql)
    {
        await using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        return (await comando.ExecuteScalarAsync())?.ToString();
    }

    private string ConexaoBanco() => $"Data Source={caminhoBanco}";

    private static void Copiar(string conexaoOrigem, string arquivoDestino)
    {
        if (File.Exists(arquivoDestino)) File.Delete(arquivoDestino);

        using var origem = new SqliteConnection(conexaoOrigem);
        using var destino = new SqliteConnection($"Data Source={arquivoDestino};Pooling=False");
        origem.Open();
        destino.Open();
        origem.BackupDatabase(destino);
    }

    private string NomeLivre(string nomeBase)
    {
        var caminho = Path.Combine(PastaBackups, nomeBase + ".db");
        for (var i = 2; File.Exists(caminho); i++)
            caminho = Path.Combine(PastaBackups, $"{nomeBase}-{i}.db");
        return caminho;
    }

    private static Backup? Interpretar(string caminho)
    {
        var nome = NomeBackup().Match(Path.GetFileName(caminho));
        if (!nome.Success) return null;

        var sufixo = nome.Groups["tipo"].Value;
        var tipo = Sufixos.FirstOrDefault(s => s.Value == sufixo);
        if (tipo.Value is null) return null;
        if (!DateTime.TryParseExact(nome.Groups["data"].Value, FormatoData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
            return null;

        return new Backup(caminho, data, tipo.Key, new FileInfo(caminho).Length);
    }

    /// <summary>Apaga os backups automáticos mais antigos além do limite do tipo.</summary>
    private void AplicarLimite(TipoBackup tipo)
    {
        if (!Limites.TryGetValue(tipo, out var limite)) return;

        foreach (var antigo in Listar().Where(b => b.Tipo == tipo).Skip(limite))
        {
            try
            {
                File.Delete(antigo.Caminho);
            }
            catch (IOException)
            {
                // Arquivo em uso (ex.: aberto em outro programa): fica para a próxima limpeza.
            }
        }
    }
}
