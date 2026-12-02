using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Resumos;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Tela "Relatório do mês" (celular): entradas, saídas e resultado comparados com o mês anterior, gastos por categoria
/// e os maiores gastos. Gera um PDF para guardar ou mandar (no Android, pela janela de compartilhar).
/// </summary>
public sealed partial class RelatorioMesViewModel(
    INotificacao notificacao,
    IRelatorioService relatorios,
    ITransacaoService transacoes) : PaginaViewModel(notificacao)
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PodeAvancar))]
    private DateOnly _mes = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TemCategorias), nameof(TemGastos))]
    private RelatorioMes? _relatorio;

    public bool TemCategorias => Relatorio?.Categorias.Count > 0;
    public bool TemGastos => Relatorio?.MaioresGastos.Count > 0;

    /// <summary>Não avança além do mês atual.</summary>
    public bool PodeAvancar => Mes < new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>Só no Android existe o PDF (a prévia do Windows não compartilha).</summary>
    public bool PdfDisponivel => App.CompartilharRelatorio is not null;

    public override Task CarregarAsync() => ExecutarAsync(async () => Relatorio = await RelatorioMes.GerarAsync(relatorios, transacoes, Mes));

    [RelayCommand]
    private Task MesAnterior()
    {
        Mes = Mes.AddMonths(-1);
        return CarregarAsync();
    }

    [RelayCommand]
    private Task ProximoMes()
    {
        if (!PodeAvancar) return Task.CompletedTask;
        Mes = Mes.AddMonths(1);
        return CarregarAsync();
    }

    [RelayCommand]
    private async Task GerarPdf()
    {
        if (Relatorio is not { } relatorio || App.CompartilharRelatorio is not { } compartilhar) return;
        await ExecutarAsync(() => compartilhar(relatorio));
    }
}
