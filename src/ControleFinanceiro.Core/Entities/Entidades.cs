using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Entities;

public abstract class Entidade
{
    public int Id { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.Now;

    /// <summary>
    /// Identificador global (32 caracteres hexadecimais), igual em todos os aparelhos sincronizados.
    /// O <see cref="Id"/> é só local: cada banco numera os registros do seu jeito.
    /// </summary>
    public string Uid { get; set; } = NovoUid();

    public static string NovoUid() => Guid.NewGuid().ToString("N");

    /// <summary>Uid determinístico: o mesmo registro gerado em dois aparelhos (ex.: ocorrência de recorrência) é um só.</summary>
    public static string UidDerivado(string texto) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(texto)))[..32];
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

    /// <summary>Últimos 4 dígitos do cartão, usados para reconhecer a fatura na importação.</summary>
    public string? Final { get; set; }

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

    /// <summary>Lançamento recorrente que gerou esta transação e o número da ocorrência (0 = primeira).</summary>
    public int? RecorrenciaId { get; set; }
    public int? RecorrenciaNumero { get; set; }

    /// <summary>
    /// Parcela futura lançada ao aprovar uma compra parcelada de uma fatura importada: aponta para o item da importação
    /// que a gerou, para ser removida se a aprovação for desfeita (enquanto nenhuma fatura posterior a confirmar).
    /// </summary>
    public int? ItemImportacaoOrigemId { get; set; }

    /// <summary>Saída ou entrada de uma transferência (entre contas ou com o cartão): editada e excluída pela transferência.</summary>
    public int? TransferenciaId { get; set; }

    public bool EhTransferencia => TransferenciaId.HasValue;

    /// <summary>Parcela (ou movimento inicial) de um empréstimo/dívida; o número da parcela fica em <see cref="Parcela"/>.</summary>
    public int? DividaId { get; set; }

    public bool EhDivida => DividaId.HasValue;

    /// <summary>Etiquetas livres separadas por "; " (ex.: "viagem 2026; reforma"), para agrupar gastos de várias categorias.</summary>
    public string? Etiquetas { get; set; }

    /// <summary>
    /// Parte de uma transação dividida em várias categorias: aponta para a transação principal (a que veio do banco).
    /// A soma da principal com as partes é o valor original; as partes acompanham data, conta e situação da principal.
    /// </summary>
    public int? TransacaoPrincipalId { get; set; }

    public bool EhParteDeDivisao => TransacaoPrincipalId.HasValue;

    /// <summary>Preenchido nas listagens: esta é a transação principal de uma divisão (tem partes).</summary>
    public bool TemPartes { get; set; }

    public bool EhDividida => EhParteDeDivisao || TemPartes;

    public IEnumerable<string> ListaEtiquetas => SepararEtiquetas(Etiquetas);

    /// <summary>Separa por ";" ou ",", sem vazios e sem repetir (ignorando maiúsculas).</summary>
    public static IEnumerable<string> SepararEtiquetas(string? etiquetas) =>
        (etiquetas ?? string.Empty)
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(e => e.Length > 0)
            .DistinctBy(e => e.ToUpperInvariant());

    /// <summary>Formato gravado: etiquetas separadas por "; ", ou nulo quando não há nenhuma.</summary>
    public static string? NormalizarEtiquetas(string? etiquetas) =>
        SepararEtiquetas(etiquetas).ToList() is { Count: > 0 } lista ? string.Join("; ", lista) : null;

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

    public bool EhRecorrente => RecorrenciaId.HasValue;
}

/// <summary>
/// Lançamento que se repete (aluguel, salário, assinatura). Gera as transações com antecedência:
/// em conta, como pendentes até o fim do mês seguinte (confirmadas manualmente ou conciliadas pela importação);
/// no cartão, já efetivadas no dia da cobrança.
/// </summary>
public class Recorrencia : Entidade
{
    public string Descricao { get; set; } = string.Empty;

    /// <summary>Valor sempre positivo; o sentido é dado por <see cref="Tipo"/>.</summary>
    public decimal Valor { get; set; }

    public TipoTransacao Tipo { get; set; } = TipoTransacao.Despesa;

    public int? CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }

    public int? SubcategoriaId { get; set; }
    public Subcategoria? Subcategoria { get; set; }

    public int? ContaId { get; set; }
    public Conta? Conta { get; set; }

    public int? CartaoCreditoId { get; set; }
    public CartaoCredito? CartaoCredito { get; set; }

    public FrequenciaRecorrencia Frequencia { get; set; } = FrequenciaRecorrencia.Mensal;

    /// <summary>Data do primeiro lançamento; as seguintes mantêm o mesmo dia (ajustado ao fim de meses curtos).</summary>
    public DateOnly DataInicio { get; set; }

    /// <summary>Último dia em que pode haver lançamento (nulo = sem fim).</summary>
    public DateOnly? DataFim { get; set; }

    /// <summary>
    /// O valor muda a cada mês (ex.: energia). Na importação, o lançamento previsto é conciliado com o do extrato
    /// da mesma categoria mesmo que o valor seja diferente, e passa a ter o valor do extrato.
    /// </summary>
    public bool ValorVariavel { get; set; }

    public bool Ativa { get; set; } = true;
    public string? Observacao { get; set; }

    /// <summary>Número da próxima ocorrência a gerar. Uma transação gerada e depois excluída não volta.</summary>
    public int ProximaOcorrencia { get; set; }

    public DateOnly DataDaOcorrencia(int numero) => Frequencia switch
    {
        FrequenciaRecorrencia.Semanal => DataInicio.AddDays(7 * numero),
        FrequenciaRecorrencia.Quinzenal => DataInicio.AddDays(14 * numero),
        _ => DataInicio.AddMonths(MesesEntreOcorrencias * numero),
    };

    /// <summary>Data da próxima ocorrência ainda não gerada, ou nulo se a recorrência terminou.</summary>
    public DateOnly? ProximaData
    {
        get
        {
            var data = DataDaOcorrencia(ProximaOcorrencia);
            return DataFim is null || data <= DataFim ? data : null;
        }
    }

    /// <summary>Primeira ocorrência na data informada ou depois (nulo se a recorrência já terminou).</summary>
    public DateOnly? ProximaDataAPartirDe(DateOnly data)
    {
        for (var numero = 0; ; numero++)
        {
            var ocorrencia = DataDaOcorrencia(numero);
            if (DataFim is { } fim && ocorrencia > fim) return null;
            if (ocorrencia >= data) return ocorrencia;
        }
    }

    /// <summary>Valor médio por mês, para o resumo da tela.</summary>
    public decimal ValorMensal => Frequencia switch
    {
        FrequenciaRecorrencia.Semanal => Math.Round(Valor * 52 / 12, 2),
        FrequenciaRecorrencia.Quinzenal => Math.Round(Valor * 26 / 12, 2),
        _ => Math.Round(Valor / MesesEntreOcorrencias, 2),
    };

    private int MesesEntreOcorrencias => Frequencia switch
    {
        FrequenciaRecorrencia.Bimestral => 2,
        FrequenciaRecorrencia.Trimestral => 3,
        FrequenciaRecorrencia.Semestral => 6,
        FrequenciaRecorrencia.Anual => 12,
        _ => 1,
    };

    public decimal ValorComSinal => Tipo == TipoTransacao.Receita ? Valor : -Valor;

    public override string ToString() => Descricao;
}

public class Importacao : Entidade
{
    public FormatoImportacao Formato { get; set; }
    public StatusImportacao Status { get; set; } = StatusImportacao.EmConferencia;
    public string NomeArquivo { get; set; } = string.Empty;

    /// <summary>Conta do extrato (nulo quando a importação é a fatura de um cartão).</summary>
    public int? ContaId { get; set; }
    public Conta? Conta { get; set; }

    /// <summary>Cartão da fatura importada (nulo quando é o extrato de uma conta).</summary>
    public int? CartaoCreditoId { get; set; }
    public CartaoCredito? CartaoCredito { get; set; }

    /// <summary>Mês da fatura (dia 1), o mesmo <see cref="Transacao.MesFatura"/> das compras dela.</summary>
    public DateOnly? MesFatura { get; set; }

    /// <summary>Total a pagar informado na fatura, para conferir com o total no sistema.</summary>
    public decimal? TotalFatura { get; set; }

    public bool EhFaturaCartao => CartaoCreditoId.HasValue;

    /// <summary>Onde os lançamentos entram: nome da conta, ou do cartão com o mês da fatura.</summary>
    public string Destino => CartaoCredito is { } cartao
        ? $"{cartao.Nome} · fatura {MesFatura:MM/yyyy}"
        : Conta?.Nome ?? string.Empty;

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

    /// <summary>Data e valor do lançamento manual antes da conciliação, para restaurá-los se a aprovação for desfeita.</summary>
    public DateOnly? DataAntesDaConciliacao { get; set; }
    public decimal? ValorAntesDaConciliacao { get; set; }

    /// <summary>Na fatura de cartão: situação e mês da fatura do lançamento antes da conciliação.</summary>
    public SituacaoTransacao? SituacaoAntesDaConciliacao { get; set; }
    public DateOnly? MesFaturaAntesDaConciliacao { get; set; }

    /// <summary>Compra parcelada na fatura: número da parcela e total de parcelas (ex.: 3 de 10).</summary>
    public int? Parcela { get; set; }
    public int? TotalParcelas { get; set; }

    /// <summary>Pagamento da fatura anterior: já entra pela conta que pagou, então fica ignorado.</summary>
    public bool PagamentoFatura { get; set; }

    /// <summary>
    /// Termo que esta aprovação ensinou à categoria (ou subcategoria) escolhida. Se a aprovação for desfeita,
    /// o termo é removido — a menos que outro item aprovado tenha ensinado o mesmo.
    /// </summary>
    public string? TermoAprendido { get; set; }
    public int? TermoAprendidoCategoriaId { get; set; }
    public int? TermoAprendidoSubcategoriaId { get; set; }

    public TipoTransacao Tipo => Valor >= 0 ? TipoTransacao.Receita : TipoTransacao.Despesa;
}

/// <summary>
/// Limite mensal de despesas para uma categoria (todas as subcategorias) ou para uma subcategoria específica.
/// Vale para todos os meses; o acompanhamento compara com as despesas do mês, pela data da compra.
/// </summary>
public class Orcamento : Entidade
{
    public int CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }

    public int? SubcategoriaId { get; set; }
    public Subcategoria? Subcategoria { get; set; }

    public decimal ValorMensal { get; set; }

    public string Nome => Subcategoria is null ? Categoria?.Nome ?? string.Empty : $"{Categoria?.Nome} › {Subcategoria.Nome}";
}

/// <summary>
/// Objetivo de economia (reserva de emergência, viagem). O progresso vem do saldo de uma conta vinculada
/// ou, sem conta, do valor guardado informado pelo usuário.
/// </summary>
public class Meta : Entidade
{
    public string Nome { get; set; } = string.Empty;
    public decimal ValorAlvo { get; set; }
    public DateOnly? DataAlvo { get; set; }

    public int? ContaId { get; set; }
    public Conta? Conta { get; set; }

    /// <summary>Valor já guardado, usado quando não há conta vinculada.</summary>
    public decimal ValorGuardado { get; set; }

    public string Cor { get; set; } = "#16A34A";
    public string? Observacao { get; set; }

    public override string ToString() => Nome;
}

/// <summary>
/// Regra automática: quando a descrição do lançamento contém <see cref="Texto"/>, define a categoria/subcategoria
/// e/ou troca a descrição. Vale na importação de extratos e pode ser aplicada às transações já lançadas.
/// Regras têm prioridade sobre as palavras-chave das categorias; entre regras, vence o texto mais longo.
/// </summary>
public class Regra : Entidade
{
    public string Texto { get; set; } = string.Empty;

    /// <summary>Restringe a regra a receitas ou despesas (nulo = ambas).</summary>
    public TipoTransacao? Tipo { get; set; }

    public int? CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }

    public int? SubcategoriaId { get; set; }
    public Subcategoria? Subcategoria { get; set; }

    /// <summary>Nova descrição (ex.: "PAG*ACADEMIAXYZ" → "Academia"); nula mantém a original.</summary>
    public string? NovaDescricao { get; set; }

    public bool Ativa { get; set; } = true;

    public override string ToString() => Texto;
}

/// <summary>
/// Transferência de dinheiro próprio: entre contas, ou entre uma conta e o cartão de crédito (pagamento antecipado da fatura,
/// aumento ou resgate de limite garantido). Gera as transações de saída e de entrada, ligadas a ela, em categorias de
/// movimentação interna — alteram os saldos, mas não contam como receita nem despesa.
/// </summary>
public class Transferencia : Entidade
{
    public TipoTransferencia Tipo { get; set; } = TipoTransferencia.EntreContas;
    public DateOnly Data { get; set; }

    /// <summary>Valor sempre positivo.</summary>
    public decimal Valor { get; set; }

    /// <summary>Descrição opcional; sem ela, as transações recebem uma descrição automática ("Transferência para ...").</summary>
    public string? Descricao { get; set; }
    public string? Observacao { get; set; }

    /// <summary>Conta de onde o dinheiro sai (nulo no resgate de limite, em que sai do cartão).</summary>
    public int? ContaOrigemId { get; set; }
    public Conta? ContaOrigem { get; set; }

    /// <summary>Conta para onde o dinheiro vai (entre contas e resgate de limite).</summary>
    public int? ContaDestinoId { get; set; }
    public Conta? ContaDestino { get; set; }

    /// <summary>Cartão envolvido (pagamento antecipado, aumento ou resgate de limite).</summary>
    public int? CartaoCreditoId { get; set; }
    public CartaoCredito? CartaoCredito { get; set; }

    /// <summary>Pagamento antecipado: fatura (mês, dia 1) que recebe o crédito.</summary>
    public DateOnly? MesFatura { get; set; }

    /// <summary>Situação das transações nas contas: efetivada, ou pendente quando é só agendada.</summary>
    public SituacaoTransacao Situacao { get; set; } = SituacaoTransacao.Efetivada;

    public bool EnvolveCartao => Tipo != TipoTransferencia.EntreContas;

    /// <summary>Quanto a transferência muda o limite total do cartão (só no aumento e no resgate de limite).</summary>
    public decimal EfeitoNoLimite => Tipo switch
    {
        TipoTransferencia.AumentoDeLimite => Valor,
        TipoTransferencia.ResgateDeLimite => -Valor,
        _ => 0m,
    };
}

/// <summary>
/// Empréstimo ou dívida, nos dois sentidos (eu devo / me devem), pago em parcelas mensais. Cada parcela é uma transação
/// pendente na conta: a parte do valor emprestado é movimentação interna (não é despesa nem receita) e os juros, quando
/// há, ficam numa parte separada da mesma transação, como despesa (eu devo) ou receita (me devem).
/// </summary>
public class Divida : Entidade
{
    public SentidoDivida Sentido { get; set; } = SentidoDivida.EuDevo;
    public string Descricao { get; set; } = string.Empty;

    /// <summary>Pessoa ou instituição (opcional).</summary>
    public string? Pessoa { get; set; }

    /// <summary>Conta em que as parcelas são pagas ou recebidas (e a entrada/saída inicial, se registrada).</summary>
    public int ContaId { get; set; }
    public Conta? Conta { get; set; }

    /// <summary>Valor emprestado (sem juros).</summary>
    public decimal ValorEmprestado { get; set; }

    /// <summary>Data do empréstimo.</summary>
    public DateOnly Data { get; set; }

    /// <summary>Registrar na conta a entrada (eu devo) ou a saída (me devem) do valor emprestado, na data do empréstimo.</summary>
    public bool RegistrarMovimentoInicial { get; set; } = true;

    public int Parcelas { get; set; } = 1;
    public decimal ValorParcela { get; set; }
    public DateOnly PrimeiroVencimento { get; set; }

    /// <summary>Parcelas pagas antes de a dívida ser cadastrada no aplicativo (não geram lançamento).</summary>
    public int ParcelasPagasAntes { get; set; }

    public string? Observacao { get; set; }

    public decimal TotalAPagar => ValorParcela * Parcelas;
    public decimal Juros => Math.Max(0, TotalAPagar - ValorEmprestado);
    public bool EuDevo => Sentido == SentidoDivida.EuDevo;

    /// <summary>Parte de cada parcela que devolve o valor emprestado; a sobra vai para a primeira parcela.</summary>
    public decimal AmortizacaoDaParcela(int numero)
    {
        var basica = Math.Round(ValorEmprestado / Parcelas, 2, MidpointRounding.ToZero);
        return numero == 1 ? ValorEmprestado - basica * (Parcelas - 1) : basica;
    }

    public DateOnly VencimentoDaParcela(int numero)
    {
        var mes = PrimeiroVencimento.AddMonths(numero - 1);
        // Mantém o dia do primeiro vencimento quando o mês tem (ex.: 31 → 30/28 → 31 de novo).
        var dia = Math.Min(PrimeiroVencimento.Day, DateTime.DaysInMonth(mes.Year, mes.Month));
        return new DateOnly(mes.Year, mes.Month, dia);
    }

    public override string ToString() => Descricao;
}
