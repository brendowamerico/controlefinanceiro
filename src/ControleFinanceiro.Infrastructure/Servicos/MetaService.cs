using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>Metas de economia; o progresso vem do saldo atual da conta vinculada ou do valor guardado informado.</summary>
public sealed class MetaService(IDbContextFactory<AppDbContext> fabrica, IContaService contas, TimeProvider relogio) : IMetaService
{
    public async Task<IReadOnlyList<SituacaoMeta>> ListarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var metas = await db.Metas.AsNoTracking().Include(m => m.Conta).ToListAsync();
        if (metas.Count == 0) return [];

        var saldos = (await contas.ListarComSaldoAsync()).ToDictionary(c => c.Conta.Id, c => c.Saldo);
        var hoje = DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);

        return metas
            .Select(m => new SituacaoMeta(m, m.ContaId is { } contaId ? saldos.GetValueOrDefault(contaId) : m.ValorGuardado, hoje))
            .OrderBy(s => s.Concluida)
            .ThenBy(s => s.Meta.DataAlvo ?? DateOnly.MaxValue)
            .ThenBy(s => s.Meta.Nome)
            .ToList();
    }

    public async Task SalvarAsync(Meta meta)
    {
        if (string.IsNullOrWhiteSpace(meta.Nome)) throw new RegraNegocioException("Informe o nome da meta.");
        if (meta.ValorAlvo <= 0) throw new RegraNegocioException("O valor da meta deve ser maior que zero.");
        if (meta.ValorGuardado < 0) throw new RegraNegocioException("O valor guardado não pode ser negativo.");

        await using var db = await fabrica.CreateDbContextAsync();
        meta.Nome = meta.Nome.Trim();
        meta.Conta = null;
        if (meta.ContaId is not null) meta.ValorGuardado = 0; // com conta vinculada, o progresso é o saldo dela
        db.Entry(meta).State = meta.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await db.Metas.Where(m => m.Id == id).ExecuteDeleteAsync();
    }
}
