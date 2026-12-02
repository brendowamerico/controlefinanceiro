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

    /// <summary>Lê as notificações abertas na barra (ou pede ao Android para religar a leitura, se ele a desligou).</summary>
    public static Action? ReconectarNotificacoes { get; set; }

    /// <summary>O serviço de leitura está ligado? E uma frase sobre ele (para a tela Notificações dos bancos).</summary>
    public static Func<(bool Ligada, string Texto)>? EstadoLeituraNotificacoes { get; set; }

    /// <summary>Relatório do mês (Android): gera o PDF e abre a janela de compartilhar (salvar, WhatsApp, e-mail...).</summary>
    public static Func<Core.Resumos.RelatorioMes, Task>? CompartilharRelatorio { get; set; }

    /// <summary>Widget da tela inicial (Android): redesenha com os dados atuais (sem esperar).</summary>
    public static Action? AtualizarWidget { get; set; }

    /// <summary>Bloqueio: o celular tem digital (ou rosto) cadastrada? Nulo fora do Android.</summary>
    public static Func<bool>? DigitalDisponivel { get; set; }

    /// <summary>Bloqueio: mostra o pedido de digital do Android; verdadeiro se reconheceu.</summary>
    public static Func<Task<bool>>? PedirDigital { get; set; }

    /// <summary>Bloqueio (Android): esconde (true) ou mostra o conteúdo do app na tela de apps recentes.</summary>
    public static Action<bool>? ProtegerTela { get; set; }

    /// <summary>Lembretes (Android): liga ou desliga o alarme das 9h/21h conforme a configuração (true = remarcar).</summary>
    public static Action<bool>? AgendarLembretes { get; set; }

    /// <summary>Lembretes (Android): confere agora, em segundo plano, e notifica os que ainda não foram avisados.</summary>
    public static Action? VerificarLembretes { get; set; }

    /// <summary>Lembretes: o Android deixa este app notificar?</summary>
    public static Func<bool>? NotificacoesPermitidas { get; set; }

    /// <summary>Lembretes: pede a permissão de notificar (Android 13+).</summary>
    public static Action? PedirPermissaoNotificacoes { get; set; }

    /// <summary>Lembretes: abre as configurações de notificação do app (quando a permissão foi negada).</summary>
    public static Action? AbrirConfiguracaoNotificacoes { get; set; }

    /// <summary>Lembretes: mostra a notificação ("Avisar agora").</summary>
    public static Action<Core.Lembretes.AvisoLembretes>? MostrarNotificacao { get; set; }

    /// <summary>Lembrete tocado antes de o app terminar de abrir: é aberto quando a primeira tela aparece.</summary>
    public static string? LembretePendente { get; set; }

    /// <summary>Tocou numa notificação de lembrete: abre a tela dele (Cartões, Orçamentos ou Início).</summary>
    public static void AbrirLembrete(string chave)
    {
        if (Servicos?.GetService<ShellViewModel>() is { PaginaAtual: not null } shell)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => shell.AbrirLembrete(chave));
        else
            LembretePendente = chave;
    }

    /// <summary>Atalho tocado antes de o app terminar de abrir ("Despesa", "Receita" ou "Transferir").</summary>
    public static string? AtalhoPendente { get; set; }

    /// <summary>Tocou num atalho do ícone: abre Transações direto no lançamento.</summary>
    public static void AbrirAtalho(string acao)
    {
        if (Servicos?.GetService<ShellViewModel>() is { PaginaAtual: not null } shell)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = shell.AbrirAtalhoAsync(acao));
        else
            AtalhoPendente = acao;
    }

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
        Aparencia.Aplicar(Aparencia.Ler(PastaDados));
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
        // Com o app aberto no celular, busca as alterações do computador a cada 30 segundos (no fundo, não busca).
        sincronizador.Intervalo = TimeSpan.FromSeconds(30);
        if (this.TryGetFeature<IActivatableLifetime>() is not { } ciclo) return;
        ciclo.Deactivated += (_, e) =>
        {
            if (e.Kind != ActivationKind.Background) return;
            bloqueio.Saiu();
            sincronizador.FoiParaSegundoPlano();
            AtualizarWidget?.Invoke();
            _ = sincronizador.SincronizarAoSairAsync();
        };
        ciclo.Activated += (_, e) =>
        {
            if (e.Kind != ActivationKind.Background) return;
            bloqueio.Voltou();
            ReconectarNotificacoes?.Invoke();
            _ = sincronizador.VoltouAsync();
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
