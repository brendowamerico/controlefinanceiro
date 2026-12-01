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

    /// <summary>Nome sugerido para este aparelho na sincronização (no Android, o modelo do celular).</summary>
    public static string NomeAparelho { get; set; } = Environment.MachineName;

    /// <summary>Versão do app instalado (no Android, a do pacote); nula na prévia do Windows, que não procura atualização.</summary>
    public static Version? Versao { get; set; }

    /// <summary>Leitura das notificações dos bancos (só no Android): o acesso está liberado?</summary>
    public static Func<bool>? AcessoNotificacoes { get; set; }

    /// <summary>Abre a tela do Android para liberar o acesso às notificações.</summary>
    public static Action? AbrirAcessoNotificacoes { get; set; }

    /// <summary>Bloqueio: o celular tem digital (ou rosto) cadastrada? Nulo fora do Android.</summary>
    public static Func<bool>? DigitalDisponivel { get; set; }

    /// <summary>Bloqueio: mostra o pedido de digital do Android; verdadeiro se reconheceu.</summary>
    public static Func<Task<bool>>? PedirDigital { get; set; }

    /// <summary>A tela principal (para abrir o navegador, por exemplo).</summary>
    public static Control? Raiz { get; private set; }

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
                Content = Raiz = new ShellView { DataContext = shell },
            };
            desktop.MainWindow = janela;
            if (AoAbrirJanela is { } aoAbrir) janela.Opened += async (_, _) => await aoAbrir(janela, shell);
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime atividade)
        {
            atividade.MainViewFactory = () => Raiz = new ShellView { DataContext = shell };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime unica)
        {
            unica.MainView = Raiz = new ShellView { DataContext = shell };
        }

        AcompanharCicloDeVida(Servicos.GetRequiredService<Sincronizador>(), Servicos.GetRequiredService<BloqueioViewModel>());
        _ = shell.IniciarAsync();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// No celular: ao sair do aplicativo, envia as alterações (e marca a hora, para o bloqueio); ao voltar, busca as
    /// dos outros aparelhos e bloqueia se ficou fora mais que o tempo escolhido.
    /// </summary>
    private void AcompanharCicloDeVida(Sincronizador sincronizador, BloqueioViewModel bloqueio)
    {
        if (this.TryGetFeature<IActivatableLifetime>() is not { } ciclo) return;
        ciclo.Deactivated += (_, e) =>
        {
            if (e.Kind != ActivationKind.Background) return;
            bloqueio.Saiu();
            _ = sincronizador.SincronizarAoSairAsync();
        };
        ciclo.Activated += (_, e) =>
        {
            if (e.Kind != ActivationKind.Background) return;
            bloqueio.Voltou();
            _ = sincronizador.SincronizarAsync(manual: false);
        };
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
