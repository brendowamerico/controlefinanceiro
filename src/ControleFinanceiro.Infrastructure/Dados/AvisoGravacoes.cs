using System.Data.Common;
using ControleFinanceiro.Core;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ControleFinanceiro.Infrastructure.Dados;

/// <summary>
/// Avisa (<see cref="AlteracoesLocais"/>) quando um comando do EF altera linhas sem passar pelo SaveChanges
/// (ex.: ExecuteUpdate/ExecuteDelete em massa). O SaveChanges avisa no próprio <see cref="AppDbContext"/>.
/// </summary>
internal sealed class AvisoGravacoes : DbCommandInterceptor
{
    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        if (result > 0) AlteracoesLocais.Avisar();
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (result > 0) AlteracoesLocais.Avisar();
        return ValueTask.FromResult(result);
    }
}
