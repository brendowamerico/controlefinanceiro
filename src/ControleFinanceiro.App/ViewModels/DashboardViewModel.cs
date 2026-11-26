using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.App.ViewModels;

public partial class DashboardViewModel(
    INotificacao notificacao,
    IRelatorioService relatorios,
    IContaService contas,
    ITransacaoService transacoes,
    IImportacaoService importacoes,
    IServiceProvider servicos) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MesDescricao))]
    private DateOnly _mes = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty] private ResumoMensal _resumo = new(0, 0, 0, 0, 0);
    [ObservableProperty] private IReadOnlyList<ContaResumo> _contas = [];
    [ObservableProperty] private IReadOnlyList<Transacao> _ultimas = [];
    [ObservableProperty] private int _importacoesPendentes;
    [ObservableProperty] private ISeries[] _seriesMensal = [];
    [ObservableProperty] private Axis[] _eixoX = [];
    [ObservableProperty] private Axis[] _eixoY = Graficos.EixoValores();
    [ObservableProperty] private ISeries[] _seriesCategorias = [];
    [ObservableProperty] private IReadOnlyList<TotalCategoria> _topCategorias = [];

    public string MesDescricao => Mes.ToString("MMMM 'de' yyyy");

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var fim = Mes.AddMonths(1).AddDays(-1);

        Resumo = await relatorios.ResumoDoMesAsync(Mes);
        Contas = (await contas.ListarComSaldoAsync()).Where(c => c.Conta.Ativa).ToList();
        Ultimas = await transacoes.ListarRecentesAsync(8);
        ImportacoesPendentes = (await importacoes.ListarAsync()).Count(i => i.Status == StatusImportacao.EmConferencia);

        var evolucao = await relatorios.EvolucaoMensalAsync(Mes, 6);
        SeriesMensal = Graficos.ReceitasDespesas(evolucao);
        EixoX = Graficos.EixoMeses(evolucao.Select(e => e.Mes));

        var categorias = await relatorios.DespesasPorCategoriaAsync(Mes, fim);
        SeriesCategorias = Graficos.PorCategoria(categorias, 6);
        TopCategorias = categorias.Take(6).ToList();
    });

    [RelayCommand]
    private Task MesAnterior()
    {
        Mes = Mes.AddMonths(-1);
        return CarregarAsync();
    }

    [RelayCommand]
    private Task ProximoMes()
    {
        Mes = Mes.AddMonths(1);
        return CarregarAsync();
    }

    [RelayCommand]
    private void IrParaImportacoes() => servicos.GetRequiredService<MainViewModel>().NavegarPara<ImportacoesViewModel>();

    [RelayCommand]
    private void IrParaTransacoes() => servicos.GetRequiredService<MainViewModel>().NavegarPara<TransacoesViewModel>();
}
