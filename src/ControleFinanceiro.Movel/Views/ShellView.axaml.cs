using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ControleFinanceiro.Movel.Servicos;

namespace ControleFinanceiro.Movel.Views;

public partial class ShellView : UserControl
{
    private TopLevel? _topo;

    public ShellView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topo = TopLevel.GetTopLevel(this);
        if (_topo is not null) _topo.BackRequested += AoVoltar;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topo is not null) _topo.BackRequested -= AoVoltar;
        _topo = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Botão "voltar" do Android: fecha editor/diálogo ou volta ao Início antes de sair.</summary>
    private void AoVoltar(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShellViewModel shell && shell.TratarVoltar()) e.Handled = true;
    }
}
