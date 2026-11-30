using System.Globalization;
using ControleFinanceiro.Core.Abstracoes;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace ControleFinanceiro.Apresentacao.ViewModels;

/// <summary>Monta séries e eixos do LiveCharts a partir dos dados de relatório.</summary>
public static class Graficos
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    public static readonly SKColor CorReceita = SKColor.Parse("#16A34A");
    public static readonly SKColor CorDespesa = SKColor.Parse("#EF4444");
    public static readonly SKColor CorSaldo = SKColor.Parse("#2563EB");
    private static readonly SKColor CorTexto = SKColor.Parse("#64748B");
    private static readonly SKColor CorGrade = SKColor.Parse("#E2E8F0");

    public static string Moeda(double valor) => valor.ToString("C0", PtBr);

    private static string NomeMes(DateOnly mes) =>
        PtBr.DateTimeFormat.GetAbbreviatedMonthName(mes.Month).TrimEnd('.') + "/" + mes.ToString("yy");

    public static ISeries[] ReceitasDespesas(IReadOnlyList<TotalMensal> meses) =>
    [
        new ColumnSeries<double>
        {
            Name = "Receitas",
            Values = meses.Select(m => (double)m.Receitas).ToArray(),
            Fill = new SolidColorPaint(CorReceita),
            MaxBarWidth = 26,
            Rx = 4,
            Ry = 4,
            YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        },
        new ColumnSeries<double>
        {
            Name = "Despesas",
            Values = meses.Select(m => (double)m.Despesas).ToArray(),
            Fill = new SolidColorPaint(CorDespesa),
            MaxBarWidth = 26,
            Rx = 4,
            Ry = 4,
            YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        },
    ];

    public static ISeries[] Saldo(IReadOnlyList<SaldoNaData> saldos) =>
    [
        new LineSeries<double>
        {
            Name = "Saldo",
            Values = saldos.Select(s => (double)s.Saldo).ToArray(),
            Stroke = new SolidColorPaint(CorSaldo, 3),
            Fill = new SolidColorPaint(CorSaldo.WithAlpha(30)),
            GeometryStroke = new SolidColorPaint(CorSaldo, 3),
            GeometryFill = new SolidColorPaint(SKColors.White),
            GeometrySize = 9,
            LineSmoothness = 0.4,
            YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        },
    ];

    public static readonly SKColor CorPatrimonio = SKColor.Parse("#7C3AED");
    public static readonly SKColor CorPrevisao = SKColor.Parse("#F59E0B");

    /// <summary>Saldo das contas e patrimônio líquido (saldo menos dívida nos cartões) no fim de cada mês.</summary>
    public static ISeries[] SaldoEPatrimonio(IReadOnlyList<SaldoNaData> saldos, IReadOnlyList<PatrimonioNaData> patrimonio) =>
    [
        .. Saldo(saldos),
        Linha("Patrimônio líquido", patrimonio.Select(p => (double)p.Patrimonio), CorPatrimonio, preencher: false),
    ];

    /// <summary>Saldo previsto no fim de cada mês, com as entradas e saídas previstas em barras discretas.</summary>
    public static ISeries[] Previsao(IReadOnlyList<PontoPrevisao> pontos) =>
    [
        new ColumnSeries<double>
        {
            Name = "Entradas previstas",
            Values = pontos.Select(p => (double)p.Entradas).ToArray(),
            Fill = new SolidColorPaint(CorReceita.WithAlpha(110)),
            MaxBarWidth = 18, Rx = 3, Ry = 3,
            YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        },
        new ColumnSeries<double>
        {
            Name = "Saídas previstas",
            Values = pontos.Select(p => (double)p.Saidas).ToArray(),
            Fill = new SolidColorPaint(CorDespesa.WithAlpha(110)),
            MaxBarWidth = 18, Rx = 3, Ry = 3,
            YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        },
        Linha("Saldo previsto", pontos.Select(p => (double)p.Saldo), CorPrevisao, preencher: false),
    ];

    private static LineSeries<double> Linha(string nome, IEnumerable<double> valores, SKColor cor, bool preencher) => new()
    {
        Name = nome,
        Values = valores.ToArray(),
        Stroke = new SolidColorPaint(cor, 3),
        Fill = preencher ? new SolidColorPaint(cor.WithAlpha(30)) : null,
        GeometryStroke = new SolidColorPaint(cor, 3),
        GeometryFill = new SolidColorPaint(SKColors.White),
        GeometrySize = 9,
        LineSmoothness = 0.4,
        YToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
    };

    public static ISeries[] PorCategoria(IReadOnlyList<TotalCategoria> categorias, int maximo = 8)
    {
        var principais = categorias.Take(maximo).ToList();
        var outros = categorias.Skip(maximo).Sum(c => c.Total);
        if (outros > 0) principais.Add(new TotalCategoria("Outras", "#CBD5E1", outros));

        return principais.Select(c => (ISeries)new PieSeries<double>
        {
            Name = c.Categoria,
            Values = [(double)c.Total],
            Fill = new SolidColorPaint(SKColor.Parse(c.Cor)),
            Stroke = new SolidColorPaint(SKColors.White, 2),
            InnerRadius = 60,
            HoverPushout = 6,
            ToolTipLabelFormatter = p => Moeda(p.Coordinate.PrimaryValue),
        }).ToArray();
    }

    public static Axis[] EixoMeses(IEnumerable<DateOnly> meses) =>
    [
        new Axis
        {
            Labels = meses.Select(NomeMes).ToArray(),
            LabelsPaint = new SolidColorPaint(CorTexto),
            TextSize = 12,
            SeparatorsPaint = null,
        },
    ];

    /// <param name="iniciarEmZero">Receitas/despesas nunca são negativas; o saldo pode ser.</param>
    public static Axis[] EixoValores(bool iniciarEmZero = true) =>
    [
        new Axis
        {
            // Sem dados, o eixo iria de -1 a 1 e os rótulos arredondados se repetiriam ("R$ 0", "-R$ 0").
            MinLimit = iniciarEmZero ? 0 : null,
            MinStep = 1,
            Labeler = Moeda,
            LabelsPaint = new SolidColorPaint(CorTexto),
            TextSize = 12,
            SeparatorsPaint = new SolidColorPaint(CorGrade, 1),
        },
    ];
}
