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
    /// Fechar a janela, com "manter na bandeja" ligado, só a esconde: o aplicativo continua perto do relógio para os
    /// lembretes. Na primeira vez, uma notificação explica onde ele ficou. Sair de verdade: menu da bandeja → Sair.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        var bandeja = App.Servicos.GetService(typeof(Servicos.Bandeja)) as Servicos.Bandeja;
        if (!App.Saindo && bandeja is { Ativa: true, Configuracoes.ManterNaBandeja: true })
        {
            e.Cancel = true;
            Hide();
            if (App.Servicos.GetService(typeof(Sincronizador)) is Sincronizador sincronizador)
                _ = sincronizador.SincronizarAsync(manual: false); // leva o que foi feito agora para os outros aparelhos
            if (!bandeja.Configuracoes.AvisoBandejaMostrado)
            {
                bandeja.Notificar("O Controle Financeiro continua aberto",
                    "Ele fica aqui perto do relógio para avisar de contas e faturas. Para sair, clique com o botão direito no ícone → Sair.");
                bandeja.Configuracoes.AvisoBandejaMostrado = true;
                bandeja.SalvarConfiguracoes();
            }

            return;
        }

        base.OnClosing(e);
    }

    /// <summary>Voltou para a janela: busca na hora o que foi feito no celular (sem esperar o próximo ciclo).</summary>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (App.Servicos?.GetService(typeof(Sincronizador)) is Sincronizador sincronizador) _ = sincronizador.VoltouAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        App.Sair();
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
