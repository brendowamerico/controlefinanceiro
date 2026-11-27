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
    IOrcamentoService orcamentos,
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

    /// <summary>Orçamentos do mês em atenção ou estourados, do mais gasto ao menos gasto.</summary>
    [ObservableProperty] private IReadOnlyList<LinhaOrcamento> _alertasOrcamento = [];

    /// <summary>Pendentes e faturas que vencem nos próximos 7 dias, incluindo as atrasadas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContasAVencerVisiveis), nameof(ContasAVencerExcedentes), nameof(TotalAPagar))]
    private IReadOnlyList<LinhaContaAVencer> _contasAVencer = [];

    /// <summary>Saldo previsto para o fim deste mês e dos dois seguintes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvisoPrevisao))]
    private PrevisaoSaldo? _previsao;

    private const int MaximoContasVisiveis = 6;

    public IReadOnlyList<LinhaContaAVencer> ContasAVencerVisiveis => ContasAVencer.Take(MaximoContasVisiveis).ToList();
    public int ContasAVencerExcedentes => Math.Max(0, ContasAVencer.Count - MaximoContasVisiveis);
    public decimal TotalAPagar => -ContasAVencer.Where(c => c.Conta.Valor < 0).Sum(c => c.Conta.Valor);

    /// <summary>Aviso quando a previsão indica saldo negativo nos próximos meses.</summary>
    public string? AvisoPrevisao => Previsao?.PrimeiroNegativo is { } data
        ? $"Pela previsão, o saldo das contas fica negativo em {data:dd/MM/yyyy} e chega a {Previsao.MenorSaldo:C} em {Previsao.MenorSaldoData:dd/MM}."
        : null;

    public string MesDescricao => Mes.ToString("MMMM 'de' yyyy");

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        var fim = Mes.AddMonths(1).AddDays(-1);

        // Tudo é consultado antes de alterar a tela: se o usuário trocar de mês no meio, este carregamento é descartado.
        var resumo = await relatorios.ResumoDoMesAsync(Mes);
        var listaContas = (await contas.ListarComSaldoAsync()).Where(c => c.Conta.Ativa).ToList();
        var ultimas = await transacoes.ListarRecentesAsync(8);
        var importacoesPendentes = (await importacoes.ListarAsync()).Count(i => i.Status == StatusImportacao.EmConferencia);
        var evolucao = await relatorios.EvolucaoMensalAsync(Mes, 6);
        var categorias = await relatorios.DespesasPorCategoriaAsync(Mes, fim);
        var situacoesOrcamento = await orcamentos.AcompanharAsync(Mes);
        var contasAVencer = await relatorios.ContasAVencerAsync(7);
        var previsao = await relatorios.PrevisaoSaldoAsync(3);
        ct.ThrowIfCancellationRequested();

        Resumo = resumo;
        Contas = listaContas;
        Ultimas = ultimas;
        ImportacoesPendentes = importacoesPendentes;
        SeriesMensal = Graficos.ReceitasDespesas(evolucao);
        EixoX = Graficos.EixoMeses(evolucao.Select(e => e.Mes));
        SeriesCategorias = Graficos.PorCategoria(categorias, 6);
        TopCategorias = categorias.Take(6).ToList();
        AlertasOrcamento = situacoesOrcamento
            .Where(s => s.Nivel != NivelOrcamento.Ok)
            .OrderByDescending(s => s.Percentual)
            .Select(s => new LinhaOrcamento(s))
            .ToList();
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        ContasAVencer = contasAVencer.Select(c => new LinhaContaAVencer(c, hoje)).ToList();
        Previsao = previsao;
    });

    [RelayCommand]
    private async Task MarcarComoPago(LinhaContaAVencer? linha)
    {
        if (linha?.Conta.TransacaoId is not { } id) return;
        if (await ExecutarAsync(() => transacoes.AlterarSituacaoAsync(id, SituacaoTransacao.Efetivada)))
        {
            Notificacao.Sucesso($"\"{linha.Conta.Descricao}\" marcado como {(linha.Conta.EhReceita ? "recebido" : "pago")}.");
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private void AbrirFatura(LinhaContaAVencer? linha)
    {
        if (linha?.Conta.CartaoId is not { } cartaoId) return;
        servicos.GetRequiredService<CartoesViewModel>().AbrirAoCarregar(cartaoId, linha.Conta.MesFatura);
        servicos.GetRequiredService<MainViewModel>().NavegarPara<CartoesViewModel>();
    }

    [RelayCommand]
    private void IrParaGraficos() => servicos.GetRequiredService<MainViewModel>().NavegarPara<GraficosViewModel>();

    [RelayCommand]
    private void IrParaOrcamentos()
    {
        servicos.GetRequiredService<OrcamentosViewModel>().Mes = Mes;
        servicos.GetRequiredService<MainViewModel>().NavegarPara<OrcamentosViewModel>();
    }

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

/// <summary>Linha de "contas a vencer" com o prazo já em texto.</summary>
public sealed record LinhaContaAVencer(ContaAVencer Conta, DateOnly Hoje)
{
    public int Dias => Conta.DiasParaVencer(Hoje);
    public bool Atrasada => Dias < 0;

    public string Prazo => Dias switch
    {
        < -1 => $"Atrasada há {-Dias} dias",
        -1 => "Atrasada desde ontem",
        0 => "Vence hoje",
        1 => "Vence amanhã",
        _ => $"Vence em {Dias} dias ({Conta.Vencimento:dd/MM})",
    };
}
