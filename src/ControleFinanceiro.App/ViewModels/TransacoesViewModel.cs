using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Origem do lançamento no filtro/editor: conta bancária ou cartão.</summary>
public sealed record OrigemLancamento(string Nome, int? ContaId, int? CartaoId, bool EhCartao)
{
    public override string ToString() => Nome;
}

public partial class TransacoesViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    ITransacaoService transacoes,
    IContaService contas,
    ICartaoService cartoes,
    ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    private static readonly OrigemLancamento TodasOrigens = new("Todas as contas e cartões", null, null, false);
    private static readonly Categoria TodasCategorias = new() { Id = 0, Nome = "Todas as categorias" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MesDescricao))]
    private DateOnly _mes = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty] private IReadOnlyList<Transacao> _lista = [];
    [ObservableProperty] private IReadOnlyList<OrigemLancamento> _origens = [TodasOrigens];
    [ObservableProperty] private OrigemLancamento _origemFiltro = TodasOrigens;
    [ObservableProperty] private IReadOnlyList<Categoria> _categoriasFiltro = [TodasCategorias];
    [ObservableProperty] private Categoria _categoriaFiltro = TodasCategorias;
    [ObservableProperty] private string _tipoFiltro = "Todos";
    [ObservableProperty] private string _textoFiltro = string.Empty;

    [ObservableProperty] private decimal _totalReceitas;
    [ObservableProperty] private decimal _totalDespesas;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private TransacaoEditorViewModel? _editor;

    public bool Editando => Editor is not null;
    public string MesDescricao => Mes.ToString("MMMM 'de' yyyy");
    public decimal Saldo => TotalReceitas - TotalDespesas;

    private IReadOnlyList<Categoria> _todasCategorias = [];

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        _todasCategorias = await categorias.ListarAsync();
        var listaContas = await contas.ListarAsync();
        var listaCartoes = await cartoes.ListarAsync();

        var origemAtual = OrigemFiltro;
        Origens = new[] { TodasOrigens }
            .Concat(listaContas.Select(c => new OrigemLancamento(c.Nome, c.Id, null, false)))
            .Concat(listaCartoes.Select(c => new OrigemLancamento($"💳 {c.Nome}", null, c.Id, true)))
            .ToList();
        OrigemFiltro = Origens.FirstOrDefault(o => o == origemAtual) ?? TodasOrigens;

        var categoriaAtual = CategoriaFiltro.Id;
        CategoriasFiltro = new[] { TodasCategorias }.Concat(_todasCategorias).ToList();
        CategoriaFiltro = CategoriasFiltro.FirstOrDefault(c => c.Id == categoriaAtual) ?? TodasCategorias;

        await FiltrarInternoAsync();
    });

    private async Task FiltrarInternoAsync()
    {
        var filtro = new FiltroTransacoes(
            Mes,
            Mes.AddMonths(1).AddDays(-1),
            OrigemFiltro.ContaId,
            OrigemFiltro.CartaoId,
            CategoriaFiltro.Id == 0 ? null : CategoriaFiltro.Id,
            TipoFiltro switch { "Receitas" => TipoTransacao.Receita, "Despesas" => TipoTransacao.Despesa, _ => null },
            TipoFiltro == "Pendentes" ? SituacaoTransacao.Pendente : null,
            TextoFiltro);

        Lista = await transacoes.ListarAsync(filtro);
        TotalReceitas = Lista.Where(t => t.Tipo == TipoTransacao.Receita && t.ContaComoReceitaOuDespesa).Sum(t => t.Valor);
        TotalDespesas = Lista.Where(t => t.Tipo == TipoTransacao.Despesa && t.ContaComoReceitaOuDespesa).Sum(t => t.Valor);
        OnPropertyChanged(nameof(Saldo));
    }

    [RelayCommand]
    private Task Filtrar() => ExecutarAsync(FiltrarInternoAsync);

    partial void OnOrigemFiltroChanged(OrigemLancamento value) => _ = ExecutarAsync(FiltrarInternoAsync);
    partial void OnCategoriaFiltroChanged(Categoria value) => _ = ExecutarAsync(FiltrarInternoAsync);
    partial void OnTipoFiltroChanged(string value) => _ = ExecutarAsync(FiltrarInternoAsync);

    [RelayCommand]
    private Task MesAnterior()
    {
        Mes = Mes.AddMonths(-1);
        return ExecutarAsync(FiltrarInternoAsync);
    }

    [RelayCommand]
    private Task ProximoMes()
    {
        Mes = Mes.AddMonths(1);
        return ExecutarAsync(FiltrarInternoAsync);
    }

    [RelayCommand]
    private void Nova(string? tipo)
    {
        var data = Mes.Year == DateTime.Today.Year && Mes.Month == DateTime.Today.Month
            ? DateOnly.FromDateTime(DateTime.Today)
            : Mes;

        var transacao = new Transacao
        {
            Data = data,
            Tipo = tipo == "Receita" ? TipoTransacao.Receita : TipoTransacao.Despesa,
            ContaId = OrigemFiltro.ContaId,
            CartaoCreditoId = OrigemFiltro.CartaoId,
        };
        Editor = new TransacaoEditorViewModel(transacao, Origens.Skip(1).ToList(), _todasCategorias);
    }

    [RelayCommand]
    private void Editar(Transacao? t)
    {
        if (t is null) return;
        if (t.EhPagamentoFatura)
        {
            Notificacao.Aviso("Pagamentos de fatura são gerenciados na tela de Cartões de Crédito.");
            return;
        }

        Editor = new TransacaoEditorViewModel(t, Origens.Skip(1).ToList(), _todasCategorias);
    }

    [RelayCommand]
    private void Cancelar() => Editor = null;

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(t => t.Id == Editor?.Id));

    [RelayCommand]
    private async Task Salvar()
    {
        if (Editor is null) return;
        var (transacao, parcelas) = Editor.Montar();
        if (await ExecutarAsync(() => transacoes.SalvarAsync(transacao, parcelas)))
        {
            Notificacao.Sucesso(parcelas > 1 ? $"Compra lançada em {parcelas} parcelas." : "Transação salva.");
            Editor = null;
            await ExecutarAsync(FiltrarInternoAsync);
        }
    }

    [RelayCommand]
    private async Task AlternarSituacao(Transacao? t)
    {
        if (t is null) return;
        var nova = t.Situacao == SituacaoTransacao.Pendente ? SituacaoTransacao.Efetivada : SituacaoTransacao.Pendente;
        if (await ExecutarAsync(() => transacoes.AlterarSituacaoAsync(t.Id, nova)))
            await ExecutarAsync(FiltrarInternoAsync);
    }

    [RelayCommand]
    private async Task Excluir(Transacao? t)
    {
        if (t is null) return;
        var aviso = t.ImportacaoId is not null
            ? "\n\nEla veio de uma importação de extrato e voltará a ficar pendente na conferência."
            : string.Empty;

        if (!await dialogos.ConfirmarAsync("Excluir transação", $"Deseja excluir \"{t.Descricao}\" ({t.Valor:C})?{aviso}", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => transacoes.ExcluirAsync(t.Id)))
        {
            Notificacao.Sucesso("Transação excluída.");
            Editor = null;
            await ExecutarAsync(FiltrarInternoAsync);
        }
    }
}

/// <summary>Estado do formulário de transação (nova ou edição).</summary>
public partial class TransacaoEditorViewModel : ObservableObject
{
    private readonly Transacao _original;
    private readonly IReadOnlyList<Categoria> _todasCategorias;

    public TransacaoEditorViewModel(Transacao original, IReadOnlyList<OrigemLancamento> origens, IReadOnlyList<Categoria> categorias)
    {
        _original = original;
        _todasCategorias = categorias;
        Origens = origens;

        Descricao = original.Descricao;
        Valor = original.Valor;
        Data = original.Data.ToDateTime(TimeOnly.MinValue);
        Tipo = original.Tipo;
        Pendente = original.Situacao == SituacaoTransacao.Pendente;
        Observacao = original.Observacao;
        Origem = origens.FirstOrDefault(o => (o.ContaId != null && o.ContaId == original.ContaId) || (o.CartaoId != null && o.CartaoId == original.CartaoCreditoId))
                  ?? origens.FirstOrDefault();
        AtualizarCategorias();
        Categoria = Categorias.FirstOrDefault(c => c.Id == original.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == original.SubcategoriaId);
    }

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;
    public string Titulo => Novo ? (Tipo == TipoTransacao.Receita ? "Nova receita" : "Nova despesa") : "Editar transação";
    public IReadOnlyList<OrigemLancamento> Origens { get; }

    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty] private decimal _valor;
    [ObservableProperty] private DateTime? _data;
    [ObservableProperty] private string? _observacao;
    [ObservableProperty] private bool _pendente;
    [ObservableProperty] private int _parcelas = 1;
    [ObservableProperty] private IReadOnlyList<Categoria> _categorias = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias))]
    private Categoria? _categoria;

    [ObservableProperty] private Subcategoria? _subcategoria;

    public IReadOnlyList<Subcategoria> Subcategorias => Categoria?.Subcategorias.ToList() ?? [];
    public bool TemSubcategorias => Subcategorias.Count > 0;

    partial void OnCategoriaChanged(Categoria? value)
    {
        if (Subcategoria is not null && Subcategoria.CategoriaId != value?.Id)
            Subcategoria = null;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Titulo), nameof(EhReceita))]
    private TipoTransacao _tipo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermiteParcelar), nameof(PermitePendente))]
    private OrigemLancamento? _origem;

    public bool EhReceita
    {
        get => Tipo == TipoTransacao.Receita;
        set => Tipo = value ? TipoTransacao.Receita : TipoTransacao.Despesa;
    }

    public bool PermiteParcelar => Novo && Origem?.EhCartao == true && Tipo == TipoTransacao.Despesa;
    public bool PermitePendente => Origem?.EhCartao != true;

    partial void OnTipoChanged(TipoTransacao value)
    {
        AtualizarCategorias();
        OnPropertyChanged(nameof(PermiteParcelar));
    }

    private void AtualizarCategorias()
    {
        var atual = Categoria?.Id;
        Categorias = _todasCategorias.Where(c => c.Tipo == Tipo && !c.Sistema).ToList();
        Categoria = Categorias.FirstOrDefault(c => c.Id == atual);
    }

    public (Transacao Transacao, int Parcelas) Montar()
    {
        var transacao = new Transacao
        {
            Id = _original.Id,
            CriadoEm = _original.CriadoEm,
            Descricao = Descricao ?? string.Empty,
            Valor = Valor,
            Data = DateOnly.FromDateTime(Data ?? DateTime.Today),
            Tipo = Tipo,
            Situacao = Origem?.EhCartao == true
                ? SituacaoTransacao.Efetivada
                : Pendente ? SituacaoTransacao.Pendente
                : _original.Situacao == SituacaoTransacao.Conciliada ? SituacaoTransacao.Conciliada : SituacaoTransacao.Efetivada,
            CategoriaId = Categoria?.Id,
            SubcategoriaId = Subcategoria?.Id,
            ContaId = Origem?.ContaId,
            CartaoCreditoId = Origem?.CartaoId,
            Parcela = _original.Parcela,
            TotalParcelas = _original.TotalParcelas,
            Documento = _original.Documento,
            Observacao = Observacao,
            ChaveImportacao = _original.ChaveImportacao,
            ImportacaoId = _original.ImportacaoId,
            RecorrenciaId = _original.RecorrenciaId,
            RecorrenciaNumero = _original.RecorrenciaNumero,
        };

        return (transacao, PermiteParcelar ? Math.Max(1, Parcelas) : 1);
    }
}
