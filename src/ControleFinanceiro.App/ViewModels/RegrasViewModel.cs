using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Opção de categoria no editor de regra (receitas e despesas juntas, com o tipo no nome).</summary>
public sealed record OpcaoCategoriaRegra(Categoria? Categoria, string Nome)
{
    public override string ToString() => Nome;
}

/// <summary>Regras automáticas de categoria e descrição.</summary>
public partial class RegrasViewModel(INotificacao notificacao, IDialogos dialogos, IRegraService regras, ICategoriaService categorias)
    : PaginaViewModel(notificacao)
{
    private static readonly OpcaoCategoriaRegra NaoAlterar = new(null, "Não alterar a categoria");
    private static readonly Subcategoria TodaACategoria = new() { Id = 0, Nome = "Nenhuma" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemRegras))]
    private IReadOnlyList<Regra> _lista = [];

    [ObservableProperty] private IReadOnlyList<OpcaoCategoriaRegra> _opcoesCategoria = [NaoAlterar];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(EditandoExistente))]
    private Regra? _emEdicao;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias), nameof(EscolheTipo))]
    private OpcaoCategoriaRegra? _categoriaEdicao;

    [ObservableProperty] private Subcategoria? _subcategoriaEdicao;

    /// <summary>"Ambos", "Receitas" ou "Despesas": só vale quando a regra não define categoria.</summary>
    [ObservableProperty] private string _tipoEdicao = "Ambos";

    public bool TemRegras => Lista.Count > 0;
    public bool Editando => EmEdicao is not null;
    public bool EditandoExistente => EmEdicao?.Id > 0;
    public string TituloEditor => EditandoExistente ? "Editar regra" : "Nova regra";
    public bool EscolheTipo => CategoriaEdicao?.Categoria is null;
    public IReadOnlyList<string> Tipos { get; } = ["Ambos", "Receitas", "Despesas"];

    public IReadOnlyList<Subcategoria> Subcategorias => CategoriaEdicao?.Categoria is { } c
        ? new[] { TodaACategoria }.Concat(c.Subcategorias).ToList()
        : [];

    public bool TemSubcategorias => Subcategorias.Count > 1;

    partial void OnCategoriaEdicaoChanged(OpcaoCategoriaRegra? value)
    {
        if (SubcategoriaEdicao is not { Id: > 0 } sub || sub.CategoriaId != value?.Categoria?.Id)
            SubcategoriaEdicao = TodaACategoria;
    }

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        var lista = await regras.ListarAsync();
        var todas = await categorias.ListarAsync();
        ct.ThrowIfCancellationRequested();
        Lista = lista;
        OpcoesCategoria = new[] { NaoAlterar }
            .Concat(todas.Where(c => !c.Sistema)
                .OrderBy(c => c.Tipo).ThenBy(c => c.Nome)
                .Select(c => new OpcaoCategoriaRegra(c, $"{c.Nome} ({(c.Tipo == TipoTransacao.Receita ? "receita" : "despesa")})")))
            .ToList();
    });

    [RelayCommand]
    private void Nova() => Editar(new Regra());

    [RelayCommand]
    private void EditarRegra(Regra? r)
    {
        if (r is null) return;
        Editar(new Regra
        {
            Id = r.Id, CriadoEm = r.CriadoEm, Texto = r.Texto, Tipo = r.Tipo, CategoriaId = r.CategoriaId,
            SubcategoriaId = r.SubcategoriaId, NovaDescricao = r.NovaDescricao, Ativa = r.Ativa,
        });
    }

    private void Editar(Regra regra)
    {
        EmEdicao = regra;
        CategoriaEdicao = OpcoesCategoria.FirstOrDefault(o => o.Categoria?.Id == regra.CategoriaId) ?? NaoAlterar;
        SubcategoriaEdicao = Subcategorias.FirstOrDefault(s => s.Id == (regra.SubcategoriaId ?? 0)) ?? TodaACategoria;
        TipoEdicao = regra.Tipo switch { TipoTransacao.Receita => "Receitas", TipoTransacao.Despesa => "Despesas", _ => "Ambos" };
    }

    [RelayCommand]
    private void Cancelar() => EmEdicao = null;

    [RelayCommand]
    private async Task Salvar()
    {
        if (EmEdicao is null) return;
        EmEdicao.CategoriaId = CategoriaEdicao?.Categoria?.Id;
        EmEdicao.SubcategoriaId = SubcategoriaEdicao is { Id: > 0 } s ? s.Id : null;
        EmEdicao.Tipo = TipoEdicao switch { "Receitas" => TipoTransacao.Receita, "Despesas" => TipoTransacao.Despesa, _ => null };

        var regra = EmEdicao;
        if (await ExecutarAsync(() => regras.SalvarAsync(regra)))
        {
            EmEdicao = null;
            await CarregarAsync();
            Notificacao.Sucesso("Regra salva. Ela vale para as próximas importações; use \"Aplicar\" para as transações já lançadas.");
        }
    }

    [RelayCommand]
    private async Task Aplicar(Regra? regra)
    {
        if (regra is null) return;

        var quantidade = 0;
        if (!await ExecutarAsync(async () => quantidade = await regras.ContarCorrespondentesAsync(regra.Id))) return;
        if (quantidade == 0)
        {
            Notificacao.Aviso($"Nenhuma transação já lançada precisa mudar com a regra \"{regra.Texto}\".");
            return;
        }

        if (!await dialogos.ConfirmarAsync("Aplicar regra",
                $"{quantidade} transação(ões) com \"{regra.Texto}\" na descrição serão alteradas " +
                $"({Descrever(regra)}). Deseja continuar?", "Aplicar"))
            return;

        var alteradas = 0;
        if (await ExecutarAsync(async () => alteradas = await regras.AplicarAsync(regra.Id)))
            Notificacao.Sucesso($"{alteradas} transação(ões) atualizada(s).");
    }

    private static string Descrever(Regra r)
    {
        var partes = new List<string>();
        if (r.Categoria is { } c) partes.Add($"categoria {c.Nome}{(r.Subcategoria is { } s ? $" › {s.Nome}" : "")}");
        if (r.NovaDescricao is { } d) partes.Add($"descrição \"{d}\"");
        return string.Join(" e ", partes);
    }

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(r => r.Id == EmEdicao?.Id));

    [RelayCommand]
    private async Task Excluir(Regra? regra)
    {
        if (regra is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir regra",
                $"Deseja excluir a regra \"{regra.Texto}\"? As transações já alteradas por ela continuam como estão.", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => regras.ExcluirAsync(regra.Id)))
        {
            Notificacao.Sucesso("Regra excluída.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }
}
