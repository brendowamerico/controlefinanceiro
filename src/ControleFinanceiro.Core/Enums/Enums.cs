using System.ComponentModel;

namespace ControleFinanceiro.Core.Enums;

public enum TipoConta
{
    [Description("Conta Corrente")] Corrente = 0,
    [Description("Poupança")] Poupanca = 1,
    [Description("Carteira")] Carteira = 2,
    [Description("Investimento")] Investimento = 3,
}

public enum TipoTransacao
{
    [Description("Receita")] Receita = 0,
    [Description("Despesa")] Despesa = 1,
}

public enum SituacaoTransacao
{
    /// <summary>Lançamento previsto/agendado, ainda não confirmado.</summary>
    [Description("Pendente")] Pendente = 0,

    /// <summary>Lançamento confirmado manualmente pelo usuário.</summary>
    [Description("Efetivada")] Efetivada = 1,

    /// <summary>Lançamento conferido e aprovado a partir de um extrato bancário.</summary>
    [Description("Conciliada")] Conciliada = 2,
}

public enum FormatoImportacao
{
    [Description("PDF")] Pdf = 0,
    [Description("OFX")] Ofx = 1,
}

public enum StatusImportacao
{
    [Description("Em conferência")] EmConferencia = 0,
    [Description("Concluída")] Concluida = 1,
    [Description("Cancelada")] Cancelada = 2,
}

public enum StatusItemImportacao
{
    [Description("Pendente")] Pendente = 0,
    [Description("Aprovado")] Aprovado = 1,
    [Description("Ignorado")] Ignorado = 2,
}

/// <summary>Origem de um backup do banco; define também quantos de cada tipo são mantidos.</summary>
public enum TipoBackup
{
    [Description("Automático (diário)")] Diario = 0,
    [Description("Antes de atualização")] AntesDaAtualizacao = 1,
    [Description("Antes de restaurar")] AntesDeRestaurar = 2,
    [Description("Manual")] Manual = 3,
}

/// <summary>De quanto em quanto tempo um lançamento recorrente se repete.</summary>
public enum FrequenciaRecorrencia
{
    [Description("Mensal")] Mensal = 0,
    [Description("Semanal")] Semanal = 1,
    [Description("Quinzenal (14 dias)")] Quinzenal = 2,
    [Description("Bimestral")] Bimestral = 3,
    [Description("Trimestral")] Trimestral = 4,
    [Description("Semestral")] Semestral = 5,
    [Description("Anual")] Anual = 6,
}

/// <summary>Situação de um orçamento no mês.</summary>
public enum NivelOrcamento
{
    /// <summary>Abaixo do ponto de atenção.</summary>
    [Description("Dentro do orçamento")] Ok = 0,

    /// <summary>A partir de 80% gasto, ou o gasto mais os pendentes do mês passam do limite.</summary>
    [Description("Atenção")] Atencao = 1,

    /// <summary>O gasto já passou do limite.</summary>
    [Description("Estourado")] Estourado = 2,
}

/// <summary>O que uma transferência faz: move dinheiro entre contas próprias ou entre uma conta e o cartão.</summary>
public enum TipoTransferencia
{
    /// <summary>Sai de uma conta e entra em outra.</summary>
    [Description("Entre contas")] EntreContas = 0,

    /// <summary>Sai da conta e vira crédito na fatura do cartão: abate o valor a pagar e libera limite.</summary>
    [Description("Pagamento antecipado do cartão")] PagamentoAntecipado = 1,

    /// <summary>Sai da conta e fica como garantia do cartão (limite garantido): o limite total sobe.</summary>
    [Description("Aumento de limite do cartão")] AumentoDeLimite = 2,

    /// <summary>A garantia volta do cartão para a conta: o limite total desce.</summary>
    [Description("Resgate de limite do cartão")] ResgateDeLimite = 3,
}

/// <summary>De que lado está a dívida.</summary>
public enum SentidoDivida
{
    /// <summary>Empréstimo ou dívida que o usuário paga (banco, financiamento, alguém que emprestou).</summary>
    [Description("Eu devo")] EuDevo = 0,

    /// <summary>Dinheiro que o usuário emprestou e vai receber.</summary>
    [Description("Me devem")] MeDevem = 1,
}
