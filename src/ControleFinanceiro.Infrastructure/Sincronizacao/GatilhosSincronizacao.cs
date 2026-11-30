using System.Text;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>
/// Gatilhos do SQLite que anotam em SyncPendente cada registro criado, alterado ou excluído — inclusive por exclusões
/// em cascata e gravações em massa (ExecuteUpdate/ExecuteDelete), que não passam pelo EF. Só anotam com a
/// sincronização ativa (SyncEstado.Capturar = '1'); ao aplicar alterações de outro aparelho, a captura é desligada.
/// </summary>
public static class GatilhosSincronizacao
{
    /// <summary>Mesmo formato de <see cref="SincronizacaoService.Agora"/>: os selos comparados como texto ficam em ordem.</summary>
    internal const string AgoraSql = "strftime('%Y-%m-%dT%H:%M:%fZ','now')";

    /// <summary>Recria os gatilhos de todas as tabelas sincronizadas (seguro de chamar a cada abertura).</summary>
    public static async Task InstalarAsync(AppDbContext db)
    {
        var mapa = MapaSincronizacao.Criar(db.Model);
        var sql = new StringBuilder();
        const string Ativa = "(SELECT \"Valor\" FROM \"SyncEstado\" WHERE \"Chave\" = 'Capturar') = '1'";

        foreach (var tabela in mapa.Tabelas.Keys)
        {
            // Rede de segurança: registro gravado sem Uid (ex.: SQL de uma migração futura).
            sql.AppendLine($"UPDATE \"{tabela}\" SET \"Uid\" = lower(hex(randomblob(16))) WHERE \"Uid\" IS NULL OR \"Uid\" = '';");

            foreach (var (sufixo, evento, linha, excluido) in new[]
                     {
                         ("ins", "INSERT", "NEW", 0),
                         ("upd", "UPDATE", "NEW", 0),
                         ("del", "DELETE", "OLD", 1),
                     })
            {
                var nome = $"sync_{tabela}_{sufixo}";
                var registro = $"\"Tabela\" = '{tabela}' AND \"Uid\" = {linha}.\"Uid\"";
                sql.AppendLine($"DROP TRIGGER IF EXISTS \"{nome}\";");
                sql.AppendLine(
                    // UPDATE + INSERT se não houver (e não INSERT OR REPLACE: numa cascata o SQLite pode impor ABORT aos
                    // gatilhos). Uma marca de restauração (Excluido = 2) continua valendo se o registro for alterado de novo.
                    $"CREATE TRIGGER \"{nome}\" AFTER {evento} ON \"{tabela}\" WHEN {Ativa} BEGIN " +
                    $"UPDATE \"SyncPendente\" SET \"Excluido\" = CASE WHEN \"Excluido\" = 2 AND {excluido} = 0 THEN 2 ELSE {excluido} END, " +
                    $"\"AlteradoEm\" = {AgoraSql} WHERE {registro}; " +
                    $"INSERT INTO \"SyncPendente\" (\"Tabela\", \"Uid\", \"Excluido\", \"AlteradoEm\") " +
                    $"SELECT '{tabela}', {linha}.\"Uid\", {excluido}, {AgoraSql} WHERE NOT EXISTS (SELECT 1 FROM \"SyncPendente\" WHERE {registro}); END;");
            }
        }

        await db.Database.ExecuteSqlRawAsync(sql.ToString());
    }
}
