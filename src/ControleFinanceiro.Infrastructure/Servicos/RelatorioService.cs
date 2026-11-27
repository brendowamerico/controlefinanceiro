using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Indicadores e séries para dashboard e gráficos. Os valores são agregados em memória:
/// o SQLite não agrega <see cref="decimal"/> com precisão e o volume de dados pessoal é pequeno.
/// Pagamentos de fatura não contam como despesa (as compras do cartão já contam) e movimentações internas
/// (aplicação/resgate de investimento, transferência entre contas próprias) não contam como receita nem despesa —
/// elas só aparecem no saldo e no total informativo de <see cref="MovimentacoesInternasAsync"/>.
/// </summary>
public sealed partial class RelatorioService(
    IDbContextFactory<AppDbContext> fabrica,
    IContaService contas,
    ICartaoService cartoes,
    TimeProvider relogio) : IRelatorioService
{
    private const string SemCategoria = "Sem categoria";
    private const string CorSemCategoria = "#CBD5E1";

    public async Task<ResumoMensal> ResumoDoMesAsync(DateOnly mes)
    {
        var (inicio, fim) = Intervalo(mes);
        var movimentos = await CarregarAsync(inicio, fim);

        var realizados = movimentos.Where(m => m.Situacao != SituacaoTransacao.Pendente).ToList();
        var receitas = realizados.Where(m => m.Tipo == TipoTransacao.Receita).Sum(m => m.Valor);
        var despesas = realizados.Where(m => m.Tipo == TipoTransacao.Despesa).Sum(m => m.Valor);
        var pendentes = movimentos.Where(m => m.Situacao == SituacaoTransacao.Pendente && m.Tipo == TipoTransacao.Despesa).Sum(m => m.Valor);

        var saldoContas = (await contas.ListarComSaldoAsync()).Where(c => c.Conta.Ativa).Sum(c => c.Saldo);
        var faturas = (await cartoes.ListarComResumoAsync()).Sum(c => c.FaturaAtual);

        return new ResumoMensal(saldoContas, receitas, despesas, pendentes, faturas);
    }

    public Task<IReadOnlyList<TotalCategoria>> DespesasPorCategoriaAsync(DateOnly inicio, DateOnly fim) =>
        PorCategoriaAsync(inicio, fim, TipoTransacao.Despesa);

    public Task<IReadOnlyList<TotalCategoria>> ReceitasPorCategoriaAsync(DateOnly inicio, DateOnly fim) =>
        PorCategoriaAsync(inicio, fim, TipoTransacao.Receita);

    public async Task<IReadOnlyList<TotalMensal>> EvolucaoMensalAsync(DateOnly mesFinal, int meses)
    {
        var primeiroMes = PrimeiroDia(mesFinal).AddMonths(-(meses - 1));
        var (_, fim) = Intervalo(mesFinal);
        var movimentos = (await CarregarAsync(primeiroMes, fim))
            .Where(m => m.Situacao != SituacaoTransacao.Pendente)
            .ToList();

        return Enumerable.Range(0, meses)
            .Select(i => primeiroMes.AddMonths(i))
            .Select(mes =>
            {
                var doMes = movimentos.Where(m => m.Data.Year == mes.Year && m.Data.Month == mes.Month).ToList();
                return new TotalMensal(mes,
                    doMes.Where(m => m.Tipo == TipoTransacao.Receita).Sum(m => m.Valor),
                    doMes.Where(m => m.Tipo == TipoTransacao.Despesa).Sum(m => m.Valor));
            })
            .ToList();
    }

    public async Task<IReadOnlyList<SaldoNaData>> EvolucaoSaldoAsync(DateOnly mesFinal, int meses)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var saldoInicial = (await db.Contas.AsNoTracking().Where(c => c.Ativa).Select(c => c.SaldoInicial).ToListAsync()).Sum();
        var movimentos = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId != null && t.Conta!.Ativa && t.Situacao != SituacaoTransacao.Pendente)
            .Select(t => new { t.Data, t.Valor, t.Tipo })
            .ToListAsync();

        var primeiroMes = PrimeiroDia(mesFinal).AddMonths(-(meses - 1));
        return Enumerable.Range(0, meses)
            .Select(i => Intervalo(primeiroMes.AddMonths(i)).Fim)
            .Select(fimMes => new SaldoNaData(fimMes, saldoInicial + movimentos
                .Where(m => m.Data <= fimMes)
                .Sum(m => m.Tipo == TipoTransacao.Receita ? m.Valor : -m.Valor)))
            .ToList();
    }

    private async Task<IReadOnlyList<TotalCategoria>> PorCategoriaAsync(DateOnly inicio, DateOnly fim, TipoTransacao tipo)
    {
        var movimentos = await CarregarAsync(inicio, fim);
        return movimentos
            .Where(m => m.Tipo == tipo && m.Situacao != SituacaoTransacao.Pendente)
            .GroupBy(m => (Nome: m.Categoria ?? SemCategoria, Cor: m.Cor ?? CorSemCategoria))
            .Select(g => new TotalCategoria(g.Key.Nome, g.Key.Cor, g.Sum(m => m.Valor)))
            .OrderByDescending(t => t.Total)
            .ToList();
    }

    public async Task<TotalInterno> MovimentacoesInternasAsync(DateOnly inicio, DateOnly fim)
    {
        var internos = (await CarregarAsync(inicio, fim, internas: true))
            .Where(m => m.Situacao != SituacaoTransacao.Pendente)
            .ToList();
        return new TotalInterno(
            internos.Where(m => m.Tipo == TipoTransacao.Receita).Sum(m => m.Valor),
            internos.Where(m => m.Tipo == TipoTransacao.Despesa).Sum(m => m.Valor));
    }

    private sealed record Movimento(DateOnly Data, decimal Valor, TipoTransacao Tipo, SituacaoTransacao Situacao, string? Categoria, string? Cor);

    /// <summary>
    /// Transações do período, sem pagamentos de fatura. Por padrão traz só receitas/despesas;
    /// com <paramref name="internas"/> = true traz só as movimentações internas.
    /// </summary>
    private async Task<List<Movimento>> CarregarAsync(DateOnly inicio, DateOnly fim, bool internas = false)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking()
            .Where(t => t.Data >= inicio && t.Data <= fim && t.PagamentoFaturaCartaoId == null)
            .Where(t => t.CartaoCreditoId != null || t.Conta!.Ativa)
            .Where(t => ((t.Categoria != null && t.Categoria.MovimentacaoInterna) ||
                         (t.Subcategoria != null && t.Subcategoria.MovimentacaoInterna)) == internas)
            .Select(t => new Movimento(t.Data, t.Valor, t.Tipo, t.Situacao,
                t.Categoria != null ? t.Categoria.Nome : null,
                t.Categoria != null ? t.Categoria.Cor : null))
            .ToListAsync();
    }

    private static DateOnly PrimeiroDia(DateOnly data) => new(data.Year, data.Month, 1);

    private static (DateOnly Inicio, DateOnly Fim) Intervalo(DateOnly mes)
    {
        var inicio = PrimeiroDia(mes);
        return (inicio, inicio.AddMonths(1).AddDays(-1));
    }
}
