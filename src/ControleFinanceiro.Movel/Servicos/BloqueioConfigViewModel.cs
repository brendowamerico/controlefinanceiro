using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Seguranca;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Tela "Bloqueio do app" (aba Mais): ativar com PIN, digital, tempo até bloquear, trocar o PIN e desativar.</summary>
public sealed partial class BloqueioConfigViewModel(INotificacao notificacao, BloqueioViewModel bloqueio) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Inativo))]
    private bool _ativo;

    [ObservableProperty] private bool _usarDigital;
    [ObservableProperty] private string _minutos = "1";
    [ObservableProperty] private bool _esconderNosRecentes = true;

    [ObservableProperty] private string _pinAtual = string.Empty;
    [ObservableProperty] private string _novoPin = string.Empty;
    [ObservableProperty] private string _confirmarPin = string.Empty;
    [ObservableProperty] private string? _erro;

    public bool Inativo => !Ativo;
    public bool DigitalDisponivel => App.DigitalDisponivel?.Invoke() == true;

    private bool _carregando;

    public override Task CarregarAsync()
    {
        _carregando = true;
        var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
        Ativo = config.Ativo;
        UsarDigital = config.UsarDigital;
        EsconderNosRecentes = config.EsconderNosRecentes;
        Minutos = config.MinutosParaBloquear.ToString();
        LimparCampos();
        OnPropertyChanged(nameof(DigitalDisponivel));
        _carregando = false;
        return Task.CompletedTask;
    }

    private void LimparCampos()
    {
        PinAtual = NovoPin = ConfirmarPin = string.Empty;
        Erro = null;
    }

    // Digital e tempo: valem na hora (o PIN continua o mesmo).
    partial void OnUsarDigitalChanged(bool value) => GravarPreferencias();
    partial void OnEsconderNosRecentesChanged(bool value) => GravarPreferencias();
    partial void OnMinutosChanged(string value) => GravarPreferencias();

    private void GravarPreferencias()
    {
        if (_carregando || !Ativo) return;
        var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
        config.UsarDigital = UsarDigital;
        config.EsconderNosRecentes = EsconderNosRecentes;
        config.MinutosParaBloquear = int.TryParse(Minutos, out var m) ? m : 1;
        Gravar(config);
    }

    /// <summary>Confere o PIN novo (regras e confirmação); devolve falso e mostra o motivo se não servir.</summary>
    private bool NovoPinValido()
    {
        if (Pin.Validar(NovoPin) is { } problema)
        {
            Erro = problema;
            return false;
        }

        if (NovoPin != ConfirmarPin)
        {
            Erro = "A confirmação não é igual ao PIN.";
            return false;
        }

        return true;
    }

    [RelayCommand]
    private void Ativar()
    {
        if (!NovoPinValido()) return;
        var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
        config.DefinirPin(NovoPin);
        config.UsarDigital = UsarDigital;
        config.EsconderNosRecentes = EsconderNosRecentes;
        config.MinutosParaBloquear = int.TryParse(Minutos, out var m) ? m : 1;
        Gravar(config);
        Ativo = true;
        LimparCampos();
        Notificacao.Sucesso(DigitalDisponivel && UsarDigital
            ? "Bloqueio ativado. Ao abrir, use a digital ou o PIN."
            : "Bloqueio ativado. Ao abrir, digite o PIN.");
    }

    [RelayCommand]
    private void TrocarPin()
    {
        var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
        if (!config.Conferir(PinAtual))
        {
            Erro = "O PIN atual não confere.";
            return;
        }

        if (!NovoPinValido()) return;
        config.DefinirPin(NovoPin);
        Gravar(config);
        LimparCampos();
        Notificacao.Sucesso("PIN trocado.");
    }

    [RelayCommand]
    private void Desativar()
    {
        var config = ConfiguracaoBloqueio.Ler(App.PastaDados);
        if (!config.Conferir(PinAtual))
        {
            Erro = "Digite o PIN atual para desativar.";
            return;
        }

        config.Desativar();
        Gravar(config);
        Ativo = false;
        LimparCampos();
        Notificacao.Sucesso("Bloqueio desativado.");
    }

    private void Gravar(ConfiguracaoBloqueio config)
    {
        try
        {
            config.Gravar(App.PastaDados);
            bloqueio.Recarregar();
        }
        catch (IOException ex)
        {
            RegistroErros.Registrar(ex);
            Notificacao.Erro($"Não foi possível salvar o bloqueio: {ex.Message}");
        }
    }
}
