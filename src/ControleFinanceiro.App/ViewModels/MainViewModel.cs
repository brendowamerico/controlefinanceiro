using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App.ViewModels;

public sealed record ItemMenu(string Titulo, SymbolRegular Icone, Type TipoPagina);

public partial class MainViewModel : ObservableObject
{
    private readonly IServiceProvider _servicos;

    public IReadOnlyList<ItemMenu> Menu { get; } =
    [
        new("Dashboard", SymbolRegular.Home24, typeof(DashboardViewModel)),
        new("Contas", SymbolRegular.BuildingBank24, typeof(ContasViewModel)),
        new("Transações", SymbolRegular.ArrowSwap24, typeof(TransacoesViewModel)),
        new("Recorrentes", SymbolRegular.ArrowRepeatAll24, typeof(RecorrenciasViewModel)),
        new("Orçamentos", SymbolRegular.TargetArrow24, typeof(OrcamentosViewModel)),
        new("Metas", SymbolRegular.Savings24, typeof(MetasViewModel)),
        new("Cartões de Crédito", SymbolRegular.Payment24, typeof(CartoesViewModel)),
        new("Gráficos", SymbolRegular.DataPie24, typeof(GraficosViewModel)),
        new("Categorias", SymbolRegular.Tag24, typeof(CategoriasViewModel)),
        new("Regras", SymbolRegular.Flash24, typeof(RegrasViewModel)),
        new("Importações", SymbolRegular.ArrowImport24, typeof(ImportacoesViewModel)),
        new("Backup", SymbolRegular.ShieldCheckmark24, typeof(BackupViewModel)),
    ];

    [ObservableProperty]
    private ItemMenu? _itemSelecionado;

    [ObservableProperty]
    private PaginaViewModel? _paginaAtual;

    [ObservableProperty]
    private bool _temaEscuro;

    public MainViewModel(IServiceProvider servicos)
    {
        _servicos = servicos;
        ItemSelecionado = Menu[0];
    }

    partial void OnItemSelecionadoChanged(ItemMenu? value)
    {
        if (value is null) return;
        var pagina = (PaginaViewModel)_servicos.GetRequiredService(value.TipoPagina);
        PaginaAtual = pagina;
        _ = pagina.CarregarAsync();
    }

    /// <summary>Permite que uma página leve o usuário a outra (ex.: dashboard → importações).</summary>
    public void NavegarPara<T>() where T : PaginaViewModel =>
        ItemSelecionado = Menu.First(m => m.TipoPagina == typeof(T));

    [RelayCommand]
    private void AlternarTema()
    {
        TemaEscuro = !TemaEscuro;
        var tema = TemaEscuro ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(tema, WindowBackdropType.Mica, false);
        ApplicationAccentColorManager.Apply(App.CorDestaque, tema, false, false);
    }
}
