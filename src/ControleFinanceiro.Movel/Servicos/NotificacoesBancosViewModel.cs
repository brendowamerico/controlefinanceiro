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
public sealed partial class NotificacoesBancosViewModel(INotificacao notificacao, IDialogos dialogos, ShellViewModel shell)
    : PaginaViewModel(notificacao)
{
    public ObservableCollection<ItemNotificacao> Itens { get; } = [];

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
