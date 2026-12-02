using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Um aparelho na lista da sincronização.</summary>
public sealed record AparelhoMovel(AparelhoSincronizado Aparelho)
{
    public bool EhCelular => Aparelho.Plataforma.Equals("Android", StringComparison.OrdinalIgnoreCase);

    public string Detalhe =>
        (Aparelho.EsteAparelho ? "Este aparelho · " : string.Empty) +
        (Aparelho.UltimoEnvio is { } quando ? $"último envio {quando:dd/MM 'às' HH:mm}" : "ainda não enviou alterações");
}

/// <summary>
/// Tela Sincronizar do celular: escolhe a pasta ControleFinanceiro-Sync do Google Drive (a mesma do computador)
/// — ou, se esta versão tiver as credenciais do Google, conecta a conta — e entra na sincronização.
/// </summary>
public sealed partial class SincronizacaoMovelViewModel : PaginaViewModel
{
    private readonly IDialogos _dialogos;
    private CancellationTokenSource? _conexao;

    public SincronizacaoMovelViewModel(INotificacao notificacao, IDialogos dialogos, Sincronizador sincronizador) : base(notificacao)
    {
        _dialogos = dialogos;
        Sincronizador = sincronizador;
    }

    public Sincronizador Sincronizador { get; }

    /// <summary>Marcador (acesso permanente do Android) da pasta escolhida.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TemDestino), nameof(SemDestino), nameof(PedirConfirmacao), nameof(TextoBotao), nameof(Explicacao))]
    private string? _pastaEscolhida;

    [ObservableProperty] private string? _descricaoPasta;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PedirConfirmacao), nameof(TextoBotao), nameof(Explicacao))]
    private bool _pastaTemSincronizacao;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TemDestino), nameof(SemDestino), nameof(PedirConfirmacao), nameof(TextoBotao), nameof(Explicacao), nameof(Destino))]
    private ContaGoogle? _contaConectada;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PedirConfirmacao), nameof(TextoBotao), nameof(Explicacao))]
    private bool _contaTemSincronizacao;

    [ObservableProperty] private bool _conectando;
    [ObservableProperty] private string _nomeAparelho = App.NomeAparelho;
    [ObservableProperty] private string _senha = string.Empty;
    [ObservableProperty] private string _confirmacaoSenha = string.Empty;
    [ObservableProperty] private IReadOnlyList<AparelhoMovel> _aparelhos = [];

    private bool UsaConta => ContaConectada is not null;
    public bool TemDestino => PastaEscolhida is not null || ContaConectada is not null;
    public bool SemDestino => !TemDestino;
    private bool JaExiste => UsaConta ? ContaTemSincronizacao : PastaTemSincronizacao;
    public bool PedirConfirmacao => TemDestino && !JaExiste;
    public string TextoBotao => JaExiste ? "Entrar na sincronização" : "Criar sincronização";

    /// <summary>Onde a sincronização vai ficar, para mostrar na tela.</summary>
    public string Destino => UsaConta ? ContaConectada!.Email ?? "Conta do Google" : DescricaoPasta ?? "Pasta escolhida";

    public string Explicacao => JaExiste
        ? "Encontramos a sincronização do computador. Ao entrar, os dados deste celular são substituídos pelos da " +
          "sincronização (os do computador e dos outros aparelhos). Digite a mesma senha usada no computador."
        : UsaConta
            ? "Esta conta ainda não tem uma sincronização. Se o computador está movendo a dele para esta conta agora, espere terminar " +
              "e toque em Trocar › Conectar conta do Google de novo. Senão, crie uma nova aqui, com os dados deste celular."
            : "Esta pasta não tem uma sincronização. Confira se escolheu a ControleFinanceiro-Sync (dentro de Meu Drive) — " +
              "ou crie uma nova aqui, com os dados deste celular.";

    partial void OnDescricaoPastaChanged(string? value) => OnPropertyChanged(nameof(Destino));

    /// <summary>A lista de aparelhos consulta a pasta inteira (lenta no Drive do celular): é atualizada ao abrir a tela
    /// e depois de "Sincronizar agora", não a cada sincronização automática.</summary>
    public override async Task CarregarAsync()
    {
        if (Sincronizador.Ativa) await AtualizarAparelhosAsync();
    }

    private async Task AtualizarAparelhosAsync()
    {
        try
        {
            Aparelhos = (await Sincronizador.ListarAparelhosAsync()).Select(a => new AparelhoMovel(a)).ToList();
        }
        catch (Exception ex) when (ex is IOException or RegraNegocioException)
        {
            // Sem acesso no momento: a lista fica como estava (o erro aparece na situação).
        }
    }

    // ───────────────────────────── Pasta ─────────────────────────────

    [RelayCommand]
    private async Task EscolherPasta()
    {
        if (TopLevel.GetTopLevel(App.Raiz)?.StorageProvider is not { CanPickFolder: true } armazenamento)
        {
            Notificacao.Aviso("Este aparelho não oferece o seletor de pastas.");
            return;
        }

        var escolhidas = await armazenamento.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha a pasta ControleFinanceiro-Sync (Google Drive)",
        });
        if (escolhidas.Count > 0) await UsarPastaAsync(escolhidas[0]);
    }

    /// <summary>Guarda o acesso à pasta e confere se ela tem a sincronização (a prévia do Windows chama direto).</summary>
    public async Task UsarPastaAsync(IStorageFolder pasta)
    {
        await ExecutarAsync(async () =>
        {
            var marcador = await ArmazenamentoSaf.GuardarAcessoAsync(pasta);
            var existe = await Sincronizador.ExisteNaPastaAsync(marcador);
            ContaConectada = null;
            DescricaoPasta = pasta.Path.ToString().Contains("com.google.android.apps.docs", StringComparison.Ordinal)
                ? "Pasta ControleFinanceiro-Sync (Google Drive)"
                : "Pasta ControleFinanceiro-Sync";
            PastaTemSincronizacao = existe;
            PastaEscolhida = marcador;
        });
    }

    // ───────────────────────────── Conta do Google (opcional) ─────────────────────────────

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
        PastaEscolhida = null;
        ContaTemSincronizacao = existe;
        ContaConectada = conta;
    }

    [RelayCommand]
    private void Trocar()
    {
        PastaEscolhida = null;
        ContaConectada = null;
    }

    // ───────────────────────────── Ativar ─────────────────────────────

    [RelayCommand]
    private async Task Ativar()
    {
        if (!TemDestino) return;
        if (string.IsNullOrWhiteSpace(NomeAparelho))
        {
            Notificacao.Aviso("Dê um nome a este celular (aparece na lista de aparelhos).");
            return;
        }

        var nome = NomeAparelho.Trim();
        if (JaExiste)
        {
            if (!await _dialogos.ConfirmarAsync("Entrar na sincronização",
                    "Os dados deste celular serão substituídos pelos da sincronização. Antes disso é feita uma cópia de segurança.",
                    "Entrar e substituir", destrutivo: true))
                return;

            if (await ExecutarAsync(() => UsaConta
                    ? Sincronizador.EntrarNoGoogleAsync(ContaConectada!, Senha, nome)
                    : Sincronizador.EntrarNaPastaAsync(PastaEscolhida!, Senha, nome, DescricaoPasta)))
                Concluir("Pronto! Este celular agora está sincronizado.");
            return;
        }

        // A sincronização pode ter aparecido depois da conferência (o computador ainda estava copiando para a conta):
        // confere de novo antes de criar outra.
        var apareceu = false;
        if (!await ExecutarAsync(async () => apareceu = UsaConta
                ? await Sincronizador.ExisteNoGoogleAsync(ContaConectada!)
                : await Sincronizador.ExisteNaPastaAsync(PastaEscolhida!)))
            return;
        if (apareceu)
        {
            if (UsaConta) ContaTemSincronizacao = true;
            else PastaTemSincronizacao = true;
            Notificacao.Aviso("Encontramos a sincronização do computador. Confira a senha e toque em \"Entrar na sincronização\".");
            return;
        }

        if (Senha != ConfirmacaoSenha)
        {
            Notificacao.Aviso("A confirmação não é igual à senha.");
            return;
        }

        if (await ExecutarAsync(() => UsaConta
                ? Sincronizador.CriarNoGoogleAsync(ContaConectada!, Senha, nome)
                : Sincronizador.CriarNaPastaAsync(PastaEscolhida!, Senha, nome, DescricaoPasta)))
            Concluir("Sincronização criada. Guarde a senha: ela é pedida em cada aparelho novo.");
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

    // ───────────────────────────── Ativa ─────────────────────────────

    [RelayCommand]
    private async Task SincronizarAgora()
    {
        ResultadoSincronizacao? resultado = null;
        if (!await ExecutarAsync(async () => resultado = await Sincronizador.SincronizarAsync(manual: true)) || resultado is null) return;
        _ = AtualizarAparelhosAsync();

        var partes = new List<string>();
        if (resultado.Enviadas > 0) partes.Add($"{resultado.Enviadas} enviada(s)");
        if (resultado.Recebidas > 0) partes.Add($"{resultado.Recebidas} recebida(s)");
        if (resultado.Conflitos > 0) partes.Add($"{resultado.Conflitos} conflito(s) resolvido(s)");
        Notificacao.Sucesso(partes.Count == 0 ? "Tudo em dia." : string.Join(", ", partes) + ".", "Sincronização");
    }

    [RelayCommand]
    private async Task Reconectar()
    {
        if (await ConectarAsync() is not { } conta) return;
        if (await ExecutarAsync(() => Sincronizador.ReconectarGoogleAsync(conta)))
            Notificacao.Sucesso("Conta do Google conectada de novo.", "Sincronização");
    }

    [RelayCommand]
    private async Task Desativar()
    {
        if (!await _dialogos.ConfirmarAsync("Desativar a sincronização",
                "Este celular para de enviar e receber alterações. Os dados continuam aqui. Para voltar, entre de novo (com a senha).",
                "Desativar", destrutivo: true))
            return;

        if (await ExecutarAsync(Sincronizador.DesativarAsync))
        {
            Aparelhos = [];
            Notificacao.Sucesso("Sincronização desativada neste celular.");
        }
    }
}
