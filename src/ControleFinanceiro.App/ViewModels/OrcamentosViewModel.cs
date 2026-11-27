using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Linha da tela: a situação do orçamento com os textos já prontos para exibição.</summary>
public sealed record LinhaOrcamento(SituacaoOrcamento Situacao)
{
    public NivelOrcamento Nivel => Situacao.Nivel;
    public double Barra => Math.Min(1, Situacao.Percentual);
    public string Percentual => $"{Situacao.Percentual:P0}";
    public bool EhSubcategoria => Situacao.Orcamento.SubcategoriaId is not null;
    public Thickness Recuo => EhSubcategoria ? new Thickness(22, 0, 0, 0) : new Thickness(0);

    public string Andamento => Situacao.Gasto > Situacao.Limite
        ? $"Passou {Situacao.Excedente:C} do limite"
        : $"Restam {Situacao.Restante:C}";

    public string? PrevistoTexto => Situacao.Previsto > 0 ? $"+ {Situacao.Previsto:C} pendentes no mês" : null;
}

/// <summary>Orçamentos mensais por categoria: acompanhamento do mês e cadastro dos limites.</summary>
public partial class OrcamentosViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    IOrcamentoService orcamentos,
    ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MesDescricao))]
    private DateOnly _mes = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemOrcamentos))]
    private IReadOnlyList<LinhaOrcamento> _lista = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Disponivel))]
    private decimal _totalLimite;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Disponivel))]
    private decimal _totalGasto;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private OrcamentoEditorViewModel? _editor;

    public string MesDescricao => Mes.ToString("MMMM 'de' yyyy");
    public bool TemOrcamentos => Lista.Count > 0;
    public bool Editando => Editor is not null;
    public decimal Disponivel => TotalLimite - TotalGasto;

    private IReadOnlyList<Categoria> _categorias = [];

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        _categorias = (await categorias.ListarAsync(TipoTransacao.Despesa))
            .Where(c => !c.Sistema && !c.MovimentacaoInterna)
            .ToList();
        await AtualizarAsync(ct);
    });

    private async Task AtualizarAsync(CancellationToken ct)
    {
        var situacoes = await orcamentos.AcompanharAsync(Mes);
        ct.ThrowIfCancellationRequested();
        Lista = situacoes.Select(s => new LinhaOrcamento(s)).ToList();

        // Totais sem contar duas vezes: a subcategoria só entra se a categoria dela não tiver orçamento próprio.
        var categoriasComOrcamento = situacoes.Where(s => s.Orcamento.SubcategoriaId is null).Select(s => s.Orcamento.CategoriaId).ToHashSet();
        var semDuplicar = situacoes.Where(s => s.Orcamento.SubcategoriaId is null || !categoriasComOrcamento.Contains(s.Orcamento.CategoriaId)).ToList();
        TotalLimite = semDuplicar.Sum(s => s.Limite);
        TotalGasto = semDuplicar.Sum(s => s.Gasto);
    }

    [RelayCommand]
    private Task MesAnterior()
    {
        Mes = Mes.AddMonths(-1);
        return CarregarUltimoAsync(AtualizarAsync);
    }

    [RelayCommand]
    private Task ProximoMes()
    {
        Mes = Mes.AddMonths(1);
        return CarregarUltimoAsync(AtualizarAsync);
    }

    [RelayCommand]
    private void Novo()
    {
        if (_categorias.Count == 0)
        {
            Notificacao.Aviso("Cadastre uma categoria de despesa antes de criar um orçamento.");
            return;
        }

        Editor = new OrcamentoEditorViewModel(new Orcamento(), _categorias, Mes, orcamentos);
    }

    [RelayCommand]
    private void Editar(LinhaOrcamento? linha)
    {
        if (linha is null) return;
        Editor = new OrcamentoEditorViewModel(linha.Situacao.Orcamento, _categorias, Mes, orcamentos);
    }

    [RelayCommand]
    private void Cancelar() => Editor = null;

    [RelayCommand]
    private async Task Salvar()
    {
        if (Editor is null) return;
        if (await ExecutarAsync(() => orcamentos.SalvarAsync(Editor.Montar())))
        {
            Notificacao.Sucesso("Orçamento salvo.");
            Editor = null;
            await CarregarUltimoAsync(AtualizarAsync);
        }
    }

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(l => l.Situacao.Orcamento.Id == Editor?.Id));

    [RelayCommand]
    private async Task Excluir(LinhaOrcamento? linha)
    {
        if (linha is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir orçamento",
                $"Deseja excluir o orçamento de \"{linha.Situacao.Nome}\" ({linha.Situacao.Limite:C} por mês)? As transações não são alteradas.",
                "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => orcamentos.ExcluirAsync(linha.Situacao.Orcamento.Id)))
        {
            Notificacao.Sucesso("Orçamento excluído.");
            Editor = null;
            await CarregarUltimoAsync(AtualizarAsync);
        }
    }
}

/// <summary>Formulário de orçamento, com a média de gastos recente como referência para o limite.</summary>
public partial class OrcamentoEditorViewModel : ObservableObject
{
    private static readonly Subcategoria TodaACategoria = new() { Id = 0, Nome = "Toda a categoria" };

    private readonly Orcamento _original;
    private readonly DateOnly _mes;
    private readonly IOrcamentoService _orcamentos;

    public OrcamentoEditorViewModel(Orcamento original, IReadOnlyList<Categoria> categorias, DateOnly mes, IOrcamentoService orcamentos)
    {
        _original = original;
        _mes = mes;
        _orcamentos = orcamentos;
        Categorias = categorias;
        ValorMensal = original.ValorMensal;
        Categoria = categorias.FirstOrDefault(c => c.Id == original.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == (original.SubcategoriaId ?? 0)) ?? TodaACategoria;
    }

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;
    public string Titulo => Novo ? "Novo orçamento" : "Editar orçamento";
    public IReadOnlyList<Categoria> Categorias { get; }

    [ObservableProperty] private decimal _valorMensal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias))]
    private Categoria? _categoria;

    [ObservableProperty] private Subcategoria? _subcategoria;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMedia))]
    private decimal? _media;

    public bool TemMedia => Media > 0;

    public IReadOnlyList<Subcategoria> Subcategorias => Categoria is null
        ? []
        : new[] { TodaACategoria }.Concat(Categoria.Subcategorias.Where(s => !s.MovimentacaoInterna)).ToList();

    public bool TemSubcategorias => Subcategorias.Count > 1;

    partial void OnCategoriaChanged(Categoria? value)
    {
        Subcategoria = TodaACategoria;
        _ = CalcularMediaAsync();
    }

    partial void OnSubcategoriaChanged(Subcategoria? value) => _ = CalcularMediaAsync();

    private async Task CalcularMediaAsync()
    {
        if (Categoria is null)
        {
            Media = null;
            return;
        }

        var categoriaId = Categoria.Id;
        var subcategoriaId = Subcategoria is { Id: > 0 } s ? s.Id : (int?)null;
        try
        {
            var media = await _orcamentos.MediaMensalAsync(categoriaId, subcategoriaId, _mes);
            // Descarta o resultado se a seleção mudou enquanto calculava.
            if (Categoria?.Id == categoriaId && (Subcategoria is { Id: > 0 } atual ? atual.Id : (int?)null) == subcategoriaId)
                Media = media;
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex);
            Media = null;
        }
    }

    [RelayCommand]
    private void UsarMedia()
    {
        if (Media is { } media) ValorMensal = Math.Ceiling(media / 10) * 10; // arredonda para cima, em dezenas
    }

    public Orcamento Montar() => new()
    {
        Id = _original.Id,
        CriadoEm = _original.Id == 0 ? DateTime.Now : _original.CriadoEm,
        CategoriaId = Categoria?.Id ?? 0,
        SubcategoriaId = Subcategoria is { Id: > 0 } s ? s.Id : null,
        ValorMensal = ValorMensal,
    };
}
