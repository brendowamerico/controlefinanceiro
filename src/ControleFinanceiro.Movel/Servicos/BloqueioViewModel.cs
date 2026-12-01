using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Seguranca;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Tela de bloqueio (sobre todo o app): PIN no teclado próprio ou digital. Bloqueia ao abrir e ao voltar do segundo
/// plano depois do tempo escolhido. O PIN nunca fica guardado, só o hash (veja <see cref="ConfiguracaoBloqueio"/>).
/// </summary>
public sealed partial class BloqueioViewModel : ObservableObject
{
    private TentativasPin _tentativas = new();
    private DateTime? _saiuEm;
    private bool _pedindoDigital;
    private CancellationTokenSource? _contagem;

    public ConfiguracaoBloqueio Configuracao { get; private set; } = ConfiguracaoBloqueio.Ler(App.PastaDados);

    [ObservableProperty] private bool _bloqueado;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Pontos))]
    private string _digitado = string.Empty;

    [ObservableProperty] private string? _mensagem;
    [ObservableProperty] private bool _mostrarAjuda;

    /// <summary>Uma bolinha por dígito do PIN (cheia = já digitado).</summary>
    public IReadOnlyList<bool> Pontos => Enumerable.Range(0, Math.Max(Configuracao.Tamanho, 4)).Select(i => i < Digitado.Length).ToList();

    public bool PodeUsarDigital => Configuracao.UsarDigital && App.DigitalDisponivel?.Invoke() == true && App.PedirDigital is not null;

    /// <summary>Relê o arquivo (depois de ativar, trocar o PIN ou desativar na tela de configuração).</summary>
    public void Recarregar()
    {
        Configuracao = ConfiguracaoBloqueio.Ler(App.PastaDados);
        _tentativas = new TentativasPin(Configuracao.Erros, Configuracao.EsperarAte);
        OnPropertyChanged(nameof(Pontos));
        OnPropertyChanged(nameof(PodeUsarDigital));
        AplicarProtecaoDaTela();
        if (!Configuracao.Ativo) Desbloquear();
    }

    /// <summary>Com o bloqueio ligado (e a opção marcada), o Android esconde o conteúdo nos apps recentes.</summary>
    private void AplicarProtecaoDaTela()
    {
        try
        {
            App.ProtegerTela?.Invoke(Configuracao.Ativo && Configuracao.EsconderNosRecentes);
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
        }
    }

    /// <summary>Grava os erros e a espera no arquivo do bloqueio (fechar o app não zera a contagem).</summary>
    private void GravarTentativas()
    {
        try
        {
            var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
            if (!config.Ativo) return;
            config.Erros = Configuracao.Erros = _tentativas.Erros;
            config.EsperarAte = Configuracao.EsperarAte = _tentativas.EsperarAte;
            config.Gravar(App.PastaDados);
        }
        catch (IOException ex)
        {
            RegistroErros.Registrar(ex);
        }
    }

    /// <summary>Ao abrir o app.</summary>
    public void BloquearSeAtivo()
    {
        Recarregar();
        if (Configuracao.Ativo) Bloquear();
    }

    private void Bloquear()
    {
        Digitado = string.Empty;
        Mensagem = null;
        MostrarAjuda = false;
        OnPropertyChanged(nameof(PodeUsarDigital));
        Bloqueado = true;
        // Reabriu durante a espera de muitas tentativas: continua contando.
        if (_tentativas.Aguardando(DateTime.Now)) _ = ContarEsperaAsync();
    }

    private void Desbloquear()
    {
        var tinhaErros = _tentativas.Erros > 0 || _tentativas.EsperarAte is not null;
        _tentativas.Acertou();
        if (tinhaErros) GravarTentativas();
        _contagem?.Cancel();
        Digitado = string.Empty;
        Mensagem = null;
        _saiuEm = null;
        Bloqueado = false;
    }

    /// <summary>O app foi para o segundo plano.</summary>
    public void Saiu()
    {
        // O próprio pedido de digital tira o app da frente por um instante: não conta.
        if (!_pedindoDigital && !Bloqueado) _saiuEm = DateTime.Now;
    }

    /// <summary>O app voltou para a frente.</summary>
    public void Voltou()
    {
        if (_pedindoDigital || Bloqueado || _saiuEm is not { } saiu) return;
        _saiuEm = null;
        if (!Configuracao.DeveBloquear(saiu, DateTime.Now)) return;
        Bloquear();
        _ = TentarDigitalAsync();
    }

    /// <summary>Pede a digital sozinho (ao abrir e ao voltar), se a pessoa usa.</summary>
    public Task TentarDigitalAsync() => Bloqueado && PodeUsarDigital ? UsarDigital() : Task.CompletedTask;

    [RelayCommand]
    private async Task UsarDigital()
    {
        if (_pedindoDigital || App.PedirDigital is not { } pedir) return;
        _pedindoDigital = true;
        try
        {
            if (await pedir()) Desbloquear();
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
        }
        finally
        {
            _pedindoDigital = false;
        }
    }

    [RelayCommand]
    private void Digito(string? digito)
    {
        if (digito is not { Length: 1 } || !char.IsAsciiDigit(digito[0])) return;
        if (_tentativas.Aguardando(DateTime.Now)) return;
        if (Digitado.Length >= Pin.Maximo) return;

        Digitado += digito;
        Mensagem = null;
        if (Digitado.Length < Configuracao.Tamanho) return;

        if (Configuracao.Conferir(Digitado))
        {
            Desbloquear();
            return;
        }

        Digitado = string.Empty;
        _tentativas.Errou(DateTime.Now);
        GravarTentativas();
        if (_tentativas.Aguardando(DateTime.Now)) _ = ContarEsperaAsync();
        else Mensagem = $"PIN errado. Tentativa {_tentativas.Erros % TentativasPin.PorRodada} de {TentativasPin.PorRodada}.";
    }

    [RelayCommand]
    private void Apagar()
    {
        if (Digitado.Length > 0) Digitado = Digitado[..^1];
    }

    [RelayCommand]
    private void Ajuda() => MostrarAjuda = !MostrarAjuda;

    /// <summary>Depois de muitas tentativas: mostra quanto falta e libera o teclado no fim.</summary>
    private async Task ContarEsperaAsync()
    {
        _contagem?.Cancel();
        var cts = _contagem = new CancellationTokenSource();
        try
        {
            while (_tentativas.Aguardando(DateTime.Now))
            {
                Mensagem = $"Muitas tentativas erradas. Tente de novo em {Math.Ceiling(_tentativas.Falta(DateTime.Now).TotalSeconds):0} s.";
                await Task.Delay(1000, cts.Token);
            }

            Mensagem = null;
        }
        catch (TaskCanceledException)
        {
        }
    }
}
