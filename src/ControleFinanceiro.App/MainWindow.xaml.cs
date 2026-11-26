using ControleFinanceiro.App.ViewModels;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainViewModel viewModel, ISnackbarService snackbar, IContentDialogService dialogos)
    {
        InitializeComponent();
        DataContext = viewModel;
        snackbar.SetSnackbarPresenter(Snackbar);
        dialogos.SetDialogHost(DialogHost);
    }
}
