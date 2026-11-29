using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;

namespace ControleFinanceiro.Core.Abstracoes;

public sealed record ContaResumo(Conta Conta, decimal Saldo, decimal SaldoPrevisto);

/// <summary>
/// Fatura do cartão. <see cref="Total"/> é o valor a pagar: <see cref="Compras"/> menos <see cref="Creditos"/>
/// (estornos e pagamentos antecipados já lançados na fatura).
/// </summary>
public sealed record FaturaResumo(DateOnly MesReferencia, DateOnly Vencimento, decimal Total, bool Paga, decimal Compras = 0, decimal Creditos = 0)
{
    public string Descricao => MesReferencia.ToString("MMMM 'de' yyyy");
    public bool TemCreditos => Creditos > 0;
}

/// <param name="LimiteGarantido">Parte do limite que é dinheiro guardado como garantia (aumentos menos resgates de limite).</param>
public sealed record CartaoResumo(CartaoCredito Cartao, decimal FaturaAtual, DateOnly MesFaturaAtual, decimal LimiteUtilizado, decimal LimiteGarantido = 0)
{
    public decimal LimiteDisponivel => Cartao.Limite - LimiteUtilizado;
    public double PercentualUtilizado => Cartao.Limite <= 0 ? 0 : (double)Math.Min(1m, LimiteUtilizado / Cartao.Limite);
    public bool TemLimiteGarantido => LimiteGarantido > 0;
}

public sealed record FiltroTransacoes(
    DateOnly Inicio,
    DateOnly Fim,
    int? ContaId = null,
    int? CartaoId = null,
    int? CategoriaId = null,
    TipoTransacao? Tipo = null,
    SituacaoTransacao? Situacao = null,
    string? Texto = null);

public sealed record ResumoMensal(decimal SaldoContas, decimal Receitas, decimal Despesas, decimal Pendentes, decimal FaturasAbertas)
{
    public decimal Resultado => Receitas - Despesas;
}

public sealed record TotalCategoria(string Categoria, string Cor, decimal Total);

public sealed record TotalMensal(DateOnly Mes, decimal Receitas, decimal Despesas)
{
    public decimal Resultado => Receitas - Despesas;
}

public sealed record SaldoNaData(DateOnly Data, decimal Saldo);

/// <summary>Movimentações internas do período (fora dos totais de receitas/despesas): entradas (ex.: resgates) e saídas (ex.: aplicações).</summary>
public sealed record TotalInterno(decimal Entradas, decimal Saidas)
{
    public bool Existe => Entradas != 0 || Saidas != 0;
}

public interface IContaService
{
    Task<IReadOnlyList<Conta>> ListarAsync(bool somenteAtivas = true);
    Task<IReadOnlyList<ContaResumo>> ListarComSaldoAsync();
    Task<decimal> SaldoAteAsync(int contaId, DateOnly data);
    Task SalvarAsync(Conta conta);
    Task ExcluirAsync(int id);
}

public interface ICategoriaService
{
    /// <summary>Lista as categorias com as subcategorias carregadas (ordenadas por nome).</summary>
    Task<IReadOnlyList<Categoria>> ListarAsync(TipoTransacao? tipo = null);
    Task SalvarAsync(Categoria categoria);
    Task ExcluirAsync(int id);
    Task SalvarSubcategoriaAsync(Subcategoria subcategoria);
    Task ExcluirSubcategoriaAsync(int id);
}

public interface ICartaoService
{
    Task<IReadOnlyList<CartaoCredito>> ListarAsync(bool somenteAtivos = true);
    Task<IReadOnlyList<CartaoResumo>> ListarComResumoAsync();
    Task<IReadOnlyList<FaturaResumo>> ListarFaturasAsync(int cartaoId);
    Task<IReadOnlyList<Transacao>> ListarLancamentosFaturaAsync(int cartaoId, DateOnly mesReferencia);
    Task PagarFaturaAsync(int cartaoId, DateOnly mesReferencia, int contaId, DateOnly dataPagamento);
    Task SalvarAsync(CartaoCredito cartao);
    Task ExcluirAsync(int id);
}

public interface ITransacaoService
{
    Task<IReadOnlyList<Transacao>> ListarAsync(FiltroTransacoes filtro);
    Task<IReadOnlyList<Transacao>> ListarRecentesAsync(int quantidade);

    /// <summary>Salva a transação. Compras no cartão com mais de uma parcela geram uma transação por parcela.</summary>
    Task SalvarAsync(Transacao transacao, int parcelas = 1);

    /// <summary>Altera a situação; numa transação dividida, vale para a principal e todas as partes.</summary>
    Task AlterarSituacaoAsync(int id, SituacaoTransacao situacao);

    /// <summary>Exclui a transação. Excluir uma parte de divisão devolve o valor dela para a transação principal.</summary>
    Task ExcluirAsync(int id);

    /// <summary>A transação principal (primeiro) e as partes, a partir de qualquer uma delas.</summary>
    Task<IReadOnlyList<Transacao>> ListarDivisaoAsync(int transacaoId);

    /// <summary>
    /// Divide a transação em várias categorias. A primeira parte fica na transação principal; as demais viram transações
    /// ligadas a ela. A soma das partes precisa ser igual ao valor total. Uma divisão anterior é substituída.
    /// </summary>
    Task DividirAsync(int transacaoId, IReadOnlyList<ParteDivisao> partes);

    /// <summary>Desfaz a divisão: as partes são removidas e o valor total volta para a transação principal.</summary>
    Task JuntarAsync(int transacaoId);
}

/// <summary>Andamento de um empréstimo/dívida, calculado pelas parcelas lançadas.</summary>
/// <param name="ParcelasPagas">Pagas (ou recebidas) no aplicativo mais as pagas antes do cadastro.</param>
/// <param name="ValorPago">Total já pago (ou recebido), com juros.</param>
/// <param name="SaldoRestante">Total que ainda falta pagar (ou receber), com juros.</param>
/// <param name="Proxima">Próxima parcela pendente, se houver.</param>
public sealed record SituacaoDivida(Divida Divida, int ParcelasPagas, decimal ValorPago, decimal SaldoRestante, Transacao? Proxima)
{
    public double Progresso => Divida.Parcelas == 0 ? 1 : (double)ParcelasPagas / Divida.Parcelas;
    public bool Quitada => Proxima is null;
    public double? TaxaMensal => Util.CalculoEmprestimo.TaxaMensal(Divida.ValorEmprestado, Divida.ValorParcela, Divida.Parcelas);
}

public interface IDividaService
{
    /// <summary>Empréstimos e dívidas com o andamento (em aberto primeiro, por próximo vencimento).</summary>
    Task<IReadOnlyList<SituacaoDivida>> ListarAsync();

    Task<Divida?> ObterAsync(int id);

    /// <summary>
    /// Cria ou altera. Lança as parcelas que faltam como pendentes na conta (e o movimento inicial, se pedido);
    /// numa alteração, refaz só as parcelas ainda pendentes — as pagas ficam como estão.
    /// </summary>
    Task SalvarAsync(Divida divida);

    /// <summary>Exclui a dívida e as parcelas pendentes; as já pagas continuam no histórico (sem o vínculo).</summary>
    Task ExcluirAsync(int id);

    /// <summary>Marca a próxima parcela pendente como paga (ou recebida) na data informada.</summary>
    Task PagarProximaAsync(int id, DateOnly data);
}

public enum TipoLembrete { ContaAVencer, ContaAtrasada, FaturaVencendo, FaturaFechando, Orcamento, ImportarExtrato, Cobranca }

/// <summary>
/// Um aviso para o usuário. <see cref="Chave"/> identifica o aviso para não repetir a notificação: muda quando a situação
/// muda (ex.: "vence em 3 dias" → "vence hoje" → "atrasada", que repete uma vez por dia).
/// </summary>
public sealed record Lembrete(TipoLembrete Tipo, string Chave, string Titulo, string Mensagem, bool Urgente = false);

/// <summary>O que entra nos lembretes; vem das configurações da tela Lembretes.</summary>
public sealed record OpcoesLembretes(
    int DiasAntesDoVencimento = 3,
    bool FaturaFechando = true,
    bool Orcamentos = true,
    bool ImportarExtrato = true,
    int DiaParaImportar = 5);

public interface ILembreteService
{
    /// <summary>Os lembretes de hoje: contas e faturas a vencer ou atrasadas, fatura fechando, orçamentos e extratos a importar.</summary>
    Task<IReadOnlyList<Lembrete>> CalcularAsync(OpcoesLembretes opcoes);
}

public interface ITransferenciaService
{
    Task<Transferencia?> ObterAsync(int id);

    /// <summary>A transferência de que a transação faz parte (saída ou entrada), ou nulo.</summary>
    Task<Transferencia?> ObterPorTransacaoAsync(int transacaoId);

    /// <summary>
    /// Cria ou altera a transferência e suas transações de saída/entrada (alteradas no lugar, preservando conciliação com extrato).
    /// No aumento/resgate de limite, ajusta o limite total do cartão (desfazendo antes o efeito anterior, numa alteração).
    /// </summary>
    Task SalvarAsync(Transferencia transferencia);

    /// <summary>Exclui a transferência e suas transações; no aumento/resgate de limite, o limite do cartão volta ao que era.</summary>
    Task ExcluirAsync(int id);

    /// <summary>Saldo em garantia de cada cartão (aumentos menos resgates de limite até a data).</summary>
    Task<IReadOnlyDictionary<int, decimal>> LimiteGarantidoAsync(DateOnly? ate = null);
}

public sealed record ParteDivisao(int? CategoriaId, int? SubcategoriaId, decimal Valor, string? Descricao = null);

public interface IRecorrenciaService
{
    /// <summary>Lista as recorrências com categoria, conta e cartão carregados (ativas primeiro).</summary>
    Task<IReadOnlyList<Recorrencia>> ListarAsync();

    /// <summary>
    /// Salva e gera os lançamentos. Na edição, os lançamentos pendentes de hoje em diante são refeitos
    /// com os novos dados; os já confirmados e os anteriores a hoje ficam como estão.
    /// </summary>
    Task SalvarAsync(Recorrencia recorrencia);

    /// <summary>Exclui a recorrência e os seus lançamentos pendentes de hoje em diante; o histórico é mantido.</summary>
    Task ExcluirAsync(int id);

    /// <summary>Gera os lançamentos que entraram no horizonte desde a última vez. Retorna quantos foram criados.</summary>
    Task<int> GerarAsync();

    /// <summary>
    /// Procura no histórico dos últimos meses cobranças que se repetem uma vez por mês (assinaturas, contas fixas)
    /// e ainda não são lançamentos recorrentes.
    /// </summary>
    Task<IReadOnlyList<SugestaoRecorrencia>> SugerirAsync();
}

/// <summary>Lançamento que aparece todo mês no histórico e poderia virar recorrente.</summary>
public sealed record SugestaoRecorrencia(
    string Descricao, decimal Valor, bool ValorVariavel, TipoTransacao Tipo,
    int? ContaId, int? CartaoCreditoId, int? CategoriaId, int? SubcategoriaId,
    DateOnly ProximaData, int Meses, string Origem);

/// <summary>Acompanhamento de um orçamento no mês: o já gasto e o ainda pendente (previsto) frente ao limite.</summary>
public sealed record SituacaoOrcamento(Orcamento Orcamento, string Cor, decimal Gasto, decimal Previsto)
{
    /// <summary>Fração do limite a partir da qual o orçamento pede atenção.</summary>
    public const decimal PontoDeAtencao = 0.8m;

    public string Nome => Orcamento.Nome;
    public decimal Limite => Orcamento.ValorMensal;
    public decimal Restante => Limite - Gasto;
    public decimal Excedente => Math.Max(0, Gasto - Limite);
    public double Percentual => Limite <= 0 ? 0 : (double)(Gasto / Limite);
    public double PercentualComPrevisto => Limite <= 0 ? 0 : (double)((Gasto + Previsto) / Limite);

    public NivelOrcamento Nivel =>
        Gasto > Limite ? NivelOrcamento.Estourado
        : Gasto >= Limite * PontoDeAtencao || Gasto + Previsto > Limite ? NivelOrcamento.Atencao
        : NivelOrcamento.Ok;
}

public interface IOrcamentoService
{
    /// <summary>Orçamentos com o gasto do mês (pela data da compra), ordenados por categoria; a categoria antes das suas subcategorias.</summary>
    Task<IReadOnlyList<SituacaoOrcamento>> AcompanharAsync(DateOnly mes);

    /// <summary>Média mensal de despesas realizadas nos <paramref name="meses"/> meses completos anteriores a <paramref name="mes"/>.</summary>
    Task<decimal> MediaMensalAsync(int categoriaId, int? subcategoriaId, DateOnly mes, int meses = 3);

    Task SalvarAsync(Orcamento orcamento);
    Task ExcluirAsync(int id);
}

/// <summary>Andamento de uma meta: quanto já foi guardado, quanto falta e quanto guardar por mês até a data alvo.</summary>
public sealed record SituacaoMeta(Meta Meta, decimal ValorAtual, DateOnly Hoje)
{
    public decimal Falta => Math.Max(0, Meta.ValorAlvo - ValorAtual);
    public bool Concluida => ValorAtual >= Meta.ValorAlvo;
    public double Percentual => Meta.ValorAlvo <= 0 ? 0 : Math.Clamp((double)(ValorAtual / Meta.ValorAlvo), 0, 1);
    public bool Atrasada => !Concluida && Meta.DataAlvo is { } alvo && alvo < Hoje;

    /// <summary>Meses até a data alvo, contando o atual (mínimo 1); nulo sem data alvo.</summary>
    public int? MesesRestantes => Meta.DataAlvo is { } alvo
        ? Math.Max(1, (alvo.Year - Hoje.Year) * 12 + alvo.Month - Hoje.Month + (alvo.Day >= Hoje.Day ? 1 : 0))
        : null;

    /// <summary>Quanto guardar por mês para chegar no valor até a data alvo.</summary>
    public decimal? PorMes => MesesRestantes is { } meses && !Concluida ? Math.Round(Falta / meses, 2) : null;
}

public interface IMetaService
{
    Task<IReadOnlyList<SituacaoMeta>> ListarAsync();
    Task SalvarAsync(Meta meta);
    Task ExcluirAsync(int id);
}

public interface IRegraService
{
    Task<IReadOnlyList<Regra>> ListarAsync();
    Task SalvarAsync(Regra regra);
    Task ExcluirAsync(int id);

    /// <summary>Quantas transações já lançadas a regra alteraria.</summary>
    Task<int> ContarCorrespondentesAsync(int regraId);

    /// <summary>Aplica a regra às transações já lançadas (categoria e/ou descrição). Retorna quantas mudaram.</summary>
    Task<int> AplicarAsync(int regraId);
}

/// <summary>Saldo previsto (soma das contas ativas) no fim de um mês, com as entradas e saídas previstas no mês.</summary>
public sealed record PontoPrevisao(DateOnly Mes, decimal Saldo, decimal Entradas, decimal Saidas);

/// <summary>Movimento futuro considerado na previsão (valor com sinal).</summary>
public sealed record EventoPrevisto(DateOnly Data, string Descricao, decimal Valor);

/// <summary>
/// Previsão do saldo das contas: parte do saldo atual e soma os lançamentos pendentes, as próximas ocorrências dos
/// recorrentes e o pagamento das faturas em aberto (inclusive parcelas futuras) no vencimento.
/// </summary>
public sealed record PrevisaoSaldo(decimal SaldoAtual, IReadOnlyList<PontoPrevisao> Meses, IReadOnlyList<EventoPrevisto> Eventos,
    DateOnly MenorSaldoData, decimal MenorSaldo)
{
    /// <summary>Primeiro dia em que o saldo previsto fica negativo (nulo se não fica).</summary>
    public DateOnly? PrimeiroNegativo { get; init; }
}

/// <summary>Conta a pagar (ou a receber) nos próximos dias: lançamento pendente ou fatura de cartão em aberto.</summary>
public sealed record ContaAVencer(string Descricao, DateOnly Vencimento, decimal Valor, string Origem,
    int? TransacaoId = null, int? CartaoId = null, DateOnly? MesFatura = null)
{
    public bool EhFatura => CartaoId is not null;
    public bool EhReceita => Valor > 0;
    public int DiasParaVencer(DateOnly hoje) => Vencimento.DayNumber - hoje.DayNumber;
}

/// <summary>Patrimônio no fim do mês: saldo das contas menos o que se deve nos cartões.</summary>
public sealed record PatrimonioNaData(DateOnly Data, decimal Contas, decimal Dividas)
{
    public decimal Patrimonio => Contas - Dividas;
}

/// <summary>Total de despesas de uma etiqueta no período.</summary>
public sealed record TotalEtiqueta(string Etiqueta, decimal Total, int Quantidade);

/// <summary>Linha do relatório exportável: total por mês, tipo, categoria e subcategoria.</summary>
public sealed record LinhaRelatorio(DateOnly Mes, TipoTransacao Tipo, string Categoria, string? Subcategoria, decimal Total, int Quantidade);

public interface IRelatorioService
{
    /// <summary>Previsão de saldo do mês atual até <paramref name="meses"/> meses à frente (o atual conta como o primeiro).</summary>
    Task<PrevisaoSaldo> PrevisaoSaldoAsync(int meses);

    /// <summary>Pendentes em conta e faturas em aberto que vencem até <paramref name="dias"/> dias à frente, incluindo as atrasadas.</summary>
    Task<IReadOnlyList<ContaAVencer>> ContasAVencerAsync(int dias = 7);

    Task<IReadOnlyList<PatrimonioNaData>> EvolucaoPatrimonioAsync(DateOnly mesFinal, int meses);
    Task<IReadOnlyList<TotalEtiqueta>> DespesasPorEtiquetaAsync(DateOnly inicio, DateOnly fim);
    Task<IReadOnlyList<LinhaRelatorio>> RelatorioPorCategoriaAsync(DateOnly inicio, DateOnly fim);

    Task<ResumoMensal> ResumoDoMesAsync(DateOnly mes);
    Task<IReadOnlyList<TotalCategoria>> DespesasPorCategoriaAsync(DateOnly inicio, DateOnly fim);
    Task<IReadOnlyList<TotalCategoria>> ReceitasPorCategoriaAsync(DateOnly inicio, DateOnly fim);
    Task<IReadOnlyList<TotalMensal>> EvolucaoMensalAsync(DateOnly mesFinal, int meses);
    Task<IReadOnlyList<SaldoNaData>> EvolucaoSaldoAsync(DateOnly mesFinal, int meses);

    /// <summary>Totais das movimentações internas, que os demais relatórios deixam de fora.</summary>
    Task<TotalInterno> MovimentacoesInternasAsync(DateOnly inicio, DateOnly fim);
}

public sealed record ArquivoLido(ExtratoImportado Extrato, FormatoImportacao Formato, string Layout, IReadOnlyList<string> Inconsistencias);

/// <summary>
/// Ação sobre um item da conferência. <see cref="Manter"/> grava as edições sem mudar a situação de um item aprovado;
/// <see cref="Reabrir"/> devolve o item para pendente — se já estava aprovado, desfaz a transação gerada.
/// <see cref="Ignorar"/> sobre um item aprovado também desfaz a transação.
/// </summary>
public enum AcaoItem { Manter, Aprovar, Ignorar, Reabrir }

public sealed record DecisaoItem(int ItemId, AcaoItem Acao, int? CategoriaId, string Descricao, int? SubcategoriaId = null);

public sealed record ResultadoAprovacao(int Criadas, int Conciliadas, int Ignoradas, bool ImportacaoConcluida, int Reabertas = 0);

public sealed record ConferenciaSaldo(decimal SaldoSistema, decimal? SaldoExtrato)
{
    public decimal? Diferenca => SaldoExtrato is { } extrato ? SaldoSistema - extrato : null;
    public bool Confere => Diferenca == 0;
}

public interface IImportacaoService
{
    /// <summary>
    /// Lê e interpreta o arquivo (PDF ou OFX) sem gravar nada. PDF com senha sem a senha certa gera
    /// <see cref="PdfProtegidoException"/>; a senha não é guardada.
    /// </summary>
    Task<ArquivoLido> LerArquivoAsync(string caminho, string? senha = null);

    /// <summary>Procura uma conta cadastrada com a mesma agência/número do extrato.</summary>
    Task<Conta?> LocalizarContaAsync(ExtratoImportado extrato);

    /// <summary>Cadastra uma conta a partir do cabeçalho do extrato, com saldo inicial = saldo anterior.</summary>
    Task<Conta> CriarContaDoExtratoAsync(ExtratoImportado extrato, string nome);

    /// <summary>Grava a importação em conferência: categoriza, marca duplicados e procura lançamentos manuais correspondentes.</summary>
    Task<int> CriarImportacaoAsync(ArquivoLido arquivo, string nomeArquivo, int contaId);

    /// <summary>Procura o cartão cadastrado com o mesmo final (últimos 4 dígitos) da fatura.</summary>
    Task<CartaoCredito?> LocalizarCartaoAsync(ExtratoImportado fatura);

    /// <summary>Cadastra um cartão a partir da fatura: final, vencimento e fechamento estimado (7 dias antes do vencimento).</summary>
    Task<CartaoCredito> CriarCartaoDaFaturaAsync(ExtratoImportado fatura, string nome);

    /// <summary>
    /// Grava a fatura do cartão em conferência: categoriza, marca duplicados, deixa os pagamentos da fatura anterior ignorados
    /// e procura as compras já lançadas no cartão (à mão, por recorrência ou como parcela futura de outra fatura).
    /// </summary>
    Task<int> CriarImportacaoFaturaAsync(ArquivoLido arquivo, string nomeArquivo, int cartaoId, DateOnly mesFatura);

    Task<IReadOnlyList<Importacao>> ListarAsync();
    Task<Importacao?> ObterAsync(int id);
    Task<IReadOnlyDictionary<int, Transacao>> ObterCorrespondentesAsync(int importacaoId);

    /// <summary>Grava as decisões do usuário. Itens com <see cref="AcaoItem.Aprovar"/> viram transações conciliadas.</summary>
    Task<ResultadoAprovacao> AplicarDecisoesAsync(int importacaoId, IReadOnlyList<DecisaoItem> decisoes);

    Task<ConferenciaSaldo> ConferirSaldoAsync(int importacaoId);

    /// <summary>Exclui a importação; opcionalmente desfaz as transações geradas por ela.</summary>
    Task ExcluirAsync(int importacaoId, bool desfazerTransacoes);
}
