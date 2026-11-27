using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Orçamentos mensais por categoria ou subcategoria. As despesas seguem a mesma regra dos relatórios:
/// pela data da compra, sem pagamentos de fatura e sem contas inativas. Categorias de movimentação interna
/// não aceitam orçamento, pois não são despesas.
/// </summary>
public sealed class OrcamentoService(IDbContextFactory<AppDbContext> fabrica) : IOrcamentoService
{
    public async Task<IReadOnlyList<SituacaoOrcamento>> AcompanharAsync(DateOnly mes)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var orcamentos = await db.Orcamentos.AsNoTracking()
            .Include(o => o.Categoria)
            .Include(o => o.Subcategoria)
            .ToListAsync();
        if (orcamentos.Count == 0) return [];

        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var despesas = await DespesasAsync(db, inicio, inicio.AddMonths(1).AddDays(-1));

        return orcamentos
            .Select(o =>
            {
                var doOrcamento = despesas.Where(d => d.CategoriaId == o.CategoriaId &&
                                                      (o.SubcategoriaId is null || d.SubcategoriaId == o.SubcategoriaId)).ToList();
                return new SituacaoOrcamento(o, o.Categoria?.Cor ?? "#CBD5E1",
                    doOrcamento.Where(d => !d.Pendente).Sum(d => d.Valor),
                    doOrcamento.Where(d => d.Pendente).Sum(d => d.Valor));
            })
            .OrderBy(s => s.Orcamento.Categoria?.Nome)
            .ThenBy(s => s.Orcamento.SubcategoriaId is not null)
            .ThenBy(s => s.Orcamento.Subcategoria?.Nome)
            .ToList();
    }

    public async Task<decimal> MediaMensalAsync(int categoriaId, int? subcategoriaId, DateOnly mes, int meses = 3)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var fim = new DateOnly(mes.Year, mes.Month, 1).AddDays(-1);
        var inicio = new DateOnly(mes.Year, mes.Month, 1).AddMonths(-meses);
        var total = (await DespesasAsync(db, inicio, fim))
            .Where(d => !d.Pendente && d.CategoriaId == categoriaId && (subcategoriaId is null || d.SubcategoriaId == subcategoriaId))
            .Sum(d => d.Valor);
        return Math.Round(total / meses, 2);
    }

    public async Task SalvarAsync(Orcamento orcamento)
    {
        if (orcamento.ValorMensal <= 0) throw new RegraNegocioException("O limite mensal deve ser maior que zero.");

        await using var db = await fabrica.CreateDbContextAsync();
        var categoria = await db.Categorias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == orcamento.CategoriaId)
                        ?? throw new RegraNegocioException("Selecione a categoria.");
        if (categoria.Tipo != TipoTransacao.Despesa || categoria.Sistema)
            throw new RegraNegocioException("Orçamentos são para categorias de despesa.");
        if (categoria.MovimentacaoInterna)
            throw new RegraNegocioException($"\"{categoria.Nome}\" é movimentação interna e não conta como despesa; não precisa de orçamento.");

        if (orcamento.SubcategoriaId is { } subcategoriaId)
        {
            var subcategoria = await db.Subcategorias.AsNoTracking().FirstOrDefaultAsync(s => s.Id == subcategoriaId && s.CategoriaId == categoria.Id)
                               ?? throw new RegraNegocioException("A subcategoria não pertence à categoria escolhida.");
            if (subcategoria.MovimentacaoInterna)
                throw new RegraNegocioException($"\"{subcategoria.Nome}\" é movimentação interna e não conta como despesa; não precisa de orçamento.");
        }

        if (await db.Orcamentos.AnyAsync(o => o.Id != orcamento.Id && o.CategoriaId == orcamento.CategoriaId && o.SubcategoriaId == orcamento.SubcategoriaId))
            throw new RegraNegocioException("Já existe um orçamento para esta categoria. Edite o existente.");

        orcamento.Categoria = null;
        orcamento.Subcategoria = null;
        db.Entry(orcamento).State = orcamento.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await db.Orcamentos.Where(o => o.Id == id).ExecuteDeleteAsync();
    }

    private sealed record Despesa(int? CategoriaId, int? SubcategoriaId, decimal Valor, bool Pendente);

    private static async Task<List<Despesa>> DespesasAsync(AppDbContext db, DateOnly inicio, DateOnly fim) =>
        await db.Transacoes.AsNoTracking()
            .Where(t => t.Data >= inicio && t.Data <= fim && t.Tipo == TipoTransacao.Despesa && t.PagamentoFaturaCartaoId == null)
            .Where(t => t.CartaoCreditoId != null || t.Conta!.Ativa)
            .Where(t => (t.Categoria == null || !t.Categoria.MovimentacaoInterna) &&
                        (t.Subcategoria == null || !t.Subcategoria.MovimentacaoInterna))
            .Select(t => new Despesa(t.CategoriaId, t.SubcategoriaId, t.Valor, t.Situacao == SituacaoTransacao.Pendente))
            .ToListAsync();
}
