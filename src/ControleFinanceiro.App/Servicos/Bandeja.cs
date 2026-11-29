using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ControleFinanceiro.App.ViewModels;
using ControleFinanceiro.Core.Abstracoes;
using Microsoft.Extensions.DependencyInjection;
using Forms = System.Windows.Forms;

namespace ControleFinanceiro.App.Servicos;

/// <summary>
/// Ícone na bandeja do Windows (perto do relógio) e notificações dos lembretes. Verifica ao abrir e a cada 30 minutos;
/// cada lembrete é notificado uma vez (a chave dele muda quando a situação muda, ex.: "vence hoje" ou "atrasada").
/// Clicar na notificação ou no ícone abre o aplicativo.
/// </summary>
public sealed class Bandeja(IServiceProvider servicos) : IDisposable
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(30);

    private Forms.NotifyIcon? _icone;
    private DispatcherTimer? _relogio;
    private bool _verificando;

    public ConfiguracoesLembretes Configuracoes { get; private set; } = ConfiguracoesLembretes.Carregar();

    /// <summary>Lembretes da última verificação (mostrados na tela Lembretes).</summary>
    public IReadOnlyList<Lembrete> Atuais { get; private set; } = [];

    public event EventHandler? LembretesAtualizados;

    /// <summary>O ícone está na bandeja (fora do modo de captura).</summary>
    public bool Ativa => _icone is not null;

    public void Iniciar()
    {
        _icone = new Forms.NotifyIcon
        {
            Icon = CarregarIcone(),
            Text = "Controle Financeiro",
            Visible = true,
            ContextMenuStrip = CriarMenu(),
        };
        _icone.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) MostrarJanela(); };
        _icone.BalloonTipClicked += (_, _) => MostrarJanela(abrirLembretes: true);

        _relogio = new DispatcherTimer { Interval = Intervalo };
        _relogio.Tick += async (_, _) => await VerificarAsync();
        _relogio.Start();

        // Primeira verificação pouco depois de abrir, sem atrasar a abertura.
        var primeira = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        primeira.Tick += async (_, _) =>
        {
            primeira.Stop();
            await VerificarAsync();
        };
        primeira.Start();
    }

    /// <summary>
    /// Calcula os lembretes e notifica os novos. <paramref name="todos"/> notifica todos de novo (botão "Verificar agora").
    /// </summary>
    public async Task VerificarAsync(bool todos = false)
    {
        if (_verificando) return;
        _verificando = true;
        try
        {
            Atuais = await servicos.GetRequiredService<ILembreteService>().CalcularAsync(Configuracoes.Opcoes());
            LembretesAtualizados?.Invoke(this, EventArgs.Empty);
            if (!Configuracoes.Ativos && !todos) return;

            var enviados = RegistroEnviados.Carregar();
            var novos = todos ? Atuais.ToList() : Atuais.Where(l => !enviados.Contem(l.Chave)).ToList();
            if (novos.Count == 0)
            {
                if (todos) Notificar("Lembretes", "Nenhum lembrete no momento. Está tudo em dia!");
                return;
            }

            if (novos.Count == 1)
            {
                Notificar(novos[0].Titulo, novos[0].Mensagem, novos[0].Urgente);
            }
            else
            {
                var linhas = novos.Take(4).Select(l => "• " + l.Titulo).ToList();
                if (novos.Count > 4) linhas.Add($"e mais {novos.Count - 4}...");
                Notificar($"{novos.Count} lembretes", string.Join("\n", linhas), novos.Any(l => l.Urgente));
            }

            foreach (var lembrete in novos) enviados.Registrar(lembrete.Chave);
            enviados.Salvar();
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex); // um lembrete que falha não pode atrapalhar o uso do aplicativo
        }
        finally
        {
            _verificando = false;
        }
    }

    public void Notificar(string titulo, string mensagem, bool urgente = false)
    {
        if (_icone is null) return;
        // O texto da notificação do Windows tem limite de 255 caracteres.
        var texto = mensagem.Length > 250 ? mensagem[..250] + "…" : mensagem;
        _icone.ShowBalloonTip(10000, titulo, texto, urgente ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void SalvarConfiguracoes()
    {
        Configuracoes.Salvar();
    }

    /// <summary>Mostra (ou restaura) a janela principal; com <paramref name="abrirLembretes"/>, vai para a tela Lembretes.</summary>
    public void MostrarJanela(bool abrirLembretes = false)
    {
        if (Application.Current.MainWindow is not { } janela) return;
        if (!janela.IsVisible) janela.Show();
        if (janela.WindowState == WindowState.Minimized) janela.WindowState = WindowState.Normal;
        janela.Activate();
        if (abrirLembretes) servicos.GetRequiredService<MainViewModel>().NavegarPara<LembretesViewModel>();
    }

    private Forms.ContextMenuStrip CriarMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir o Controle Financeiro", null, (_, _) => MostrarJanela());
        menu.Items.Add("Ver lembretes", null, (_, _) => MostrarJanela(abrirLembretes: true));
        menu.Items.Add("Verificar lembretes agora", null, async (_, _) => await VerificarAsync(todos: true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => App.Sair());
        return menu;
    }

    private static System.Drawing.Icon CarregarIcone()
    {
        var recurso = Application.GetResourceStream(new Uri("pack://application:,,,/Recursos/lucro-financeiro.ico"));
        return recurso is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(recurso.Stream);
    }

    public void Dispose()
    {
        _relogio?.Stop();
        if (_icone is not null)
        {
            _icone.Visible = false; // remove o ícone na hora, sem esperar o mouse passar por cima
            _icone.Dispose();
        }
    }

    /// <summary>Chaves dos lembretes já notificados (com a data), em <c>lembretes-enviados.json</c>; guarda 60 dias.</summary>
    private sealed class RegistroEnviados
    {
        private static string Arquivo => Path.Combine(App.PastaDados, "lembretes-enviados.json");
        private Dictionary<string, DateTime> _chaves = new();

        public static RegistroEnviados Carregar()
        {
            var registro = new RegistroEnviados();
            try
            {
                if (File.Exists(Arquivo))
                    registro._chaves = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(Arquivo)) ?? new();
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                App.RegistrarErro(ex);
            }

            return registro;
        }

        public bool Contem(string chave) => _chaves.ContainsKey(chave);
        public void Registrar(string chave) => _chaves[chave] = DateTime.Now;

        public void Salvar()
        {
            var limite = DateTime.Now.AddDays(-60);
            _chaves = _chaves.Where(c => c.Value >= limite).ToDictionary(c => c.Key, c => c.Value);
            File.WriteAllText(Arquivo, JsonSerializer.Serialize(_chaves));
        }
    }
}
