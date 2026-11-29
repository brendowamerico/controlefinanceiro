using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Um lembrete na lista, com o ícone e a cor do tipo.</summary>
public sealed record LinhaLembrete(Lembrete Lembrete)
{
    public SymbolRegular Icone => Lembrete.Tipo switch
    {
        TipoLembrete.ContaAtrasada => SymbolRegular.Warning24,
        TipoLembrete.FaturaVencendo or TipoLembrete.FaturaFechando => SymbolRegular.Payment24,
        TipoLembrete.Orcamento => SymbolRegular.TargetArrow24,
        TipoLembrete.ImportarExtrato => SymbolRegular.ArrowImport24,
        TipoLembrete.Cobranca => SymbolRegular.MoneyHand24,
        _ => SymbolRegular.CalendarClock24,
    };
}

/// <summary>Tela Lembretes: o que está pendente agora e as preferências das notificações e da bandeja.</summary>
public partial class LembretesViewModel(INotificacao notificacao, Bandeja bandeja, ILembreteService lembretes) : PaginaViewModel(notificacao)
{
    private bool _carregando;

    [ObservableProperty] private IReadOnlyList<LinhaLembrete> _lista = [];

    [ObservableProperty] private bool _ativos;
    [ObservableProperty] private int _diasAntesDoVencimento;
    [ObservableProperty] private bool _faturaFechando;
    [ObservableProperty] private bool _orcamentos;
    [ObservableProperty] private bool _importarExtrato;
    [ObservableProperty] private int _diaParaImportar;
    [ObservableProperty] private bool _manterNaBandeja;
    [ObservableProperty] private bool _iniciarComWindows;

    public bool TemLembretes => Lista.Count > 0;

    /// <summary>As notificações dependem do ícone na bandeja (desligado só no modo de captura de telas).</summary>
    public bool BandejaAtiva => bandeja.Ativa;

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var c = bandeja.Configuracoes;
        _carregando = true;
        Ativos = c.Ativos;
        DiasAntesDoVencimento = c.DiasAntesDoVencimento;
        FaturaFechando = c.FaturaFechando;
        Orcamentos = c.Orcamentos;
        ImportarExtrato = c.ImportarExtrato;
        DiaParaImportar = c.DiaParaImportar;
        ManterNaBandeja = c.ManterNaBandeja;
        IniciarComWindows = c.IniciarComWindows;
        _carregando = false;

        await AtualizarListaAsync();
    });

    private async Task AtualizarListaAsync()
    {
        Lista = (await lembretes.CalcularAsync(bandeja.Configuracoes.Opcoes())).Select(l => new LinhaLembrete(l)).ToList();
        OnPropertyChanged(nameof(TemLembretes));
    }

    /// <summary>Cada mudança é gravada na hora; as que mudam a lista a recalculam.</summary>
    partial void OnAtivosChanged(bool value) => Gravar(c => c.Ativos = value, recalcular: false);
    partial void OnDiasAntesDoVencimentoChanged(int value) => Gravar(c => c.DiasAntesDoVencimento = Math.Clamp(value, 0, 30));
    partial void OnFaturaFechandoChanged(bool value) => Gravar(c => c.FaturaFechando = value);
    partial void OnOrcamentosChanged(bool value) => Gravar(c => c.Orcamentos = value);
    partial void OnImportarExtratoChanged(bool value) => Gravar(c => c.ImportarExtrato = value);
    partial void OnDiaParaImportarChanged(int value) => Gravar(c => c.DiaParaImportar = Math.Clamp(value, 1, 28));
    partial void OnManterNaBandejaChanged(bool value) => Gravar(c => c.ManterNaBandeja = value, recalcular: false);
    partial void OnIniciarComWindowsChanged(bool value) => Gravar(c => c.IniciarComWindows = value, recalcular: false);

    private void Gravar(Action<ConfiguracoesLembretes> alterar, bool recalcular = true)
    {
        if (_carregando) return;
        alterar(bandeja.Configuracoes);
        try
        {
            bandeja.SalvarConfiguracoes();
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex);
            Notificacao.Erro("Não foi possível salvar a configuração dos lembretes.");
            return;
        }

        if (recalcular) _ = ExecutarAsync(AtualizarListaAsync);
    }

    [RelayCommand]
    private async Task VerificarAgora()
    {
        await bandeja.VerificarAsync(todos: true);
        await ExecutarAsync(AtualizarListaAsync);
    }

    [RelayCommand]
    private void TestarNotificacao() =>
        bandeja.Notificar("Teste do Controle Financeiro", "As notificações estão funcionando. Os lembretes aparecem assim, aqui no canto da tela.");
}
