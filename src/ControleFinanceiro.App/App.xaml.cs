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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ConfigurarCultura();
        DispatcherUnhandledException += AoOcorrerErroNaoTratado;

        Directory.CreateDirectory(PastaDados);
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

#if DEBUG
        if (Environment.GetEnvironmentVariable("CF_CAPTURA") is { Length: > 0 } pastaCaptura)
        {
            janela.Loaded += async (_, _) => await Diagnostico.CapturaTelas.ExecutarAsync(
                janela, Servicos, pastaCaptura, Environment.GetEnvironmentVariable("CF_CAPTURA_PDF"));
        }
#endif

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

        janela.Show();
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
