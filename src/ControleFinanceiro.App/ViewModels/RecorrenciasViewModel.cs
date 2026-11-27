using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Linha da lista: a recorrência e a data do próximo lançamento (hoje ou depois).</summary>
public sealed record LinhaRecorrencia(Recorrencia Recorrencia, DateOnly? Proxima)
{
    public string Situacao => !Recorrencia.Ativa ? "Pausada" : Proxima is null ? "Encerrada" : "Ativa";
    public bool EmAndamento => Recorrencia.Ativa && Proxima is not null;
    public bool EhInterna => Recorrencia.Categoria?.MovimentacaoInterna == true || Recorrencia.Subcategoria?.MovimentacaoInterna == true;
}

/// <summary>Lançamentos recorrentes: cadastro, pausa e resumo do que entra e sai por mês.</summary>
public partial class RecorrenciasViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    IRecorrenciaService recorrencias,
    IContaService contas,
    ICartaoService cartoes,
    ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemRecorrencias))]
    private IReadOnlyList<LinhaRecorrencia> _lista = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultadoMensal))]
    private decimal _receitasMensais;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultadoMensal))]
    private decimal _despesasMensais;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private RecorrenciaEditorViewModel? _editor;

    public bool Editando => Editor is not null;
    public bool TemRecorrencias => Lista.Count > 0;
    public decimal ResultadoMensal => ReceitasMensais - DespesasMensais;

    private IReadOnlyList<OrigemLancamento> _origens = [];
    private IReadOnlyList<Categoria> _categorias = [];

    private static DateOnly Hoje => DateOnly.FromDateTime(DateTime.Today);

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        _categorias = await categorias.ListarAsync();
        _origens = (await contas.ListarAsync()).Select(c => new OrigemLancamento(c.Nome, c.Id, null, false))
            .Concat((await cartoes.ListarAsync()).Select(c => new OrigemLancamento($"💳 {c.Nome}", null, c.Id, true)))
            .ToList();
        ct.ThrowIfCancellationRequested();
        await AtualizarListaAsync();
    });

    private async Task AtualizarListaAsync()
    {
        Lista = (await recorrencias.ListarAsync())
            .Select(r => new LinhaRecorrencia(r, r.ProximaDataAPartirDe(Hoje)))
            .ToList();

        // Resumo mensal sem movimentações internas, como nos relatórios.
        var emAndamento = Lista.Where(l => l.EmAndamento && !l.EhInterna).Select(l => l.Recorrencia).ToList();
        ReceitasMensais = emAndamento.Where(r => r.Tipo == TipoTransacao.Receita).Sum(r => r.ValorMensal);
        DespesasMensais = emAndamento.Where(r => r.Tipo == TipoTransacao.Despesa).Sum(r => r.ValorMensal);
    }

    [RelayCommand]
    private void Nova(string? tipo)
    {
        if (_origens.Count == 0)
        {
            Notificacao.Aviso("Cadastre uma conta ou um cartão antes de criar um lançamento recorrente.");
            return;
        }

        var recorrencia = new Recorrencia
        {
            Tipo = tipo == "Receita" ? TipoTransacao.Receita : TipoTransacao.Despesa,
            DataInicio = Hoje,
            ContaId = _origens.FirstOrDefault(o => !o.EhCartao)?.ContaId,
            CartaoCreditoId = _origens.All(o => o.EhCartao) ? _origens[0].CartaoId : null,
        };
        Editor = new RecorrenciaEditorViewModel(recorrencia, _origens, _categorias);
    }

    [RelayCommand]
    private void Editar(LinhaRecorrencia? linha)
    {
        if (linha is null) return;
        Editor = new RecorrenciaEditorViewModel(linha.Recorrencia, _origens, _categorias);
    }

    // ---------- Sugestões a partir do histórico ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSugestoes))]
    private IReadOnlyList<SugestaoRecorrencia> _sugestoes = [];

    public bool TemSugestoes => Sugestoes.Count > 0;

    [RelayCommand]
    private async Task BuscarSugestoes()
    {
        IReadOnlyList<SugestaoRecorrencia> encontradas = [];
        if (!await ExecutarAsync(async () => encontradas = await recorrencias.SugerirAsync())) return;
        Sugestoes = encontradas;
        if (encontradas.Count == 0)
            Notificacao.Aviso("Nenhuma cobrança mensal nova encontrada nos últimos 6 meses.");
    }

    [RelayCommand]
    private void CriarDaSugestao(SugestaoRecorrencia? s)
    {
        if (s is null) return;
        Editor = new RecorrenciaEditorViewModel(new Recorrencia
        {
            Descricao = s.Descricao, Valor = s.Valor, ValorVariavel = s.ValorVariavel, Tipo = s.Tipo,
            ContaId = s.ContaId, CartaoCreditoId = s.CartaoCreditoId, CategoriaId = s.CategoriaId, SubcategoriaId = s.SubcategoriaId,
            DataInicio = s.ProximaData,
        }, _origens, _categorias);
        Sugestoes = Sugestoes.Where(x => x != s).ToList();
    }

    [RelayCommand]
    private void DispensarSugestao(SugestaoRecorrencia? s) => Sugestoes = Sugestoes.Where(x => x != s).ToList();

    [RelayCommand]
    private void FecharSugestoes() => Sugestoes = [];

    [RelayCommand]
    private void Cancelar() => Editor = null;

    [RelayCommand]
    private async Task Salvar()
    {
        if (Editor is null) return;
        var novo = Editor.Novo;
        if (await ExecutarAsync(() => recorrencias.SalvarAsync(Editor.Montar())))
        {
            Notificacao.Sucesso(novo
                ? "Lançamento recorrente criado. As próximas ocorrências já aparecem em Transações."
                : "Lançamento recorrente salvo. Os pendentes de hoje em diante foram atualizados.");
            Editor = null;
            await ExecutarAsync(AtualizarListaAsync);
        }
    }

    [RelayCommand]
    private async Task AlternarAtiva(LinhaRecorrencia? linha)
    {
        if (linha is null) return;
        var copia = RecorrenciaEditorViewModel.Copiar(linha.Recorrencia);
        copia.Ativa = !copia.Ativa;
        if (await ExecutarAsync(() => recorrencias.SalvarAsync(copia)))
        {
            Notificacao.Sucesso(copia.Ativa
                ? $"\"{copia.Descricao}\" retomada."
                : $"\"{copia.Descricao}\" pausada. Os lançamentos pendentes de hoje em diante foram removidos.");
            await ExecutarAsync(AtualizarListaAsync);
        }
    }

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(l => l.Recorrencia.Id == Editor?.Id));

    [RelayCommand]
    private async Task Excluir(LinhaRecorrencia? linha)
    {
        if (linha is null) return;
        var r = linha.Recorrencia;
        if (!await dialogos.ConfirmarAsync("Excluir lançamento recorrente",
                $"Deseja excluir \"{r.Descricao}\" ({r.Valor:C}, {Descrever(r.Frequencia)})?\n\n" +
                "Os lançamentos pendentes de hoje em diante serão removidos. Os que já foram lançados continuam em Transações.",
                "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => recorrencias.ExcluirAsync(r.Id)))
        {
            Notificacao.Sucesso("Lançamento recorrente excluído.");
            Editor = null;
            await ExecutarAsync(AtualizarListaAsync);
        }
    }

    private static string Descrever(FrequenciaRecorrencia frequencia) =>
        OpcaoEnum<FrequenciaRecorrencia>.Todas.First(o => o.Valor == frequencia).Descricao.ToLowerInvariant();
}

/// <summary>Formulário de lançamento recorrente (novo ou edição), com a prévia das próximas datas.</summary>
public partial class RecorrenciaEditorViewModel : ObservableObject
{
    private readonly Recorrencia _original;
    private readonly IReadOnlyList<Categoria> _todasCategorias;

    public RecorrenciaEditorViewModel(Recorrencia original, IReadOnlyList<OrigemLancamento> origens, IReadOnlyList<Categoria> categorias)
    {
        _original = original;
        _todasCategorias = categorias;
        Origens = origens;

        Descricao = original.Descricao;
        Valor = original.Valor;
        Tipo = original.Tipo;
        Frequencia = original.Frequencia;
        DataInicio = original.DataInicio.ToDateTime(TimeOnly.MinValue);
        DataFim = original.DataFim?.ToDateTime(TimeOnly.MinValue);
        ValorVariavel = original.ValorVariavel;
        Ativa = original.Ativa;
        Observacao = original.Observacao;
        Origem = origens.FirstOrDefault(o => (o.ContaId != null && o.ContaId == original.ContaId) || (o.CartaoId != null && o.CartaoId == original.CartaoCreditoId))
                 ?? origens.FirstOrDefault();
        AtualizarCategorias();
        Categoria = Categorias.FirstOrDefault(c => c.Id == original.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == original.SubcategoriaId);
    }

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;
    public string Titulo => Novo ? (Tipo == TipoTransacao.Receita ? "Nova receita recorrente" : "Nova despesa recorrente") : "Editar recorrente";
    public IReadOnlyList<OrigemLancamento> Origens { get; }
    public IReadOnlyList<OpcaoEnum<FrequenciaRecorrencia>> Frequencias => OpcaoEnum<FrequenciaRecorrencia>.Todas;

    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty] private decimal _valor;
    [ObservableProperty] private string? _observacao;
    [ObservableProperty] private bool _valorVariavel;
    [ObservableProperty] private bool _ativa;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Previa))]
    private FrequenciaRecorrencia _frequencia;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Previa))]
    private DateTime? _dataInicio;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Previa))]
    private DateTime? _dataFim;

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
    [NotifyPropertyChangedFor(nameof(EhCartao), nameof(Explicacao))]
    private OrigemLancamento? _origem;

    public bool EhCartao => Origem?.EhCartao == true;

    public bool EhReceita
    {
        get => Tipo == TipoTransacao.Receita;
        set => Tipo = value ? TipoTransacao.Receita : TipoTransacao.Despesa;
    }

    public string Explicacao => EhCartao
        ? "No cartão, cada compra é lançada já efetivada no dia da cobrança e entra na fatura correspondente."
        : "Em conta, os lançamentos entram como pendentes até o fim do mês seguinte: aparecem no saldo previsto e são conciliados ao importar o extrato (ou confirmados por você em Transações).";

    /// <summary>As próximas datas a partir de hoje, para conferir dia e frequência antes de salvar.</summary>
    public string Previa
    {
        get
        {
            if (DataInicio is null) return string.Empty;
            var modelo = new Recorrencia
            {
                Frequencia = Frequencia,
                DataInicio = DateOnly.FromDateTime(DataInicio.Value),
                DataFim = DataFim is null ? null : DateOnly.FromDateTime(DataFim.Value),
            };

            var hoje = DateOnly.FromDateTime(DateTime.Today);
            var datas = Enumerable.Range(0, 2000)
                .Select(modelo.DataDaOcorrencia)
                .TakeWhile(d => modelo.DataFim is null || d <= modelo.DataFim)
                .SkipWhile(d => d < hoje)
                .Take(4)
                .Select(d => d.ToString("dd/MM/yyyy"))
                .ToList();

            return datas.Count == 0 ? "Nenhum lançamento a partir de hoje." : string.Join("  ·  ", datas) + (datas.Count == 4 ? "  ..." : "");
        }
    }

    partial void OnTipoChanged(TipoTransacao value) => AtualizarCategorias();

    private void AtualizarCategorias()
    {
        var atual = Categoria?.Id;
        Categorias = _todasCategorias.Where(c => c.Tipo == Tipo && !c.Sistema).ToList();
        Categoria = Categorias.FirstOrDefault(c => c.Id == atual);
    }

    public Recorrencia Montar()
    {
        var r = Copiar(_original);
        r.Descricao = Descricao ?? string.Empty;
        r.Valor = Valor;
        r.Tipo = Tipo;
        r.Frequencia = Frequencia;
        r.DataInicio = DateOnly.FromDateTime(DataInicio ?? DateTime.Today);
        r.DataFim = DataFim is null ? null : DateOnly.FromDateTime(DataFim.Value);
        r.ValorVariavel = !EhCartao && ValorVariavel;
        r.Ativa = Ativa;
        r.Observacao = Observacao;
        r.CategoriaId = Categoria?.Id;
        r.SubcategoriaId = Subcategoria?.Id;
        r.ContaId = Origem?.ContaId;
        r.CartaoCreditoId = Origem?.CartaoId;
        return r;
    }

    /// <summary>Cópia sem as entidades relacionadas, para salvar sem alterar o item da lista.</summary>
    public static Recorrencia Copiar(Recorrencia r) => new()
    {
        Id = r.Id, CriadoEm = r.CriadoEm, Descricao = r.Descricao, Valor = r.Valor, Tipo = r.Tipo,
        CategoriaId = r.CategoriaId, SubcategoriaId = r.SubcategoriaId, ContaId = r.ContaId, CartaoCreditoId = r.CartaoCreditoId,
        Frequencia = r.Frequencia, DataInicio = r.DataInicio, DataFim = r.DataFim, ValorVariavel = r.ValorVariavel,
        Ativa = r.Ativa, Observacao = r.Observacao, ProximaOcorrencia = r.ProximaOcorrencia,
    };
}
