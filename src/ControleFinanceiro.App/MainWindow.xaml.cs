using System.Windows;
using ControleFinanceiro.App.ViewModels;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App;

public partial class MainWindow : FluentWindow
{
    private const double LarguraIdeal = 1360;
    private const double AlturaIdeal = 860;
    private const double LarguraMinima = 1100;
    private const double AlturaMinima = 640;
    private const double Folga = 24;

    public MainWindow(MainViewModel viewModel, ISnackbarService snackbar, IContentDialogService dialogos)
    {
        InitializeComponent();
        DataContext = viewModel;
        snackbar.SetSnackbarPresenter(Snackbar);
        dialogos.SetDialogHost(DialogHost);
        AjustarAAreaDeTrabalho();
    }

    /// <summary>
    /// Dimensiona a janela pela área útil do monitor (descontando a barra de tarefas), para que
    /// a barra de título fique sempre visível. Em telas menores que o tamanho ideal (ex.: 1366×768),
    /// o aplicativo abre maximizado, como os aplicativos nativos do Windows.
    /// </summary>
    private void AjustarAAreaDeTrabalho()
    {
        var area = SystemParameters.WorkArea;

        MinWidth = Math.Min(LarguraMinima, area.Width);
        MinHeight = Math.Min(AlturaMinima, area.Height);
        Width = Math.Max(MinWidth, Math.Min(LarguraIdeal, area.Width - Folga));
        Height = Math.Max(MinHeight, Math.Min(AlturaIdeal, area.Height - Folga));

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;

        if (area.Width < LarguraIdeal + Folga || area.Height < AlturaIdeal + Folga)
            WindowState = WindowState.Maximized;
    }
}
