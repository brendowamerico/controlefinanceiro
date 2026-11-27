using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;

namespace ControleFinanceiro.Core.Abstracoes;

public sealed record ContaResumo(Conta Conta, decimal Saldo, decimal SaldoPrevisto);

public sealed record FaturaResumo(DateOnly MesReferencia, DateOnly Vencimento, decimal Total, bool Paga)
{
    public string Descricao => MesReferencia.ToString("MMMM 'de' yyyy");
}

public sealed record CartaoResumo(CartaoCredito Cartao, decimal FaturaAtual, DateOnly MesFaturaAtual, decimal LimiteUtilizado)
{
    public decimal LimiteDisponivel => Cartao.Limite - LimiteUtilizado;
    public double PercentualUtilizado => Cartao.Limite <= 0 ? 0 : (double)Math.Min(1m, LimiteUtilizado / Cartao.Limite);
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

    Task AlterarSituacaoAsync(int id, SituacaoTransacao situacao);
    Task ExcluirAsync(int id);
}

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
}

public interface IRelatorioService
{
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
    /// <summary>Lê e interpreta o arquivo (PDF ou OFX) sem gravar nada.</summary>
    Task<ArquivoLido> LerArquivoAsync(string caminho);

    /// <summary>Procura uma conta cadastrada com a mesma agência/número do extrato.</summary>
    Task<Conta?> LocalizarContaAsync(ExtratoImportado extrato);

    /// <summary>Cadastra uma conta a partir do cabeçalho do extrato, com saldo inicial = saldo anterior.</summary>
    Task<Conta> CriarContaDoExtratoAsync(ExtratoImportado extrato, string nome);

    /// <summary>Grava a importação em conferência: categoriza, marca duplicados e procura lançamentos manuais correspondentes.</summary>
    Task<int> CriarImportacaoAsync(ArquivoLido arquivo, string nomeArquivo, int contaId);

    Task<IReadOnlyList<Importacao>> ListarAsync();
    Task<Importacao?> ObterAsync(int id);
    Task<IReadOnlyDictionary<int, Transacao>> ObterCorrespondentesAsync(int importacaoId);

    /// <summary>Grava as decisões do usuário. Itens com <see cref="AcaoItem.Aprovar"/> viram transações conciliadas.</summary>
    Task<ResultadoAprovacao> AplicarDecisoesAsync(int importacaoId, IReadOnlyList<DecisaoItem> decisoes);

    Task<ConferenciaSaldo> ConferirSaldoAsync(int importacaoId);

    /// <summary>Exclui a importação; opcionalmente desfaz as transações geradas por ela.</summary>
    Task ExcluirAsync(int importacaoId, bool desfazerTransacoes);
}
