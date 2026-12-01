using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Uma notificação na lista, com o texto já pronto para a tela.</summary>
public sealed record ItemNotificacao(NotificacaoBancaria Notificacao)
{
    public bool EhReceita => Notificacao.Tipo == TipoTransacao.Receita;
    public string ValorTexto => (EhReceita ? "+ " : "- ") + Notificacao.Valor.ToString("C");

    /// <summary>Com sinal, para a cor (verde entra, vermelho sai).</summary>
    public decimal ValorComSinal => EhReceita ? Notificacao.Valor : -Notificacao.Valor;
    public string Titulo => Notificacao.Descricao.Length > 0 ? Notificacao.Descricao : EhReceita ? "Recebimento" : "Pagamento";

    public string Detalhe => $"{Notificacao.App} · {Notificacao.RecebidaEm:dd/MM 'às' HH:mm}" +
                             (Notificacao.FinalCartao is { } final ? $" · cartão final {final}" : string.Empty);
}

/// <summary>
/// Tela "Notificações dos bancos" (celular): as movimentações lidas das notificações, para lançar (abre o editor de
/// transação já preenchido) ou ignorar. Também é onde se libera o acesso às notificações.
/// </summary>
public sealed partial class NotificacoesBancosViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    ShellViewModel shell,
    Core.Abstracoes.ITransacaoService transacoes) : PaginaViewModel(notificacao)
{
    public ObservableCollection<ItemNotificacao> Itens { get; } = [];

    /// <summary>Lançadas sozinhas (bancos confiáveis) nos últimos 30 dias.</summary>
    public ObservableCollection<ItemNotificacao> Automaticas { get; } = [];

    /// <summary>Apps de banco já vistos, com a opção de lançar sozinho.</summary>
    public ObservableCollection<AppBanco> Apps { get; } = [];

    [ObservableProperty] private bool _temAutomaticas;
    [ObservableProperty] private bool _temApps;

    [RelayCommand]
    private Task AlternarConfiavel(AppBanco? app)
    {
        if (app is null) return Task.CompletedTask;
        CaixaNotificacoes.DefinirConfiavel(App.PastaDados, app.Pacote, !app.Confiavel);
        if (!app.Confiavel)
            Notificacao.Sucesso(app.TemOrigem
                ? $"As próximas movimentações do {app.App} serão lançadas sozinhas."
                : $"As próximas do {app.App} serão lançadas sozinhas quando trouxerem o final de um cartão cadastrado. Lance uma à mão para o app aprender a conta.");
        return CarregarAsync();
    }

    /// <summary>Exclui a transação lançada sozinha e devolve a movimentação para a lista de conferir.</summary>
    [RelayCommand]
    private async Task Desfazer(ItemNotificacao? item)
    {
        if (item is null) return;
        if (!await dialogos.ConfirmarAsync("Desfazer lançamento",
                $"A transação \"{item.Titulo}\" ({item.ValorTexto}) é excluída e a movimentação volta para a lista de conferir.",
                "Desfazer", destrutivo: true))
            return;

        if (item.Notificacao.TransacaoId is { } id && !await ExecutarAsync(() => transacoes.ExcluirAsync(id))) return;
        CaixaNotificacoes.Desfazer(App.PastaDados, item.Notificacao.Chave);
        Notificacao.Sucesso("Lançamento desfeito: a movimentação voltou para conferir.");
        await CarregarAsync();
    }

    /// <summary>Só no Android existe a leitura de notificações.</summary>
    public bool Disponivel => App.AcessoNotificacoes is not null;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PedirAcesso))]
    private bool _acessoLiberado;

    [ObservableProperty] private bool _vazia = true;

    public bool PedirAcesso => Disponivel && !AcessoLiberado;

    public override Task CarregarAsync()
    {
        AcessoLiberado = App.AcessoNotificacoes?.Invoke() == true;
        Itens.Clear();
        foreach (var item in CaixaNotificacoes.Pendentes(App.PastaDados)) Itens.Add(new ItemNotificacao(item));
        Vazia = Itens.Count == 0;

        Automaticas.Clear();
        foreach (var item in CaixaNotificacoes.LancadasAutomaticamente(App.PastaDados)) Automaticas.Add(new ItemNotificacao(item));
        TemAutomaticas = Automaticas.Count > 0;

        Apps.Clear();
        foreach (var app in CaixaNotificacoes.Apps(App.PastaDados)) Apps.Add(app);
        TemApps = Apps.Count > 0;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void LiberarAcesso() => App.AbrirAcessoNotificacoes?.Invoke();

    [RelayCommand]
    private Task Lancar(ItemNotificacao? item) => item is null ? Task.CompletedTask : shell.LancarNotificacaoAsync(item.Notificacao);

    [RelayCommand]
    private Task Ignorar(ItemNotificacao? item)
    {
        if (item is not null) CaixaNotificacoes.Marcar(App.PastaDados, item.Notificacao.Chave, SituacaoNotificacao.Ignorada);
        return CarregarAsync();
    }

    [RelayCommand]
    private async Task IgnorarTodas()
    {
        if (Itens.Count == 0 || !await dialogos.ConfirmarAsync("Ignorar todas",
                $"As {Itens.Count} movimentações da lista saem sem ser lançadas.", "Ignorar todas"))
            return;

        foreach (var item in Itens.ToList()) CaixaNotificacoes.Marcar(App.PastaDados, item.Notificacao.Chave, SituacaoNotificacao.Ignorada);
        await CarregarAsync();
    }
}
