using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

public partial class CategoriasViewModel(INotificacao notificacao, IDialogos dialogos, ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private IReadOnlyList<Categoria> _despesas = [];
    [ObservableProperty] private IReadOnlyList<Categoria> _receitas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(PodeExcluirEmEdicao), nameof(PermiteSubcategorias), nameof(AvisoSubcategorias))]
    private Categoria? _emEdicao;

    // ---------- Subcategorias da categoria em edição ----------
    [ObservableProperty] private IReadOnlyList<Subcategoria> _subcategoriasEmEdicao = [];
    [ObservableProperty] private string _nomeSubcategoria = string.Empty;
    [ObservableProperty] private string _palavrasSubcategoria = string.Empty;
    [ObservableProperty] private bool _internaSubcategoria;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoBotaoSubcategoria), nameof(EditandoSubcategoria))]
    private Subcategoria? _subcategoriaEditada;

    /// <summary>Subcategorias só podem ser adicionadas a categorias já salvas (e que não sejam do sistema).</summary>
    public bool PermiteSubcategorias => EmEdicao is { Id: > 0, Sistema: false };
    public string? AvisoSubcategorias => EmEdicao switch
    {
        { Sistema: true } => "Categorias do sistema não possuem subcategorias.",
        { Id: 0 } => "Salve a categoria para adicionar subcategorias.",
        _ => null,
    };
    public bool EditandoSubcategoria => SubcategoriaEditada is not null;
    public string TextoBotaoSubcategoria => SubcategoriaEditada is null ? "Adicionar" : "Salvar";

    public bool Editando => EmEdicao is not null;
    public bool PodeExcluirEmEdicao => EmEdicao is { Id: > 0, Sistema: false };
    public string TituloEditor => EmEdicao?.Id > 0 ? "Editar categoria" : "Nova categoria";
    public IReadOnlyList<OpcaoEnum<TipoTransacao>> Tipos => OpcaoEnum<TipoTransacao>.Todas;
    public IReadOnlyList<string> Cores => Paleta.Cores;

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var todas = await categorias.ListarAsync();
        Despesas = todas.Where(c => c.Tipo == TipoTransacao.Despesa).ToList();
        Receitas = todas.Where(c => c.Tipo == TipoTransacao.Receita).ToList();
    });

    [RelayCommand]
    private void Nova(string? tipo) => EmEdicao = new Categoria
    {
        Tipo = tipo == "Receita" ? TipoTransacao.Receita : TipoTransacao.Despesa,
        Cor = Paleta.Cores[Random.Shared.Next(Paleta.Cores.Count)],
    };

    [RelayCommand]
    private void Editar(Categoria? c)
    {
        if (c is null) return;
        EmEdicao = new Categoria
        {
            Id = c.Id, CriadoEm = c.CriadoEm, Nome = c.Nome, Tipo = c.Tipo, Cor = c.Cor,
            PalavrasChave = c.PalavrasChave, Sistema = c.Sistema, MovimentacaoInterna = c.MovimentacaoInterna,
        };
        SubcategoriasEmEdicao = c.Subcategorias.ToList();
        CancelarSubcategoria();
    }

    [RelayCommand]
    private void Cancelar()
    {
        EmEdicao = null;
        SubcategoriasEmEdicao = [];
        CancelarSubcategoria();
    }

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Despesas.Concat(Receitas).FirstOrDefault(c => c.Id == EmEdicao?.Id));

    [RelayCommand]
    private void DefinirCor(string cor)
    {
        if (EmEdicao is null) return;
        EmEdicao.Cor = cor;
        OnPropertyChanged(nameof(EmEdicao));
    }

    [RelayCommand]
    private async Task Salvar()
    {
        if (EmEdicao is null) return;
        var nova = EmEdicao.Id == 0;
        if (await ExecutarAsync(() => categorias.SalvarAsync(EmEdicao)))
        {
            await CarregarAsync();
            if (nova)
            {
                // Categoria nova continua aberta para já receber subcategorias.
                Notificacao.Sucesso("Categoria criada. Agora você pode adicionar subcategorias.");
                Editar(Despesas.Concat(Receitas).FirstOrDefault(c => c.Id == EmEdicao.Id));
            }
            else
            {
                Notificacao.Sucesso("Categoria salva.");
                Cancelar();
            }
        }
    }

    [RelayCommand]
    private async Task Excluir(Categoria? c)
    {
        if (c is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir categoria",
                $"Deseja excluir \"{c.Nome}\"? As transações desta categoria ficarão sem categoria.", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => categorias.ExcluirAsync(c.Id)))
        {
            Notificacao.Sucesso("Categoria excluída.");
            Cancelar();
            await CarregarAsync();
        }
    }

    // ===================== Subcategorias =====================

    [RelayCommand]
    private void EditarSubcategoria(Subcategoria? subcategoria)
    {
        if (subcategoria is null) return;
        SubcategoriaEditada = subcategoria;
        NomeSubcategoria = subcategoria.Nome;
        PalavrasSubcategoria = subcategoria.PalavrasChave;
        InternaSubcategoria = subcategoria.MovimentacaoInterna;
    }

    [RelayCommand]
    private void CancelarSubcategoria()
    {
        SubcategoriaEditada = null;
        NomeSubcategoria = string.Empty;
        PalavrasSubcategoria = string.Empty;
        InternaSubcategoria = false;
    }

    [RelayCommand]
    private async Task SalvarSubcategoria()
    {
        if (EmEdicao is not { Id: > 0 } categoria) return;

        var subcategoria = new Subcategoria
        {
            Id = SubcategoriaEditada?.Id ?? 0,
            CriadoEm = SubcategoriaEditada?.CriadoEm ?? DateTime.Now,
            CategoriaId = categoria.Id,
            Nome = NomeSubcategoria,
            PalavrasChave = PalavrasSubcategoria,
            MovimentacaoInterna = InternaSubcategoria,
        };

        var editando = SubcategoriaEditada is not null;
        if (await ExecutarAsync(() => categorias.SalvarSubcategoriaAsync(subcategoria)))
        {
            Notificacao.Sucesso(editando ? "Subcategoria salva." : $"Subcategoria \"{subcategoria.Nome}\" adicionada.");
            CancelarSubcategoria();
            await RecarregarSubcategoriasAsync();
        }
    }

    [RelayCommand]
    private async Task ExcluirSubcategoria(Subcategoria? subcategoria)
    {
        if (subcategoria is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir subcategoria",
                $"Deseja excluir \"{subcategoria.Nome}\"? As transações continuam na categoria, sem subcategoria.", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => categorias.ExcluirSubcategoriaAsync(subcategoria.Id)))
        {
            Notificacao.Sucesso("Subcategoria excluída.");
            if (SubcategoriaEditada?.Id == subcategoria.Id) CancelarSubcategoria();
            await RecarregarSubcategoriasAsync();
        }
    }

    /// <summary>Atualiza as listas sem descartar o que o usuário já alterou na categoria em edição.</summary>
    private async Task RecarregarSubcategoriasAsync()
    {
        await CarregarAsync();
        SubcategoriasEmEdicao = Despesas.Concat(Receitas).FirstOrDefault(c => c.Id == EmEdicao?.Id)?.Subcategorias.ToList() ?? [];
    }
}
