using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Lembretes;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Tela "Lembretes" (aba Mais): ligar os avisos de contas a vencer, o que entra neles e os lembretes de hoje.</summary>
public sealed partial class LembretesConfigViewModel(INotificacao notificacao, ILembreteService lembretes) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissaoNegada))]
    private bool _ativos;

    [ObservableProperty] private string _dias = "3";
    [ObservableProperty] private bool _faturaFechando = true;
    [ObservableProperty] private bool _orcamentos = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemLembretes))]
    private IReadOnlyList<Lembrete> _hoje = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissaoNegada))]
    private bool _permitidas = true;

    public bool TemLembretes => Hoje.Count > 0;

    /// <summary>Ligou, mas o Android não deixa notificar (permissão negada ou notificações do app desligadas).</summary>
    public bool PermissaoNegada => Ativos && !Permitidas;

    private bool _carregando;

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        _carregando = true;
        try
        {
            var config = ConfiguracaoLembretesCelular.Ler(App.PastaDados);
            Ativos = config.Ativos;
            Dias = config.DiasAntesDoVencimento.ToString();
            FaturaFechando = config.FaturaFechando;
            Orcamentos = config.Orcamentos;
            Permitidas = App.NotificacoesPermitidas?.Invoke() ?? true;
        }
        finally
        {
            _carregando = false;
        }

        await AtualizarHojeAsync();
    });

    private async Task AtualizarHojeAsync() => Hoje = await lembretes.CalcularAsync(Montar().Opcoes());

    private ConfiguracaoLembretesCelular Montar() => new()
    {
        Ativos = Ativos,
        DiasAntesDoVencimento = int.TryParse(Dias, out var d) ? d : 3,
        FaturaFechando = FaturaFechando,
        Orcamentos = Orcamentos,
    };

    partial void OnAtivosChanged(bool value)
    {
        if (_carregando) return;
        if (value)
        {
            App.PedirPermissaoNotificacoes?.Invoke();
            _ = AcompanharPermissaoAsync();
        }

        Gravar();
    }

    /// <summary>Enquanto a janela de permissão do Android está aberta: atualiza o aviso assim que a pessoa responder.</summary>
    private async Task AcompanharPermissaoAsync()
    {
        for (var i = 0; i < 40 && !(Permitidas = App.NotificacoesPermitidas?.Invoke() ?? true); i++)
            await Task.Delay(500);
    }

    partial void OnDiasChanged(string value) => Gravar();
    partial void OnFaturaFechandoChanged(bool value) => Gravar();
    partial void OnOrcamentosChanged(bool value) => Gravar();

    private void Gravar()
    {
        if (_carregando) return;
        try
        {
            Montar().Gravar(App.PastaDados);
            App.AgendarLembretes?.Invoke(true);
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
            Notificacao.Erro($"Não foi possível salvar os lembretes: {ex.Message}");
        }

        _ = ExecutarAsync(AtualizarHojeAsync);
    }

    /// <summary>Mostra agora a notificação com todos os lembretes de hoje (para conferir como chega).</summary>
    [RelayCommand]
    private async Task AvisarAgora()
    {
        Permitidas = App.NotificacoesPermitidas?.Invoke() ?? true;
        AvisoLembretes? aviso = null;
        if (!await ExecutarAsync(async () => aviso = await VerificacaoLembretes.VerificarAsync(lembretes, App.PastaDados, DateTime.Now, todos: true)))
            return;
        if (aviso is null) return;

        if (App.MostrarNotificacao is { } mostrar && Permitidas) mostrar(aviso);
        else Notificacao.Aviso(aviso.Texto, aviso.Titulo);
    }

    [RelayCommand]
    private void AbrirConfiguracoes() => App.AbrirConfiguracaoNotificacoes?.Invoke();
}
