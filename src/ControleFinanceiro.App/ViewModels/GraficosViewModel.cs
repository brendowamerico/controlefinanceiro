using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;

namespace ControleFinanceiro.App.ViewModels;

public partial class GraficosViewModel(INotificacao notificacao, IRelatorioService relatorios) : PaginaViewModel(notificacao)
{
    public IReadOnlyList<int> Periodos { get; } = [3, 6, 12];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodoDescricao))]
    private DateOnly _mesFinal = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodoDescricao))]
    private int _meses = 6;

    [ObservableProperty] private ISeries[] _seriesMensal = [];
    [ObservableProperty] private ISeries[] _seriesSaldo = [];
    [ObservableProperty] private ISeries[] _seriesDespesas = [];
    [ObservableProperty] private ISeries[] _seriesReceitas = [];
    [ObservableProperty] private Axis[] _eixoMeses = [];
    [ObservableProperty] private Axis[] _eixoValores = Graficos.EixoValores();
    [ObservableProperty] private Axis[] _eixoSaldo = Graficos.EixoValores(iniciarEmZero: false);
    [ObservableProperty] private IReadOnlyList<ItemRanking> _rankingDespesas = [];
    [ObservableProperty] private decimal _totalReceitas;
    [ObservableProperty] private decimal _totalDespesas;
    [ObservableProperty] private decimal _mediaDespesas;

    public decimal Resultado => TotalReceitas - TotalDespesas;
    public string PeriodoDescricao => $"{MesFinal.AddMonths(-(Meses - 1)):MMM/yyyy} a {MesFinal:MMM/yyyy}";

    partial void OnMesesChanged(int value) => _ = CarregarAsync();

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var inicio = MesFinal.AddMonths(-(Meses - 1));
        var fim = MesFinal.AddMonths(1).AddDays(-1);

        var evolucao = await relatorios.EvolucaoMensalAsync(MesFinal, Meses);
        SeriesMensal = Graficos.ReceitasDespesas(evolucao);
        EixoMeses = Graficos.EixoMeses(evolucao.Select(e => e.Mes));
        SeriesSaldo = Graficos.Saldo(await relatorios.EvolucaoSaldoAsync(MesFinal, Meses));

        var despesas = await relatorios.DespesasPorCategoriaAsync(inicio, fim);
        SeriesDespesas = Graficos.PorCategoria(despesas);
        var receitas = await relatorios.ReceitasPorCategoriaAsync(inicio, fim);
        SeriesReceitas = Graficos.PorCategoria(receitas);

        TotalReceitas = evolucao.Sum(e => e.Receitas);
        TotalDespesas = evolucao.Sum(e => e.Despesas);
        MediaDespesas = Meses == 0 ? 0 : TotalDespesas / Meses;
        OnPropertyChanged(nameof(Resultado));

        RankingDespesas = MontarRanking(despesas);
        RankingReceitas = MontarRanking(receitas);
    });

    [ObservableProperty] private IReadOnlyList<ItemRanking> _rankingReceitas = [];

    private static List<ItemRanking> MontarRanking(IReadOnlyList<TotalCategoria> categorias)
    {
        var total = categorias.Sum(c => c.Total);
        var maior = categorias.FirstOrDefault()?.Total ?? 0;
        return categorias
            .Select(c => new ItemRanking(c,
                maior == 0 ? 0 : (double)(c.Total / maior) * 100,
                total == 0 ? 0 : (double)(c.Total / total)))
            .ToList();
    }


    [RelayCommand]
    private Task PeriodoAnterior()
    {
        MesFinal = MesFinal.AddMonths(-Meses);
        return CarregarAsync();
    }

    [RelayCommand]
    private Task ProximoPeriodo()
    {
        MesFinal = MesFinal.AddMonths(Meses);
        return CarregarAsync();
    }
}

/// <summary>Linha do ranking de categorias: largura relativa da barra (0–100) e participação no total.</summary>
public sealed record ItemRanking(TotalCategoria Categoria, double Largura, double Participacao);
