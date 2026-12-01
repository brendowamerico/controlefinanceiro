using CommunityToolkit.Mvvm.Input;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Um atalho da aba "Mais": abre uma tela que não cabe na barra inferior.</summary>
public sealed record ItemMais(string Titulo, string Descricao, string Icone, Type TipoPagina)
{
    public Avalonia.Media.Geometry? Desenho =>
        Avalonia.Application.Current?.Resources.TryGetResource(Icone, null, out var recurso) == true ? recurso as Avalonia.Media.Geometry : null;
}

/// <summary>Aba "Mais" (celular): as telas além das que ficam na barra inferior.</summary>
public sealed partial class MaisViewModel(INotificacao notificacao, ShellViewModel shell) : PaginaViewModel(notificacao)
{
    /// <summary>Telas abertas a partir desta aba (com ela marcada na barra inferior).</summary>
    public static IReadOnlyList<Type> Telas { get; } =
        [typeof(OrcamentosViewModel), typeof(GraficosViewModel), typeof(NotificacoesBancosViewModel), typeof(SincronizacaoMovelViewModel)];

    public IReadOnlyList<ItemMais> Itens { get; } = new List<ItemMais?>
    {
        new("Orçamentos", "Quanto já foi gasto do limite de cada categoria no mês", "IconeOrcamento", typeof(OrcamentosViewModel)),
        new("Gráficos", "Receitas e despesas por mês e gastos por categoria", "IconeGrafico", typeof(GraficosViewModel)),
        App.AcessoNotificacoes is null
            ? null
            : new("Notificações dos bancos", "Movimentações avisadas pelos apps dos bancos, para lançar", "IconeSino", typeof(NotificacoesBancosViewModel)),
        new("Sincronizar", "Pasta do Google Drive compartilhada com o computador", "IconeSincronizar", typeof(SincronizacaoMovelViewModel)),
    }.OfType<ItemMais>().ToList();

    public override Task CarregarAsync() => Task.CompletedTask;

    [RelayCommand]
    private void Abrir(ItemMais? item)
    {
        if (item is not null) shell.AbrirPagina(item.TipoPagina);
    }
}
