using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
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

/// <summary>Tela Sincronização: liga este computador a uma pasta do Google Drive (ou outra pasta sincronizada).</summary>
public partial class SincronizacaoViewModel : PaginaViewModel
{
    private readonly IDialogos _dialogos;
    private readonly ISincronizacaoService _servico;

    public SincronizacaoViewModel(INotificacao notificacao, IDialogos dialogos, Sincronizador sincronizador, ISincronizacaoService servico)
        : base(notificacao)
    {
        _dialogos = dialogos;
        _servico = servico;
        Sincronizador = sincronizador;
        Sincronizador.PropertyChanged += AoMudarSincronizador;
    }

    public Sincronizador Sincronizador { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemPasta), nameof(TextoBotao), nameof(ExplicacaoPasta))]
    private string? _pastaEscolhida;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TextoBotao), nameof(ExplicacaoPasta))]
    private bool _pastaTemSincronizacao;

    [ObservableProperty] private string _nomeAparelho = Environment.MachineName;
    [ObservableProperty] private string _senha = string.Empty;
    [ObservableProperty] private string _confirmacaoSenha = string.Empty;
    [ObservableProperty] private string? _sugestaoGoogleDrive;
    [ObservableProperty] private IReadOnlyList<LinhaAparelho> _aparelhos = [];

    public bool TemPasta => PastaEscolhida is not null;
    public bool TemSugestao => SugestaoGoogleDrive is not null && SugestaoGoogleDrive != PastaEscolhida;
    public string TextoBotao => PastaTemSincronizacao ? "Entrar na sincronização" : "Criar sincronização";

    public string ExplicacaoPasta => PastaEscolhida is null ? string.Empty
        : PastaTemSincronizacao
            ? "Esta pasta já tem uma sincronização (criada em outro aparelho). Ao entrar, os dados deste computador são " +
              "substituídos pelos da sincronização — antes, é feito um backup automático."
            : "Uma sincronização nova será criada nesta pasta com todos os dados deste computador. Depois, use a mesma " +
              "pasta e a mesma senha nos outros aparelhos.";

    partial void OnSugestaoGoogleDriveChanged(string? value) => OnPropertyChanged(nameof(TemSugestao));

    partial void OnPastaEscolhidaChanged(string? value)
    {
        PastaTemSincronizacao = value is not null && _servico.PastaTemSincronizacao(value);
        OnPropertyChanged(nameof(TemSugestao));
    }

    private void AoMudarSincronizador(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Sincronizador.UltimaSincronizacao) && Sincronizador.Ativa) _ = AtualizarAparelhosAsync();
    }

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        SugestaoGoogleDrive = ProcurarGoogleDrive();
        if (Sincronizador.Ativa) await AtualizarAparelhosAsync();
    });

    private async Task AtualizarAparelhosAsync()
    {
        if (Sincronizador.Pasta is not { } pasta) return;
        try
        {
            Aparelhos = (await _servico.ListarAparelhosAsync(pasta)).Select(a => new LinhaAparelho(a)).ToList();
        }
        catch (IOException ex)
        {
            App.RegistrarErro(ex);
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

    [RelayCommand]
    private async Task Ativar()
    {
        if (PastaEscolhida is not { } pasta) return;
        if (string.IsNullOrWhiteSpace(NomeAparelho))
        {
            Notificacao.Aviso("Dê um nome a este computador (aparece na lista de aparelhos).");
            return;
        }

        if (PastaTemSincronizacao)
        {
            if (!await _dialogos.ConfirmarAsync("Entrar na sincronização",
                    "Os dados deste computador serão substituídos pelos da sincronização (de todos os aparelhos).\n\n" +
                    "Antes disso é feito um backup \"Antes de restaurar\", para você poder voltar atrás na tela Backup.",
                    "Entrar e substituir", destrutivo: true))
                return;

            if (await ExecutarAsync(() => Sincronizador.EntrarAsync(pasta, Senha, NomeAparelho.Trim())))
                Concluir("Pronto! Este computador agora está sincronizado.");
            return;
        }

        if (Senha != ConfirmacaoSenha)
        {
            Notificacao.Aviso("A confirmação não é igual à senha.");
            return;
        }

        if (await ExecutarAsync(() => Sincronizador.CriarAsync(pasta, Senha, NomeAparelho.Trim())))
            Concluir("Sincronização criada. Guarde a senha: ela é pedida em cada aparelho novo e não pode ser recuperada.");
    }

    private void Concluir(string mensagem)
    {
        Senha = string.Empty;
        ConfirmacaoSenha = string.Empty;
        PastaEscolhida = null;
        Notificacao.Sucesso(mensagem, "Sincronização");
        _ = AtualizarAparelhosAsync();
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
