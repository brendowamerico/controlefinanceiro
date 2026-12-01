using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Apresentacao.ViewModels;

/// <summary>Origem do lançamento no filtro/editor: conta bancária ou cartão.</summary>
public sealed record OrigemLancamento(string Nome, int? ContaId, int? CartaoId, bool EhCartao)
{
    public override string ToString() => Nome;
}

public partial class TransacoesViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    ITransacaoService transacoes,
    ITransferenciaService transferencias,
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

    /// <summary>Painel de divisão da transação em várias categorias (aberto a partir do editor).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private DivisaoViewModel? _divisao;

    /// <summary>Painel da transferência (entre contas ou com o cartão).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private TransferenciaEditorViewModel? _editorTransferencia;

    public bool Editando => Editor is not null || Divisao is not null || EditorTransferencia is not null;
    public string MesDescricao => Mes.ToString("MMMM 'de' yyyy");
    public decimal Saldo => TotalReceitas - TotalDespesas;

    private IReadOnlyList<Categoria> _todasCategorias = [];
    private IReadOnlyList<Conta> _contas = [];
    private IReadOnlyList<CartaoCredito> _cartoes = [];
    private int? _transferirParaCartaoAoCarregar;

    /// <summary>Usado pela tela de Cartões: ao abrir, Transações já mostra a transferência para este cartão.</summary>
    public void TransferirParaCartaoAoCarregar(int cartaoId) => _transferirParaCartaoAoCarregar = cartaoId;

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        _todasCategorias = await categorias.ListarAsync();
        var listaContas = await contas.ListarAsync();
        var listaCartoes = await cartoes.ListarAsync();
        ct.ThrowIfCancellationRequested();
        _contas = listaContas;
        _cartoes = listaCartoes;

        if (_transferirParaCartaoAoCarregar is { } cartaoId)
        {
            _transferirParaCartaoAoCarregar = null;
            AbrirTransferencia(new Transferencia
            {
                Tipo = TipoTransferencia.PagamentoAntecipado,
                Data = DataPadrao(),
                CartaoCreditoId = cartaoId,
                ContaOrigemId = listaCartoes.FirstOrDefault(c => c.Id == cartaoId)?.ContaPagamentoId,
            });
        }

        var origemAtual = OrigemFiltro;
        Origens = new[] { TodasOrigens }
            .Concat(listaContas.Select(c => new OrigemLancamento(c.Nome, c.Id, null, false)))
            .Concat(listaCartoes.Select(c => new OrigemLancamento($"💳 {c.Nome}", null, c.Id, true)))
            .ToList();
        OrigemFiltro = Origens.FirstOrDefault(o => o == origemAtual) ?? TodasOrigens;

        var categoriaAtual = CategoriaFiltro.Id;
        CategoriasFiltro = new[] { TodasCategorias }.Concat(_todasCategorias).ToList();
        CategoriaFiltro = CategoriasFiltro.FirstOrDefault(c => c.Id == categoriaAtual) ?? TodasCategorias;

        await FiltrarInternoAsync(ct);
    });

    private async Task FiltrarInternoAsync(CancellationToken ct)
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

        var lista = await transacoes.ListarAsync(filtro);
        ct.ThrowIfCancellationRequested();
        Lista = lista;
        TotalReceitas = Lista.Where(t => t.Tipo == TipoTransacao.Receita && t.ContaComoReceitaOuDespesa).Sum(t => t.Valor);
        TotalDespesas = Lista.Where(t => t.Tipo == TipoTransacao.Despesa && t.ContaComoReceitaOuDespesa).Sum(t => t.Valor);
        OnPropertyChanged(nameof(Saldo));
    }

    [RelayCommand]
    private Task Filtrar() => CarregarUltimoAsync(FiltrarInternoAsync);

    partial void OnOrigemFiltroChanged(OrigemLancamento value) => _ = CarregarUltimoAsync(FiltrarInternoAsync);
    partial void OnCategoriaFiltroChanged(Categoria value) => _ = CarregarUltimoAsync(FiltrarInternoAsync);
    partial void OnTipoFiltroChanged(string value) => _ = CarregarUltimoAsync(FiltrarInternoAsync);

    [RelayCommand]
    private Task MesAnterior()
    {
        Mes = Mes.AddMonths(-1);
        return CarregarUltimoAsync(FiltrarInternoAsync);
    }

    [RelayCommand]
    private Task ProximoMes()
    {
        Mes = Mes.AddMonths(1);
        return CarregarUltimoAsync(FiltrarInternoAsync);
    }

    /// <summary>Hoje, quando o mês exibido é o atual; senão, o primeiro dia do mês exibido.</summary>
    private DateOnly DataPadrao() => Mes.Year == DateTime.Today.Year && Mes.Month == DateTime.Today.Month
        ? DateOnly.FromDateTime(DateTime.Today)
        : Mes;

    [RelayCommand]
    private void Nova(string? tipo)
    {
        EditorTransferencia = null;
        var transacao = new Transacao
        {
            Data = DataPadrao(),
            Tipo = tipo == "Receita" ? TipoTransacao.Receita : TipoTransacao.Despesa,
            ContaId = OrigemFiltro.ContaId,
            CartaoCreditoId = OrigemFiltro.CartaoId,
        };
        Editor = new TransacaoEditorViewModel(transacao, Origens.Skip(1).ToList(), _todasCategorias);
    }

    [RelayCommand]
    private async Task Editar(Transacao? t)
    {
        if (t is null) return;
        if (t.EhPagamentoFatura)
        {
            Notificacao.Aviso("Pagamentos de fatura são gerenciados na tela de Cartões de Crédito.");
            return;
        }

        // Saída ou entrada de uma transferência: abre a transferência inteira.
        if (t.EhTransferencia)
        {
            Transferencia? transferencia = null;
            if (await ExecutarAsync(async () => transferencia = await transferencias.ObterPorTransacaoAsync(t.Id)) && transferencia is not null)
                AbrirTransferencia(transferencia);
            return;
        }

        EditorTransferencia = null;
        Editor = new TransacaoEditorViewModel(t, Origens.Skip(1).ToList(), _todasCategorias);
    }

    // ---------- Transferência ----------

    private void AbrirTransferencia(Transferencia transferencia)
    {
        Editor = null;
        Divisao = null;
        EditorTransferencia = new TransferenciaEditorViewModel(transferencia, _contas, _cartoes);
    }

    [RelayCommand]
    private void NovaTransferencia()
    {
        if (_contas.Count == 0)
        {
            Notificacao.Aviso("Cadastre uma conta antes de fazer transferências.");
            return;
        }

        AbrirTransferencia(new Transferencia
        {
            Data = DataPadrao(),
            ContaOrigemId = OrigemFiltro.ContaId,
            CartaoCreditoId = OrigemFiltro.CartaoId,
            Tipo = OrigemFiltro.EhCartao ? TipoTransferencia.PagamentoAntecipado : TipoTransferencia.EntreContas,
        });
    }

    [RelayCommand]
    private void CancelarTransferencia() => EditorTransferencia = null;

    [RelayCommand]
    private async Task SalvarTransferencia()
    {
        if (EditorTransferencia is null) return;
        var transferencia = EditorTransferencia.Montar();
        if (await ExecutarAsync(() => transferencias.SalvarAsync(transferencia)))
        {
            Notificacao.Sucesso(transferencia.Tipo switch
            {
                TipoTransferencia.PagamentoAntecipado => "Pagamento antecipado lançado: a fatura do cartão foi abatida.",
                TipoTransferencia.AumentoDeLimite => "Transferência salva: o limite do cartão foi aumentado.",
                TipoTransferencia.ResgateDeLimite => "Resgate salvo: o limite do cartão foi reduzido.",
                _ => "Transferência salva.",
            });
            EditorTransferencia = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    [RelayCommand]
    private async Task ExcluirTransferencia()
    {
        if (EditorTransferencia is not { Novo: false } editor) return;
        if (!await dialogos.ConfirmarAsync("Excluir transferência", MensagemExclusaoTransferencia(editor.Tipo, editor.Valor), "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => transferencias.ExcluirAsync(editor.Id)))
        {
            Notificacao.Sucesso("Transferência excluída.");
            EditorTransferencia = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    private static string MensagemExclusaoTransferencia(TipoTransferencia tipo, decimal valor) =>
        $"A saída e a entrada desta transferência ({valor:C}) serão excluídas." + tipo switch
        {
            TipoTransferencia.AumentoDeLimite => "\n\nO limite do cartão volta a ser o que era antes dela.",
            TipoTransferencia.ResgateDeLimite => "\n\nO limite do cartão volta a ser o que era antes do resgate.",
            TipoTransferencia.PagamentoAntecipado => "\n\nO crédito sai da fatura do cartão.",
            _ => string.Empty,
        };

    [RelayCommand]
    private void Cancelar() => Editor = null;

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(t => t.Id == Editor?.Id));

    /// <summary>Uma transação do editor foi gravada (o celular marca a notificação de banco que a originou).</summary>
    public event Action<Transacao>? Salva;

    [RelayCommand]
    private async Task Salvar()
    {
        if (Editor is null) return;
        var (transacao, parcelas) = Editor.Montar();
        if (await ExecutarAsync(() => transacoes.SalvarAsync(transacao, parcelas)))
        {
            Salva?.Invoke(transacao);
            Notificacao.Sucesso(parcelas > 1 ? $"Compra lançada em {parcelas} parcelas." : "Transação salva.");
            Editor = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    [RelayCommand]
    private async Task AlternarSituacao(Transacao? t)
    {
        if (t is null) return;
        var nova = t.Situacao == SituacaoTransacao.Pendente ? SituacaoTransacao.Efetivada : SituacaoTransacao.Pendente;
        if (await ExecutarAsync(() => transacoes.AlterarSituacaoAsync(t.Id, nova)))
            await CarregarUltimoAsync(FiltrarInternoAsync);
    }

    [RelayCommand]
    private async Task Excluir(Transacao? t)
    {
        if (t is null) return;

        if (t.EhTransferencia)
        {
            Transferencia? transferencia = null;
            if (!await ExecutarAsync(async () => transferencia = await transferencias.ObterPorTransacaoAsync(t.Id)) || transferencia is null) return;
            if (!await dialogos.ConfirmarAsync("Excluir transferência",
                    $"\"{t.Descricao}\" faz parte de uma transferência. " + MensagemExclusaoTransferencia(transferencia.Tipo, transferencia.Valor),
                    "Excluir", destrutivo: true))
                return;

            if (await ExecutarAsync(() => transferencias.ExcluirAsync(transferencia.Id)))
            {
                Notificacao.Sucesso("Transferência excluída.");
                EditorTransferencia = null;
                await CarregarUltimoAsync(FiltrarInternoAsync);
            }

            return;
        }

        var aviso = t switch
        {
            { EhParteDeDivisao: true } => "\n\nÉ uma parte de uma transação dividida: o valor volta para a transação principal.",
            { TemPartes: true } => "\n\nEla está dividida em categorias: todas as partes também serão excluídas.",
            { ImportacaoId: not null } => "\n\nEla veio de uma importação de extrato e voltará a ficar pendente na conferência.",
            _ => string.Empty,
        };

        if (!await dialogos.ConfirmarAsync("Excluir transação", $"Deseja excluir \"{t.Descricao}\" ({t.Valor:C})?{aviso}", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => transacoes.ExcluirAsync(t.Id)))
        {
            Notificacao.Sucesso("Transação excluída.");
            Editor = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    // ---------- Divisão em categorias ----------

    [RelayCommand]
    private async Task AbrirDivisao()
    {
        if (Editor is not { PodeDividir: true } editor) return;
        IReadOnlyList<Transacao> grupo = [];
        if (!await ExecutarAsync(async () => grupo = await transacoes.ListarDivisaoAsync(editor.Id)) || grupo.Count == 0) return;

        var tipo = grupo[0].Tipo;
        Divisao = new DivisaoViewModel(grupo, _todasCategorias.Where(c => c.Tipo == tipo && !c.Sistema).ToList());
        Editor = null;
    }

    [RelayCommand]
    private void CancelarDivisao() => Divisao = null;

    [RelayCommand]
    private async Task ConfirmarDivisao()
    {
        if (Divisao is null) return;
        var divisao = Divisao;
        if (await ExecutarAsync(() => transacoes.DividirAsync(divisao.PrincipalId, divisao.Montar())))
        {
            Notificacao.Sucesso($"Transação dividida em {divisao.Partes.Count} categorias.");
            Divisao = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    [RelayCommand]
    private async Task JuntarDivisao()
    {
        if (Divisao is not { JaDividida: true } divisao) return;
        if (!await dialogos.ConfirmarAsync("Desfazer divisão",
                $"As partes de \"{divisao.Descricao}\" serão removidas e o valor total ({divisao.Total:C}) volta para uma transação só, na categoria da primeira parte.",
                "Desfazer divisão"))
            return;

        if (await ExecutarAsync(() => transacoes.JuntarAsync(divisao.PrincipalId)))
        {
            Notificacao.Sucesso("Divisão desfeita.");
            Divisao = null;
            await CarregarUltimoAsync(FiltrarInternoAsync);
        }
    }

    // ---------- Exportação ----------

    [RelayCommand]
    private async Task Exportar()
    {
        if (Lista.Count == 0)
        {
            Notificacao.Aviso("Não há transações na lista para exportar.");
            return;
        }

        var destino = dialogos.SalvarArquivo("Exportar transações", "Planilha CSV (*.csv)|*.csv", $"Transacoes_{Mes:yyyy-MM}.csv");
        if (destino is null) return;

        var lista = Lista;
        if (await ExecutarAsync(() => ExportadorCsv.SalvarAsync(destino, ExportadorCsv.Transacoes(lista.OrderBy(t => t.Data).ThenBy(t => t.Id)))))
            Notificacao.Sucesso($"{lista.Count} transação(ões) exportada(s) para {destino}");
    }
}

/// <summary>
/// Divisão de uma transação em várias categorias. A primeira parte fica com o que sobrar do total,
/// assim a soma sempre bate com o valor do banco.
/// </summary>
public partial class DivisaoViewModel : ObservableObject
{
    private readonly IReadOnlyList<Categoria> _categorias;

    public DivisaoViewModel(IReadOnlyList<Transacao> grupo, IReadOnlyList<Categoria> categorias)
    {
        _categorias = categorias;
        var principal = grupo[0];
        PrincipalId = principal.Id;
        Descricao = principal.Descricao;
        Total = grupo.Sum(t => t.Valor);
        JaDividida = grupo.Count > 1;

        foreach (var t in grupo)
            Adicionar(new ParteDivisaoViewModel(categorias, t.CategoriaId, t.SubcategoriaId, t.Valor,
                t == principal || t.Descricao == principal.Descricao ? null : t.Descricao, primeira: t == principal));
        if (grupo.Count == 1) Adicionar(new ParteDivisaoViewModel(categorias, null, null, 0, null, primeira: false));
    }

    public int PrincipalId { get; }
    public string Descricao { get; }
    public decimal Total { get; }
    public bool JaDividida { get; }
    public System.Collections.ObjectModel.ObservableCollection<ParteDivisaoViewModel> Partes { get; } = new();

    /// <summary>Valor da primeira parte: o total menos as demais.</summary>
    public decimal ValorPrimeira => Total - Partes.Skip(1).Sum(p => p.Valor);
    public bool Excedeu => ValorPrimeira <= 0;

    private void Adicionar(ParteDivisaoViewModel parte)
    {
        parte.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ParteDivisaoViewModel.Valor)) AtualizarPrimeira();
        };
        Partes.Add(parte);
        AtualizarPrimeira();
    }

    private void AtualizarPrimeira()
    {
        if (Partes.Count > 0) Partes[0].ValorCalculado = ValorPrimeira;
        OnPropertyChanged(nameof(ValorPrimeira));
        OnPropertyChanged(nameof(Excedeu));
    }

    [RelayCommand]
    private void AdicionarParte() => Adicionar(new ParteDivisaoViewModel(_categorias, null, null, 0, null, primeira: false));

    [RelayCommand]
    private void RemoverParte(ParteDivisaoViewModel? parte)
    {
        if (parte is null || parte.Primeira) return;
        Partes.Remove(parte);
        AtualizarPrimeira();
    }

    public IReadOnlyList<ParteDivisao> Montar() => Partes
        .Select(p => new ParteDivisao(p.Categoria?.Id, p.Subcategoria?.Id, p.Primeira ? ValorPrimeira : p.Valor, p.Descricao))
        .ToList();
}

/// <summary>Uma parte da divisão: categoria, subcategoria, valor e descrição opcional.</summary>
public partial class ParteDivisaoViewModel : ObservableObject
{
    public ParteDivisaoViewModel(IReadOnlyList<Categoria> categorias, int? categoriaId, int? subcategoriaId, decimal valor, string? descricao, bool primeira)
    {
        Categorias = categorias;
        Primeira = primeira;
        Categoria = categorias.FirstOrDefault(c => c.Id == categoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == subcategoriaId);
        Valor = valor;
        Descricao = descricao;
    }

    public IReadOnlyList<Categoria> Categorias { get; }
    public bool Primeira { get; }
    public bool Editavel => !Primeira;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias))]
    private Categoria? _categoria;

    [ObservableProperty] private Subcategoria? _subcategoria;
    [ObservableProperty] private decimal _valor;
    [ObservableProperty] private string? _descricao;

    /// <summary>Valor mostrado na primeira parte (calculado a partir das demais).</summary>
    [ObservableProperty] private decimal _valorCalculado;

    public IReadOnlyList<Subcategoria> Subcategorias => Categoria?.Subcategorias.ToList() ?? [];
    public bool TemSubcategorias => Subcategorias.Count > 0;

    partial void OnCategoriaChanged(Categoria? value)
    {
        if (Subcategoria is not null && Subcategoria.CategoriaId != value?.Id) Subcategoria = null;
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
        Etiquetas = original.Etiquetas;
        Origem = origens.FirstOrDefault(o => (o.ContaId != null && o.ContaId == original.ContaId) || (o.CartaoId != null && o.CartaoId == original.CartaoCreditoId))
                  ?? origens.FirstOrDefault();
        AtualizarCategorias();
        Categoria = Categorias.FirstOrDefault(c => c.Id == original.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == original.SubcategoriaId);
    }

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;

    /// <summary>Transações já gravadas (exceto pagamentos de fatura) podem ser divididas em várias categorias.</summary>
    public bool PodeDividir => !Novo && !_original.EhPagamentoFatura;
    public bool EhDividida => _original.EhDividida;
    public string Titulo => Novo ? (Tipo == TipoTransacao.Receita ? "Nova receita" : "Nova despesa") : "Editar transação";
    public IReadOnlyList<OrigemLancamento> Origens { get; }

    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty] private decimal _valor;
    [ObservableProperty] private DateTime? _data;
    [ObservableProperty] private string? _observacao;
    [ObservableProperty] private string? _etiquetas;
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
            TransacaoPrincipalId = _original.TransacaoPrincipalId,
            ItemImportacaoOrigemId = _original.ItemImportacaoOrigemId,
            DividaId = _original.DividaId,
            Etiquetas = Etiquetas,
        };

        return (transacao, PermiteParcelar ? Math.Max(1, Parcelas) : 1);
    }
}
