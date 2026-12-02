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
    [
        typeof(OrcamentosViewModel), typeof(GraficosViewModel), typeof(RecorrenciasViewModel), typeof(MetasViewModel),
        typeof(EmprestimosViewModel), typeof(CategoriasViewModel),
        typeof(RelatorioMesViewModel), typeof(ImportacoesViewModel),
        typeof(NotificacoesBancosViewModel), typeof(SincronizacaoMovelViewModel), typeof(BloqueioConfigViewModel), typeof(LembretesConfigViewModel), typeof(AparenciaViewModel),
    ];

    public IReadOnlyList<ItemMais> Itens { get; } = new List<ItemMais?>
    {
        new("Orçamentos", "Quanto já foi gasto do limite de cada categoria no mês", "IconeOrcamento", typeof(OrcamentosViewModel)),
        new("Gráficos", "Receitas e despesas por mês e gastos por categoria", "IconeGrafico", typeof(GraficosViewModel)),
        new("Relatório do mês", "Resumo do mês comparado com o anterior, com PDF para guardar ou mandar", "IconeRelatorio", typeof(RelatorioMesViewModel)),
        new("Importar extrato", "Extrato OFX ou PDF e fatura do cartão baixados do app do banco", "IconeImportar", typeof(ImportacoesViewModel)),
        new("Recorrentes", "Contas fixas e assinaturas, lançadas sozinhas todo mês", "IconeRecorrente", typeof(RecorrenciasViewModel)),
        new("Metas", "Quanto já foi guardado e quanto falta para cada meta", "IconeMeta", typeof(MetasViewModel)),
        new("Empréstimos e dívidas", "O que você deve e o que te devem, parcela por parcela", "IconeEmprestimo", typeof(EmprestimosViewModel)),
        new("Categorias", "Categorias, subcategorias e palavras-chave", "IconeCategoria", typeof(CategoriasViewModel)),
        new("Lembretes", "Aviso das contas e faturas a vencer, mesmo com o app fechado", "IconeAlarme", typeof(LembretesConfigViewModel)),
        App.AcessoNotificacoes is null
            ? null
            : new("Notificações dos bancos", "Movimentações avisadas pelos apps dos bancos, para lançar", "IconeSino", typeof(NotificacoesBancosViewModel)),
        new("Sincronizar", "Os mesmos dados no celular e no computador, pela conta do Google", "IconeSincronizar", typeof(SincronizacaoMovelViewModel)),
        new("Bloqueio do app", "Pedir digital ou PIN ao abrir o aplicativo", "IconeCadeado", typeof(BloqueioConfigViewModel)),
        new("Aparência", "Tema claro, escuro ou o mesmo do celular", "IconeTema", typeof(AparenciaViewModel)),
    }.OfType<ItemMais>().ToList();

    public override Task CarregarAsync() => Task.CompletedTask;

    [RelayCommand]
    private void Abrir(ItemMais? item)
    {
        if (item is not null) shell.AbrirPagina(item.TipoPagina);
    }
}
