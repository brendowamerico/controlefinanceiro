using System.Globalization;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Resumos;

/// <summary>Uma categoria de despesa no relatório do mês, comparada com o mês anterior.</summary>
public sealed record CategoriaRelatorio(string Categoria, string Cor, decimal Total, decimal MesAnterior, double Fracao)
{
    /// <summary>"+12%", "−8%", "nova" (não teve gasto no mês anterior) ou "=".</summary>
    public string Variacao => RelatorioMes.Variacao(Total, MesAnterior);

    public bool Subiu => Total > MesAnterior;
}

/// <summary>Um dos maiores gastos do mês.</summary>
public sealed record GastoRelatorio(DateOnly Data, string Descricao, string Categoria, decimal Valor);

/// <summary>
/// Relatório do mês (celular, e o PDF dele): entradas, saídas e resultado comparados com o mês anterior, os gastos
/// por categoria e os maiores gastos. Os totais seguem o Início (sem pendentes, transferências nem movimentações internas).
/// </summary>
public sealed record RelatorioMes(
    DateOnly Mes,
    decimal Receitas,
    decimal Despesas,
    decimal ReceitasAnterior,
    decimal DespesasAnterior,
    decimal SaldoContas,
    IReadOnlyList<CategoriaRelatorio> Categorias,
    IReadOnlyList<GastoRelatorio> MaioresGastos)
{
    private static readonly CultureInfo Br = new("pt-BR");

    public decimal Resultado => Receitas - Despesas;
    public decimal ResultadoAnterior => ReceitasAnterior - DespesasAnterior;

    /// <summary>"dezembro de 2026".</summary>
    public string Titulo => Mes.ToString("MMMM 'de' yyyy", Br);

    public string NomeMesAnterior => Mes.AddMonths(-1).ToString("MMMM", Br);

    /// <summary>"Você gastou 12% a mais que em novembro." (ou a menos, ou o mesmo).</summary>
    public string ComparacaoDespesas => DespesasAnterior == 0
        ? Despesas == 0 ? "Nenhum gasto neste mês nem no anterior." : $"Sem gastos em {NomeMesAnterior} para comparar."
        : Despesas == DespesasAnterior
            ? $"Você gastou o mesmo que em {NomeMesAnterior}."
            : $"Você gastou {Math.Abs((double)((Despesas - DespesasAnterior) / DespesasAnterior)):P0} a {(Despesas > DespesasAnterior ? "mais" : "menos")} que em {NomeMesAnterior}.";

    /// <summary>"Sobrou R$ 350,00" ou "Faltou R$ 120,00".</summary>
    public string ResultadoTexto => Resultado >= 0 ? $"Sobrou {Resultado.ToString("C", Br)}" : $"Faltou {(-Resultado).ToString("C", Br)}";

    public static string Variacao(decimal atual, decimal anterior)
    {
        if (anterior == 0) return atual == 0 ? "=" : "nova";
        if (atual == anterior) return "=";
        var pct = (double)((atual - anterior) / anterior);
        return (pct > 0 ? "+" : "−") + Math.Abs(pct).ToString("P0", Br).Replace(" ", string.Empty);
    }

    public const int MaximoCategorias = 8;
    public const int MaximoGastos = 5;

    public static RelatorioMes Montar(
        DateOnly mes,
        ResumoMensal resumo,
        ResumoMensal anterior,
        IReadOnlyList<TotalCategoria> despesasPorCategoria,
        IReadOnlyList<TotalCategoria> despesasAnteriores,
        IEnumerable<Transacao> transacoesDoMes)
    {
        var maior = despesasPorCategoria.Select(c => c.Total).DefaultIfEmpty(0).Max();
        var categorias = despesasPorCategoria
            .OrderByDescending(c => c.Total)
            .Take(MaximoCategorias)
            .Select(c => new CategoriaRelatorio(c.Categoria, c.Cor, c.Total,
                despesasAnteriores.FirstOrDefault(a => a.Categoria == c.Categoria)?.Total ?? 0,
                maior == 0 ? 0 : (double)(c.Total / maior)))
            .ToList();

        var gastos = transacoesDoMes
            .Where(t => t is { Tipo: TipoTransacao.Despesa, TransferenciaId: null } && t.Situacao != SituacaoTransacao.Pendente &&
                        t.ContaComoReceitaOuDespesa)
            .OrderByDescending(t => t.Valor)
            .Take(MaximoGastos)
            .Select(t => new GastoRelatorio(t.Data, t.Descricao, t.Categoria?.Nome ?? "Sem categoria", t.Valor))
            .ToList();

        return new RelatorioMes(mes, resumo.Receitas, resumo.Despesas, anterior.Receitas, anterior.Despesas, resumo.SaldoContas,
            categorias, gastos);
    }

    /// <summary>Busca tudo nos serviços e monta o relatório.</summary>
    public static async Task<RelatorioMes> GerarAsync(IRelatorioService relatorios, ITransacaoService transacoes, DateOnly mes)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var inicioAnterior = inicio.AddMonths(-1);

        var resumo = await relatorios.ResumoDoMesAsync(inicio);
        var anterior = await relatorios.ResumoDoMesAsync(inicioAnterior);
        var categorias = await relatorios.DespesasPorCategoriaAsync(inicio, fim);
        var categoriasAnteriores = await relatorios.DespesasPorCategoriaAsync(inicioAnterior, inicio.AddDays(-1));
        var doMes = await transacoes.ListarAsync(new FiltroTransacoes(inicio, fim, Tipo: TipoTransacao.Despesa));
        return Montar(inicio, resumo, anterior, categorias, categoriasAnteriores, doMes);
    }
}
