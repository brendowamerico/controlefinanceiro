using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Entities;

public abstract class Entidade
{
    public int Id { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.Now;
}

public class Conta : Entidade
{
    public string Nome { get; set; } = string.Empty;
    public TipoConta Tipo { get; set; } = TipoConta.Corrente;
    public string? Banco { get; set; }
    public string? Agencia { get; set; }
    public string? Numero { get; set; }
    public decimal SaldoInicial { get; set; }
    public string Cor { get; set; } = "#2563EB";
    public bool Ativa { get; set; } = true;

    public ICollection<Transacao> Transacoes { get; set; } = new List<Transacao>();

    public override string ToString() => Nome;
}

public class Categoria : Entidade
{
    public string Nome { get; set; } = string.Empty;
    public TipoTransacao Tipo { get; set; } = TipoTransacao.Despesa;
    public string Cor { get; set; } = "#64748B";

    /// <summary>
    /// Termos separados por ";" usados para sugerir esta categoria automaticamente
    /// na importação de extratos (ex.: "SUPERMERCADO;MERCADO;PANIFICADORA").
    /// </summary>
    public string PalavrasChave { get; set; } = string.Empty;

    /// <summary>Categorias de sistema (ex.: pagamento de fatura) não podem ser excluídas.</summary>
    public bool Sistema { get; set; }

    /// <summary>
    /// Movimentação interna (aplicação/resgate de investimento, transferência entre contas próprias):
    /// altera o saldo das contas, mas não é receita nem despesa e fica fora dos relatórios.
    /// </summary>
    public bool MovimentacaoInterna { get; set; }

    public ICollection<Subcategoria> Subcategorias { get; set; } = new List<Subcategoria>();

    public override string ToString() => Nome;
}

/// <summary>Detalhamento opcional de uma categoria (ex.: Moradia → Energia, Água, Aluguel).</summary>
public class Subcategoria : Entidade
{
    public int CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }
    public string Nome { get; set; } = string.Empty;

    /// <summary>Termos separados por ";" — mais específicos que os da categoria, têm prioridade na sugestão.</summary>
    public string PalavrasChave { get; set; } = string.Empty;

    /// <summary>
    /// Marca só esta subcategoria como movimentação interna (ex.: Transferências › Entre contas),
    /// mesmo que a categoria não seja. Veja <see cref="Categoria.MovimentacaoInterna"/>.
    /// </summary>
    public bool MovimentacaoInterna { get; set; }

    public override string ToString() => Nome;
}

public class CartaoCredito : Entidade
{
    public string Nome { get; set; } = string.Empty;
    public string? Bandeira { get; set; }
    public decimal Limite { get; set; }
    public int DiaFechamento { get; set; } = 1;
    public int DiaVencimento { get; set; } = 10;
    public int? ContaPagamentoId { get; set; }
    public Conta? ContaPagamento { get; set; }
    public string Cor { get; set; } = "#7C3AED";
    public bool Ativo { get; set; } = true;

    public ICollection<Transacao> Transacoes { get; set; } = new List<Transacao>();

    /// <summary>
    /// Define o mês da fatura de uma compra: compras feitas no dia do fechamento
    /// ou depois entram na fatura do mês seguinte.
    /// </summary>
    public DateOnly CalcularMesFatura(DateOnly dataCompra)
    {
        var mes = new DateOnly(dataCompra.Year, dataCompra.Month, 1);
        return dataCompra.Day >= DiaFechamento ? mes.AddMonths(1) : mes;
    }

    public DateOnly CalcularVencimento(DateOnly mesFatura)
    {
        var dia = Math.Min(DiaVencimento, DateTime.DaysInMonth(mesFatura.Year, mesFatura.Month));
        return new DateOnly(mesFatura.Year, mesFatura.Month, dia);
    }

    public override string ToString() => Nome;
}

public class Transacao : Entidade
{
    public DateOnly Data { get; set; }
    public string Descricao { get; set; } = string.Empty;

    /// <summary>Valor sempre positivo; o sentido é dado por <see cref="Tipo"/>.</summary>
    public decimal Valor { get; set; }

    public TipoTransacao Tipo { get; set; }
    public SituacaoTransacao Situacao { get; set; } = SituacaoTransacao.Efetivada;

    public int? CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }

    public int? SubcategoriaId { get; set; }
    public Subcategoria? Subcategoria { get; set; }

    /// <summary>Conta movimentada (nulo quando a transação é de cartão de crédito).</summary>
    public int? ContaId { get; set; }
    public Conta? Conta { get; set; }

    /// <summary>Cartão usado na compra (nulo quando a transação é de conta).</summary>
    public int? CartaoCreditoId { get; set; }
    public CartaoCredito? CartaoCredito { get; set; }

    /// <summary>Mês de referência da fatura (dia 1) para compras no cartão.</summary>
    public DateOnly? MesFatura { get; set; }

    public int? Parcela { get; set; }
    public int? TotalParcelas { get; set; }

    /// <summary>Preenchido quando esta transação é o pagamento de uma fatura de cartão.</summary>
    public int? PagamentoFaturaCartaoId { get; set; }
    public DateOnly? PagamentoFaturaMes { get; set; }

    public string? Documento { get; set; }
    public string? Observacao { get; set; }

    /// <summary>Chave única do lançamento no extrato de origem, usada para evitar duplicidade.</summary>
    public string? ChaveImportacao { get; set; }
    public int? ImportacaoId { get; set; }

    public decimal ValorComSinal => Tipo == TipoTransacao.Receita ? Valor : -Valor;
    public bool ContaNoSaldo => Situacao != SituacaoTransacao.Pendente;
    public bool EhPagamentoFatura => PagamentoFaturaCartaoId.HasValue;

    /// <summary>
    /// Movimentação interna pela categoria ou pela subcategoria (exige que estejam carregadas).
    /// Conta no saldo, mas não como receita/despesa.
    /// </summary>
    public bool EhMovimentacaoInterna => Categoria?.MovimentacaoInterna == true || Subcategoria?.MovimentacaoInterna == true;

    /// <summary>Entra nos totais de receitas/despesas (não é pagamento de fatura nem movimentação interna).</summary>
    public bool ContaComoReceitaOuDespesa => !EhPagamentoFatura && !EhMovimentacaoInterna;
}

public class Importacao : Entidade
{
    public FormatoImportacao Formato { get; set; }
    public StatusImportacao Status { get; set; } = StatusImportacao.EmConferencia;
    public string NomeArquivo { get; set; } = string.Empty;
    public int ContaId { get; set; }
    public Conta? Conta { get; set; }

    public string? Banco { get; set; }
    public string? Agencia { get; set; }
    public string? NumeroConta { get; set; }
    public DateOnly? PeriodoInicio { get; set; }
    public DateOnly? PeriodoFim { get; set; }
    public decimal? SaldoAnterior { get; set; }
    public decimal? SaldoFinal { get; set; }
    public decimal TotalCreditos { get; set; }
    public decimal TotalDebitos { get; set; }
    public DateTime? ConcluidaEm { get; set; }

    public ICollection<ItemImportacao> Itens { get; set; } = new List<ItemImportacao>();
}

public class ItemImportacao : Entidade
{
    public int ImportacaoId { get; set; }
    public Importacao? Importacao { get; set; }

    public int Ordem { get; set; }
    public DateOnly Data { get; set; }
    public string Descricao { get; set; } = string.Empty;
    public string DescricaoOriginal { get; set; } = string.Empty;

    /// <summary>Favorecido/estabelecimento — termo usado para aprender a categoria.</summary>
    public string? Complemento { get; set; }
    public string? Documento { get; set; }

    /// <summary>Valor com sinal (+ crédito, − débito), exatamente como no extrato.</summary>
    public decimal Valor { get; set; }
    public decimal? SaldoApos { get; set; }
    public string Chave { get; set; } = string.Empty;

    public int? CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }

    public int? SubcategoriaId { get; set; }
    public Subcategoria? Subcategoria { get; set; }

    public StatusItemImportacao Status { get; set; } = StatusItemImportacao.Pendente;

    /// <summary>Já existe transação com a mesma chave (lançamento importado anteriormente).</summary>
    public bool Duplicado { get; set; }

    /// <summary>Transação manual pendente que corresponde a este lançamento (conciliação).</summary>
    public int? TransacaoCorrespondenteId { get; set; }

    /// <summary>Transação gerada/conciliada após a aprovação.</summary>
    public int? TransacaoId { get; set; }

    public TipoTransacao Tipo => Valor >= 0 ? TipoTransacao.Receita : TipoTransacao.Despesa;
}
