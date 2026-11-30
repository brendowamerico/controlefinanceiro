using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.App.ViewModels;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace ControleFinanceiro.App;

public partial class App : Application
{
    public static IServiceProvider Servicos { get; private set; } = null!;

    /// <summary>Pasta do banco e do log. Pode ser trocada pela variável CF_PASTA_DADOS (útil para testes).</summary>
    public static string PastaDados { get; } =
        Environment.GetEnvironmentVariable("CF_PASTA_DADOS") is { Length: > 0 } pasta
            ? pasta
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControleFinanceiro");

    internal static void RegistrarErro(Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(PastaDados, "erros.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>O aplicativo está saindo de verdade (menu Sair, atualização, desligamento): fechar a janela não vai para a bandeja.</summary>
    public static bool Saindo { get; private set; }

    /// <summary>Sai do aplicativo (inclusive quando ele está só na bandeja).</summary>
    private static bool _encerrando;

    public static async void Sair()
    {
        Saindo = true;
        if (_encerrando) return;
        _encerrando = true;

        try
        {
            // Envia as últimas alterações antes de fechar (no máximo alguns segundos).
            if (Servicos?.GetService<Sincronizador>() is { } sincronizador) await sincronizador.SincronizarAoSairAsync();
        }
        catch (Exception ex)
        {
            RegistrarErro(ex);
        }

        Current.Shutdown();
    }

    private Mutex? _instancia;
    private EventWaitHandle? _pedidoParaMostrar;

    /// <summary>
    /// Uma instância por pasta de dados: abrir de novo (atalho, menu Iniciar) só traz para a frente a que já está aberta,
    /// inclusive quando ela está só na bandeja. Evita dois aplicativos mexendo no mesmo banco e lembretes em dobro.
    /// </summary>
    private bool GarantirInstanciaUnica()
    {
        var nome = @"Local\ControleFinanceiro-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(PastaDados.ToUpperInvariant())))[..16];

        _instancia = new Mutex(initiallyOwned: true, nome, out var primeira);
        if (!primeira)
        {
            try
            {
                EventWaitHandle.OpenExisting(nome + "-mostrar").Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }

            return false;
        }

        _pedidoParaMostrar = new EventWaitHandle(false, EventResetMode.AutoReset, nome + "-mostrar");
        ThreadPool.RegisterWaitForSingleObject(_pedidoParaMostrar,
            (_, _) => Dispatcher.BeginInvoke(() => Servicos?.GetService<Bandeja>()?.MostrarJanela()), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Desligar/reiniciar o Windows (ou um instalador pedindo para fechar): sai de verdade, sem ir para a bandeja.
        Saindo = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Servicos?.GetService<Bandeja>()?.Dispose();
        base.OnExit(e);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ConfigurarCultura();
        DispatcherUnhandledException += AoOcorrerErroNaoTratado;

        Directory.CreateDirectory(PastaDados);
        if (!GarantirInstanciaUnica())
        {
            Saindo = true;
            Shutdown();
            return;
        }

        // A janela pode ficar escondida (na bandeja); o aplicativo só termina por Sair().
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var iniciarNaBandeja = e.Args.Contains("--bandeja", StringComparer.OrdinalIgnoreCase);
        Servicos = ConfigurarServicos(Path.Combine(PastaDados, "financas.db"));

        var backup = Servicos.GetRequiredService<IBackupService>();
        try
        {
            // Faz um backup antes de atualizar a estrutura de um banco existente; se o backup falhar, nada é alterado.
            await InicializadorBanco.InicializarAsync(Servicos.GetRequiredService<IDbContextFactory<AppDbContext>>(), backup);
        }
        catch (Exception ex)
        {
            RegistrarErro(ex);
            MessageBox.Show($"Não foi possível abrir o banco de dados.\n\n{ex.Message}", "Controle Financeiro",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Saindo = true;
            Shutdown(1);
            return;
        }

        try
        {
            await backup.CriarDiarioSeNecessarioAsync();
        }
        catch (Exception ex)
        {
            // O backup diário não impede o uso do aplicativo; a falha fica registrada no log.
            RegistrarErro(ex);
        }

        try
        {
            // Lança as ocorrências dos lançamentos recorrentes que entraram no período desde a última abertura.
            await Servicos.GetRequiredService<IRecorrenciaService>().GerarAsync();
        }
        catch (Exception ex)
        {
            RegistrarErro(ex);
        }

        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(CorDestaque, Wpf.Ui.Appearance.ApplicationTheme.Light, false, false);
        var janela = Servicos.GetRequiredService<MainWindow>();
        MainWindow = janela;

        var emCaptura = false;
#if DEBUG
        if (Environment.GetEnvironmentVariable("CF_CAPTURA") is { Length: > 0 } pastaCaptura)
        {
            emCaptura = true;
            janela.Loaded += async (_, _) => await Diagnostico.CapturaTelas.ExecutarAsync(
                janela, Servicos, pastaCaptura, Environment.GetEnvironmentVariable("CF_CAPTURA_PDF"));
        }
#endif

        // Bandeja e lembretes: fora do modo de captura (cópias de teste nunca mostram notificação).
        if (!emCaptura)
        {
            var bandeja = Servicos.GetRequiredService<Bandeja>();
            bandeja.Iniciar();

            // Sincronização com os outros aparelhos (se configurada): agora e a cada poucos minutos.
            janela.Loaded += async (_, _) =>
            {
                try
                {
                    await Servicos.GetRequiredService<Sincronizador>().IniciarAsync();
                }
                catch (Exception ex)
                {
                    RegistrarErro(ex);
                }
            };
#if !DEBUG
            bandeja.Configuracoes.AplicarInicioComWindows(); // acompanha o caminho do executável depois de uma atualização
#endif
        }
        else
        {
            iniciarNaBandeja = false;
        }

#if !DEBUG
        // Procura versão nova alguns segundos depois de abrir (sem atrasar a abertura). CF_SEM_ATUALIZACAO desliga.
        if (Environment.GetEnvironmentVariable("CF_SEM_ATUALIZACAO") is not { Length: > 0 })
        {
            janela.Loaded += async (_, _) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(4));
                await Servicos.GetRequiredService<MainViewModel>().VerificarAtualizacaoAsync(automatica: true);
            };
        }
#endif

        // Aberto com o Windows (--bandeja): fica só no ícone perto do relógio até o usuário abrir.
        if (!iniciarNaBandeja) janela.Show();
    }

    private static IServiceProvider ConfigurarServicos(string caminhoBanco)
    {
        var services = new ServiceCollection();
        services.AddInfraestrutura(caminhoBanco);

        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<IContentDialogService, ContentDialogService>();
        services.AddSingleton<INotificacao, Notificacao>();
        services.AddSingleton<IDialogos, Dialogos>();
        services.AddSingleton<IAtualizador, Atualizador>();
        services.AddSingleton<Bandeja>();
        services.AddSingleton<Sincronizador>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ContasViewModel>();
        services.AddSingleton<TransacoesViewModel>();
        services.AddSingleton<RecorrenciasViewModel>();
        services.AddSingleton<OrcamentosViewModel>();
        services.AddSingleton<MetasViewModel>();
        services.AddSingleton<RegrasViewModel>();
        services.AddSingleton<CartoesViewModel>();
        services.AddSingleton<GraficosViewModel>();
        services.AddSingleton<CategoriasViewModel>();
        services.AddSingleton<ImportacoesViewModel>();
        services.AddSingleton<EmprestimosViewModel>();
        services.AddSingleton<LembretesViewModel>();
        services.AddSingleton<SincronizacaoViewModel>();
        services.AddSingleton<BackupViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    private static void ConfigurarCultura()
    {
        var ptBr = CultureInfo.GetCultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = ptBr;
        CultureInfo.DefaultThreadCurrentUICulture = ptBr;
        Thread.CurrentThread.CurrentCulture = ptBr;
        Thread.CurrentThread.CurrentUICulture = ptBr;

        // Faz os bindings (StringFormat=C, datas, conversão de números) usarem pt-BR.
        var idioma = XmlLanguage.GetLanguage(ptBr.IetfLanguageTag);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(idioma));
        // Elementos de texto (Run) não herdam de FrameworkElement e precisam do mesmo ajuste.
        FrameworkContentElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.Documents.TextElement), new FrameworkPropertyMetadata(idioma));
    }

    /// <summary>Cor de destaque da marca (botões primários, seleção), independente do tema do Windows.</summary>
    public static readonly System.Windows.Media.Color CorDestaque = System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB);

    private void AoOcorrerErroNaoTratado(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (e.Exception is not RegraNegocioException) RegistrarErro(e.Exception);
        var mensagem = e.Exception is RegraNegocioException ? e.Exception.Message : $"Ocorreu um erro inesperado:\n\n{e.Exception.Message}";
        MessageBox.Show(mensagem, "Controle Financeiro", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
