using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Um aparelho na lista da sincronização.</summary>
public sealed record LinhaAparelho(AparelhoSincronizado Aparelho)
{
    public SymbolRegular Icone => Aparelho.Plataforma.Equals("Android", StringComparison.OrdinalIgnoreCase)
        ? SymbolRegular.Phone24
        : SymbolRegular.Desktop24;

    public string Detalhe =>
        (Aparelho.EsteAparelho ? "Este computador · " : string.Empty) +
        (Aparelho.UltimoEnvio is { } quando ? $"último envio em {quando:dd/MM/yyyy 'às' HH:mm}" : "ainda não enviou alterações");
}

/// <summary>
/// Tela Sincronização: liga este computador a uma sincronização na conta do Google (funciona também no celular)
/// ou numa pasta sincronizada (Google Drive para computador, só entre computadores).
/// </summary>
public partial class SincronizacaoViewModel : PaginaViewModel
{
    private readonly IDialogos _dialogos;
    private CancellationTokenSource? _conexao;

    public SincronizacaoViewModel(INotificacao notificacao, IDialogos dialogos, Sincronizador sincronizador)
        : base(notificacao)
    {
        _dialogos = dialogos;
        Sincronizador = sincronizador;
        Sincronizador.PropertyChanged += AoMudarSincronizador;
        _usarGoogle = sincronizador.GoogleDisponivel;
    }

    public Sincronizador Sincronizador { get; }

    /// <summary>Configurar pela conta do Google (verdadeiro) ou por uma pasta (falso).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsarPasta), nameof(TemDestino), nameof(TextoBotao), nameof(Explicacao), nameof(PedirConfirmacao))]
    private bool _usarGoogle;

    public bool UsarPasta
    {
        get => !UsarGoogle;
        set => UsarGoogle = !value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDestino), nameof(TextoBotao), nameof(Explicacao), nameof(PedirConfirmacao))]
    private string? _pastaEscolhida;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TextoBotao), nameof(Explicacao), nameof(PedirConfirmacao))]
    private bool _pastaTemSincronizacao;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDestino), nameof(TextoBotao), nameof(Explicacao), nameof(PedirConfirmacao), nameof(TemConta))]
    private ContaGoogle? _contaConectada;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TextoBotao), nameof(Explicacao), nameof(PedirConfirmacao))]
    private bool _contaTemSincronizacao;

    /// <summary>Esperando a pessoa autorizar no navegador.</summary>
    [ObservableProperty] private bool _conectando;

    [ObservableProperty] private string _nomeAparelho = Environment.MachineName;
    [ObservableProperty] private string _senha = string.Empty;
    [ObservableProperty] private string _confirmacaoSenha = string.Empty;
    [ObservableProperty] private string? _sugestaoGoogleDrive;
    [ObservableProperty] private IReadOnlyList<LinhaAparelho> _aparelhos = [];

    public bool TemConta => ContaConectada is not null;
    public bool TemDestino => UsarGoogle ? ContaConectada is not null : PastaEscolhida is not null;
    public bool TemSugestao => SugestaoGoogleDrive is not null && SugestaoGoogleDrive != PastaEscolhida;
    private bool JaExiste => UsarGoogle ? ContaTemSincronizacao : PastaTemSincronizacao;
    public bool PedirConfirmacao => !JaExiste;
    public string TextoBotao => JaExiste ? "Entrar na sincronização" : "Criar sincronização";

    public string Explicacao => !TemDestino ? string.Empty
        : JaExiste
            ? $"{(UsarGoogle ? "Esta conta" : "Esta pasta")} já tem uma sincronização (criada em outro aparelho). Ao entrar, os dados " +
              "deste computador são substituídos pelos da sincronização — antes, é feito um backup automático."
            : $"Uma sincronização nova será criada {(UsarGoogle ? "na conta" : "nesta pasta")} com todos os dados deste computador. " +
              $"Depois, use {(UsarGoogle ? "a mesma conta" : "a mesma pasta")} e a mesma senha nos outros aparelhos.";

    partial void OnSugestaoGoogleDriveChanged(string? value) => OnPropertyChanged(nameof(TemSugestao));

    partial void OnPastaEscolhidaChanged(string? value)
    {
        PastaTemSincronizacao = value is not null && Sincronizador.ExisteNaPasta(value);
        OnPropertyChanged(nameof(TemSugestao));
    }

    /// <summary>Sincronizando por pasta: oferece levar para a conta do Google (para o celular).</summary>
    public bool PodeMigrar => Sincronizador.UsaPasta && Sincronizador.GoogleDisponivel;

    private void AoMudarSincronizador(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Sincronizador.UsaPasta)) OnPropertyChanged(nameof(PodeMigrar));
        if (e.PropertyName == nameof(Sincronizador.UltimaSincronizacao) && Sincronizador.Ativa) _ = AtualizarAparelhosAsync();
    }

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        SugestaoGoogleDrive = ProcurarGoogleDrive();
        if (Sincronizador.Ativa) await AtualizarAparelhosAsync();
    });

    private async Task AtualizarAparelhosAsync()
    {
        try
        {
            Aparelhos = (await Sincronizador.ListarAparelhosAsync()).Select(a => new LinhaAparelho(a)).ToList();
        }
        catch (Exception ex) when (ex is IOException or Core.RegraNegocioException)
        {
            // Sem internet ou pasta indisponível: a lista fica como estava (o erro aparece na situação).
        }
    }

    /// <summary>A pasta "Meu Drive" do Google Drive para computador, se estiver instalado.</summary>
    private static string? ProcurarGoogleDrive()
    {
        try
        {
            var candidatas = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .SelectMany(d => new[] { Path.Combine(d.RootDirectory.FullName, "Meu Drive"), Path.Combine(d.RootDirectory.FullName, "My Drive") })
                .Concat(new[] { "Meu Drive", "My Drive", "Google Drive" }
                    .Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), n)));
            return candidatas.FirstOrDefault(Directory.Exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [RelayCommand]
    private void EscolherPasta()
    {
        var pasta = _dialogos.SelecionarPasta("Pasta para sincronizar (de preferência dentro do Google Drive)", SugestaoGoogleDrive);
        if (pasta is not null) PastaEscolhida = pasta;
    }

    [RelayCommand]
    private void UsarGoogleDrive() => PastaEscolhida = SugestaoGoogleDrive;

    /// <summary>Abre o navegador para autorizar e espera. Retorna nulo se a pessoa cancelar ou der erro.</summary>
    private async Task<ContaGoogle?> ConectarAsync()
    {
        var cancelamento = _conexao = new CancellationTokenSource();
        Conectando = true;
        try
        {
            ContaGoogle? conta = null;
            await ExecutarAsync(async () =>
            {
                try
                {
                    conta = await Sincronizador.ConectarGoogleAsync(_dialogos.AbrirNavegadorAsync, cancelamento.Token);
                }
                catch (OperationCanceledException) when (cancelamento.IsCancellationRequested)
                {
                    // A pessoa desistiu.
                }
            });
            return conta;
        }
        finally
        {
            Conectando = false;
            _conexao = null;
        }
    }

    [RelayCommand]
    private void CancelarConexao() => _conexao?.Cancel();

    [RelayCommand]
    private async Task ConectarGoogle()
    {
        if (await ConectarAsync() is not { } conta) return;
        var existe = false;
        if (!await ExecutarAsync(async () => existe = await Sincronizador.ExisteNoGoogleAsync(conta))) return;
        ContaTemSincronizacao = existe;
        ContaConectada = conta;
    }

    [RelayCommand]
    private async Task Ativar()
    {
        if (!TemDestino) return;
        if (string.IsNullOrWhiteSpace(NomeAparelho))
        {
            Notificacao.Aviso("Dê um nome a este computador (aparece na lista de aparelhos).");
            return;
        }

        var nome = NomeAparelho.Trim();
        if (JaExiste)
        {
            if (!await _dialogos.ConfirmarAsync("Entrar na sincronização",
                    "Os dados deste computador serão substituídos pelos da sincronização (de todos os aparelhos).\n\n" +
                    "Antes disso é feito um backup \"Antes de restaurar\", para você poder voltar atrás na tela Backup.",
                    "Entrar e substituir", destrutivo: true))
                return;

            if (await ExecutarAsync(() => UsarGoogle
                    ? Sincronizador.EntrarNoGoogleAsync(ContaConectada!, Senha, nome)
                    : Sincronizador.EntrarNaPastaAsync(PastaEscolhida!, Senha, nome)))
                Concluir("Pronto! Este computador agora está sincronizado.");
            return;
        }

        if (Senha != ConfirmacaoSenha)
        {
            Notificacao.Aviso("A confirmação não é igual à senha.");
            return;
        }

        if (await ExecutarAsync(() => UsarGoogle
                ? Sincronizador.CriarNoGoogleAsync(ContaConectada!, Senha, nome)
                : Sincronizador.CriarNaPastaAsync(PastaEscolhida!, Senha, nome)))
            Concluir("Sincronização criada. Guarde a senha: ela é pedida em cada aparelho novo e não pode ser recuperada.");
    }

    private void Concluir(string mensagem)
    {
        Senha = string.Empty;
        ConfirmacaoSenha = string.Empty;
        PastaEscolhida = null;
        ContaConectada = null;
        Notificacao.Sucesso(mensagem, "Sincronização");
        _ = AtualizarAparelhosAsync();
    }

    /// <summary>Leva a sincronização da pasta para a conta do Google, para o celular poder participar.</summary>
    [RelayCommand]
    private async Task MigrarParaGoogle()
    {
        if (!await _dialogos.ConfirmarAsync("Mover para a conta do Google",
                "O celular não enxerga a pasta do computador: para ele participar, a sincronização passa a ficar na área do " +
                "aplicativo na sua conta do Google, acessada pela internet.\n\n" +
                "Os arquivos da pasta são copiados para lá e a senha continua a mesma. Nada muda nos dados deste computador.\n\n" +
                "Se outro computador também usa esta pasta, depois mude-o da mesma forma (com a mesma conta).",
                "Conectar e mover"))
            return;

        if (await ConectarAsync() is not { } conta) return;
        if (await ExecutarAsync(() => Sincronizador.MigrarParaGoogleAsync(conta)))
        {
            Notificacao.Sucesso("A sincronização agora está na sua conta do Google. A pasta antiga " +
                                "(ControleFinanceiro-Sync) não é mais usada e pode ser apagada.", "Sincronização");
            _ = AtualizarAparelhosAsync();
        }
    }

    [RelayCommand]
    private async Task Reconectar()
    {
        if (await ConectarAsync() is not { } conta) return;
        if (await ExecutarAsync(() => Sincronizador.ReconectarGoogleAsync(conta)))
            Notificacao.Sucesso("Conta do Google conectada de novo.", "Sincronização");
    }

    [RelayCommand]
    private async Task SincronizarAgora()
    {
        ResultadoSincronizacao? resultado = null;
        if (!await ExecutarAsync(async () => resultado = await Sincronizador.SincronizarAsync(manual: true)) || resultado is null) return;

        var partes = new List<string>();
        if (resultado.Enviadas > 0) partes.Add($"{resultado.Enviadas} alteração(ões) enviada(s)");
        if (resultado.Recebidas > 0) partes.Add($"{resultado.Recebidas} recebida(s)");
        if (resultado.Conflitos > 0) partes.Add($"{resultado.Conflitos} conflito(s) resolvido(s) pela alteração mais recente");
        if (resultado.Adiadas > 0) partes.Add($"{resultado.Adiadas} aguardando dados que ainda não chegaram");
        Notificacao.Sucesso(partes.Count == 0 ? "Tudo em dia: nada novo para enviar ou receber." : string.Join("; ", partes) + ".", "Sincronização");
    }

    [RelayCommand]
    private async Task Desativar()
    {
        if (!await _dialogos.ConfirmarAsync("Desativar a sincronização",
                "Este computador para de enviar e receber alterações. Os dados dele continuam aqui, e os outros aparelhos " +
                "continuam sincronizando entre si.\n\nPara voltar depois, entre na sincronização de novo (com a senha).",
                "Desativar", destrutivo: true))
            return;

        if (await ExecutarAsync(Sincronizador.DesativarAsync))
        {
            Aparelhos = [];
            Notificacao.Sucesso("Sincronização desativada neste computador.");
        }
    }
}
