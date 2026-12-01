using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Util;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;

namespace ControleFinanceiro.Apresentacao.ViewModels;

public partial class GraficosViewModel(INotificacao notificacao, IDialogos dialogos, IRelatorioService relatorios) : PaginaViewModel(notificacao)
{
    private static readonly DateOnly MesAtual = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>Meses oferecidos nos seletores "De" e "Até": de janeiro, 10 anos atrás, a dezembro do ano que vem.</summary>
    public IReadOnlyList<DateOnly> MesesDisponiveis { get; } = Enumerable
        .Range(0, 13 * 12)
        .Select(i => new DateOnly(MesAtual.Year - 10, 1, 1).AddMonths(i))
        .ToList();

    /// <summary>Evita recarregar duas vezes quando início e fim mudam juntos (setas ou ajuste automático).</summary>
    private bool _ajustandoPeriodo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meses), nameof(PeriodoDescricao), nameof(PeriodoTexto))]
    private DateOnly _mesInicial = MesAtual.AddMonths(-5);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meses), nameof(PeriodoDescricao), nameof(PeriodoTexto))]
    private DateOnly _mesFinal = MesAtual;

    /// <summary>Quantidade de meses do período, contando o inicial e o final.</summary>
    public int Meses => (MesFinal.Year - MesInicial.Year) * 12 + MesFinal.Month - MesInicial.Month + 1;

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

    /// <summary>Aplicações/resgates e transferências entre contas próprias do período, que ficam fora dos totais.</summary>
    [ObservableProperty] private TotalInterno _internos = new(0, 0);

    public decimal Resultado => TotalReceitas - TotalDespesas;
    public string PeriodoDescricao => Meses == 1 ? "1 mês" : $"{Meses} meses";

    /// <summary>"jul/2026 a dez/2026" (ou só o mês, quando o período tem um mês).</summary>
    public string PeriodoTexto => Meses == 1 ? MesAno(MesFinal) : $"{MesAno(MesInicial)} a {MesAno(MesFinal)}";

    /// <summary>"jul/2026" (sem o ponto da abreviação).</summary>
    private static string MesAno(DateOnly mes) => $"{mes.ToString("MMM").TrimEnd('.')}/{mes:yyyy}";

    /// <summary>Receitas e despesas de cada mês com a altura relativa (0–1) ao maior valor, para barras desenhadas sem biblioteca de gráficos.</summary>
    [ObservableProperty] private IReadOnlyList<BarraMensal> _barrasMensais = [];

    /// <summary>Período terminando no mês atual com a quantidade de meses pedida ("3", "6", "12").</summary>
    [RelayCommand]
    private void UltimosMeses(string? meses)
    {
        if (!int.TryParse(meses, out var n) || n < 1) return;
        DefinirPeriodo(MesAtual.AddMonths(1 - n), MesAtual);
    }

    // Se o usuário escolher um início depois do fim (ou o contrário), o outro extremo acompanha.
    partial void OnMesInicialChanged(DateOnly value)
    {
        if (_ajustandoPeriodo) return;
        if (value > MesFinal) DefinirPeriodo(value, value);
        else _ = CarregarAsync();
    }

    partial void OnMesFinalChanged(DateOnly value)
    {
        if (_ajustandoPeriodo) return;
        if (value < MesInicial) DefinirPeriodo(value, value);
        else _ = CarregarAsync();
    }

    /// <summary>Define início e fim juntos e recarrega uma única vez.</summary>
    public void DefinirPeriodo(DateOnly inicio, DateOnly fim)
    {
        _ajustandoPeriodo = true;
        try
        {
            MesInicial = new DateOnly(inicio.Year, inicio.Month, 1);
            MesFinal = new DateOnly(fim.Year, fim.Month, 1);
        }
        finally
        {
            _ajustandoPeriodo = false;
        }

        _ = CarregarAsync();
    }

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        var inicio = MesInicial;
        var fim = MesFinal.AddMonths(1).AddDays(-1);

        // Consulta tudo antes de mexer na tela: se o período mudar no meio, este carregamento é descartado.
        var evolucao = await relatorios.EvolucaoMensalAsync(MesFinal, Meses);
        var saldos = await relatorios.EvolucaoSaldoAsync(MesFinal, Meses);
        var patrimonio = await relatorios.EvolucaoPatrimonioAsync(MesFinal, Meses);
        var despesas = await relatorios.DespesasPorCategoriaAsync(inicio, fim);
        var receitas = await relatorios.ReceitasPorCategoriaAsync(inicio, fim);
        var internos = await relatorios.MovimentacoesInternasAsync(inicio, fim);
        var etiquetas = await relatorios.DespesasPorEtiquetaAsync(inicio, fim);
        var previsao = await relatorios.PrevisaoSaldoAsync(MesesPrevisao);
        ct.ThrowIfCancellationRequested();

        SeriesMensal = Graficos.ReceitasDespesas(evolucao);
        var maiorNoMes = evolucao.Select(e => Math.Max(e.Receitas, e.Despesas)).DefaultIfEmpty(0).Max();
        BarrasMensais = evolucao.Select(e => new BarraMensal(e.Mes, e.Receitas, e.Despesas,
            maiorNoMes == 0 ? 0 : (double)(e.Receitas / maiorNoMes), maiorNoMes == 0 ? 0 : (double)(e.Despesas / maiorNoMes))).ToList();
        EixoMeses = Graficos.EixoMeses(evolucao.Select(e => e.Mes));
        SeriesSaldo = Graficos.SaldoEPatrimonio(saldos, patrimonio);
        PatrimonioAtual = patrimonio.LastOrDefault();
        SeriesDespesas = Graficos.PorCategoria(despesas);
        SeriesReceitas = Graficos.PorCategoria(receitas);

        TotalReceitas = evolucao.Sum(e => e.Receitas);
        TotalDespesas = evolucao.Sum(e => e.Despesas);
        MediaDespesas = Meses == 0 ? 0 : TotalDespesas / Meses;
        OnPropertyChanged(nameof(Resultado));
        Internos = internos;

        RankingDespesas = MontarRanking(despesas);
        RankingReceitas = MontarRanking(receitas);
        Etiquetas = etiquetas;
        AplicarPrevisao(previsao);
    });

    // ---------- Patrimônio, previsão, etiquetas e exportação ----------

    /// <summary>Patrimônio no fim do último mês do período.</summary>
    [ObservableProperty] private PatrimonioNaData? _patrimonioAtual;

    [ObservableProperty] private IReadOnlyList<TotalEtiqueta> _etiquetas = [];

    public IReadOnlyList<int> OpcoesMesesPrevisao { get; } = [3, 6, 12];

    [ObservableProperty] private int _mesesPrevisao = 6;
    [ObservableProperty] private PrevisaoSaldo? _previsao;
    [ObservableProperty] private ISeries[] _seriesPrevisao = [];
    [ObservableProperty] private Axis[] _eixoMesesPrevisao = [];
    [ObservableProperty] private IReadOnlyList<EventoPrevisto> _proximosEventos = [];

    partial void OnMesesPrevisaoChanged(int value) => _ = ExecutarAsync(async () => AplicarPrevisao(await relatorios.PrevisaoSaldoAsync(value)));

    private void AplicarPrevisao(PrevisaoSaldo previsao)
    {
        Previsao = previsao;
        SeriesPrevisao = Graficos.Previsao(previsao.Meses);
        EixoMesesPrevisao = Graficos.EixoMeses(previsao.Meses.Select(p => p.Mes));
        ProximosEventos = previsao.Eventos.Take(12).ToList();
    }

    [RelayCommand]
    private async Task Exportar()
    {
        var destino = dialogos.SalvarArquivo("Exportar relatório do período", "Planilha CSV (*.csv)|*.csv",
            $"Relatorio_{MesInicial:yyyy-MM}_a_{MesFinal:yyyy-MM}.csv");
        if (destino is null) return;

        var inicio = MesInicial;
        var fim = MesFinal.AddMonths(1).AddDays(-1);
        if (await ExecutarAsync(async () =>
                await ExportadorCsv.SalvarAsync(destino, ExportadorCsv.Relatorio(await relatorios.RelatorioPorCategoriaAsync(inicio, fim)))))
            Notificacao.Sucesso($"Relatório salvo em {destino}");
    }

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


    /// <summary>Desloca o período inteiro para trás, mantendo a mesma quantidade de meses.</summary>
    [RelayCommand]
    private void PeriodoAnterior() => Deslocar(-Meses);

    /// <summary>Desloca o período inteiro para frente, mantendo a mesma quantidade de meses.</summary>
    [RelayCommand]
    private void ProximoPeriodo() => Deslocar(Meses);

    private void Deslocar(int meses)
    {
        var inicio = MesInicial.AddMonths(meses);
        var fim = MesFinal.AddMonths(meses);
        // Não sai da faixa oferecida nos seletores.
        if (inicio < MesesDisponiveis[0] || fim > MesesDisponiveis[^1]) return;
        DefinirPeriodo(inicio, fim);
    }
}

/// <summary>Um mês do gráfico de receitas e despesas, com a altura relativa (0–1) de cada barra.</summary>
public sealed record BarraMensal(DateOnly Mes, decimal Receitas, decimal Despesas, double FracaoReceitas, double FracaoDespesas)
{
    public string Rotulo => Mes.ToString("MMM").TrimEnd('.');
    public decimal Resultado => Receitas - Despesas;
}

/// <summary>Linha do ranking de categorias: largura relativa da barra (0–100) e participação no total.</summary>
public sealed record ItemRanking(TotalCategoria Categoria, double Largura, double Participacao);
