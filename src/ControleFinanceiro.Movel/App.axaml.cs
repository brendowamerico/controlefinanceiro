using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ControleFinanceiro.Movel.Servicos;
using ControleFinanceiro.Movel.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel;

public partial class App : Application
{
    /// <summary>Pasta do banco e do log. Cada plataforma define a sua antes de iniciar (no Android, a pasta privada do app).</summary>
    public static string PastaDados { get; set; } =
        Environment.GetEnvironmentVariable("CF_PASTA_DADOS") is { Length: > 0 } pasta
            ? pasta
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControleFinanceiroMovel");

    public static string Plataforma { get; set; } = "Desktop";

    public static IServiceProvider Servicos { get; private set; } = null!;

    /// <summary>Só na prévia do Windows: chamado com a janela aberta (roteiro de capturas de tela).</summary>
    public static Func<Window, ShellViewModel, Task>? AoAbrirJanela { get; set; }

    public override void Initialize()
    {
        var cultura = new CultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = cultura;
        CultureInfo.DefaultThreadCurrentUICulture = cultura;
        CultureInfo.CurrentCulture = cultura;
        CultureInfo.CurrentUICulture = cultura;
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Directory.CreateDirectory(PastaDados);
        RegistroErros.Destino = RegistrarErro;
        Servicos = Composicao.Criar(PastaDados);
        var shell = Servicos.GetRequiredService<ShellViewModel>();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Prévia no Windows: janela do tamanho de um celular.
            var janela = new Window
            {
                Title = "Controle Financeiro — prévia do celular",
                Width = 412,
                Height = 880,
                CanResize = false,
                Content = new ShellView { DataContext = shell },
            };
            desktop.MainWindow = janela;
            if (AoAbrirJanela is { } aoAbrir) janela.Opened += async (_, _) => await aoAbrir(janela, shell);
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime atividade)
        {
            atividade.MainViewFactory = () => new ShellView { DataContext = shell };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime unica)
        {
            unica.MainView = new ShellView { DataContext = shell };
        }

        _ = shell.IniciarAsync();
        base.OnFrameworkInitializationCompleted();
    }

    private static void RegistrarErro(Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(PastaDados, "erros.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (IOException)
        {
        }
    }
}
