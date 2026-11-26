using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Extratos;

/// <summary>Um lançamento lido de um extrato, antes de ser aprovado pelo usuário.</summary>
public sealed record LancamentoExtrato
{
    public required DateOnly Data { get; init; }

    /// <summary>Texto principal do histórico (ex.: "PIX RECEBIDO").</summary>
    public required string Historico { get; init; }

    /// <summary>Complemento do histórico (ex.: nome do remetente / estabelecimento).</summary>
    public string? Complemento { get; init; }

    public string? Documento { get; init; }

    /// <summary>Valor com sinal: positivo = crédito, negativo = débito.</summary>
    public required decimal Valor { get; init; }

    /// <summary>Saldo após o lançamento, quando o extrato informa.</summary>
    public decimal? Saldo { get; init; }

    /// <summary>Identificador único fornecido pela origem (ex.: FITID do OFX).</summary>
    public string? IdentificadorOrigem { get; init; }

    /// <summary>Texto bruto, exatamente como aparece no extrato.</summary>
    public required string TextoOriginal { get; init; }

    /// <summary>
    /// Descrição exibida no aplicativo: apenas o estabelecimento/favorecido (ex.: "MP*RIBEIROSHAMBU").
    /// Quando o extrato não traz complemento, usa o histórico.
    /// </summary>
    public string Descricao => string.IsNullOrWhiteSpace(Complemento) ? Historico : Complemento;

    /// <summary>
    /// Texto usado para sugerir a categoria: o texto completo do extrato, que inclui o tipo da operação
    /// ("PIX RECEBIDO", "COMPRA CARTAO VISA") — várias palavras-chave dependem dele.
    /// É o mesmo texto guardado em <c>ItemImportacao.DescricaoOriginal</c>, usado depois no aprendizado.
    /// </summary>
    public string TextoCategorizacao => string.IsNullOrWhiteSpace(TextoOriginal) ? Historico : TextoOriginal;

    public string GerarChave() => ChaveLancamento.Gerar(Data, Valor, Documento, IdentificadorOrigem, TextoOriginal);
}

/// <summary>Resultado da leitura de um extrato (PDF ou OFX), independente do formato de origem.</summary>
public sealed class ExtratoImportado
{
    public string? Banco { get; set; }
    public string? Agencia { get; set; }
    public string? NumeroConta { get; set; }
    public string? Titular { get; set; }
    public DateOnly? PeriodoInicio { get; set; }
    public DateOnly? PeriodoFim { get; set; }
    public decimal? SaldoAnterior { get; set; }
    public decimal? SaldoFinal { get; set; }

    /// <summary>Totais declarados no próprio extrato (quando existem), usados na conferência.</summary>
    public decimal? TotalCreditosInformado { get; set; }
    public decimal? TotalDebitosInformado { get; set; }

    public List<LancamentoExtrato> Lancamentos { get; } = new();

    public decimal TotalCreditos => Lancamentos.Where(l => l.Valor > 0).Sum(l => l.Valor);
    public decimal TotalDebitos => Lancamentos.Where(l => l.Valor < 0).Sum(l => l.Valor);

    /// <summary>
    /// Confere a integridade do extrato: saldo anterior + movimentações = saldo final,
    /// saldo linha a linha e totais declarados. Retorna as inconsistências encontradas.
    /// </summary>
    public IReadOnlyList<string> Validar()
    {
        var problemas = new List<string>();

        if (Lancamentos.Count == 0)
            problemas.Add("Nenhum lançamento foi encontrado no arquivo.");

        if (SaldoAnterior is { } anterior)
        {
            var saldo = anterior;
            foreach (var l in Lancamentos)
            {
                saldo += l.Valor;
                if (l.Saldo is { } informado && informado != saldo)
                {
                    problemas.Add($"Saldo divergente em {l.Data:dd/MM/yyyy} ({l.Descricao}): calculado {saldo:C}, extrato {informado:C}.");
                    saldo = informado; // ressincroniza para não propagar o erro
                }
            }

            if (SaldoFinal is { } final && anterior + TotalCreditos + TotalDebitos != final)
                problemas.Add($"Saldo anterior + movimentações ({anterior + TotalCreditos + TotalDebitos:C}) difere do saldo final ({final:C}).");
        }

        if (TotalCreditosInformado is { } tc && tc != TotalCreditos)
            problemas.Add($"Total de créditos lido ({TotalCreditos:C}) difere do total do extrato ({tc:C}).");

        if (TotalDebitosInformado is { } td && td != TotalDebitos)
            problemas.Add($"Total de débitos lido ({TotalDebitos:C}) difere do total do extrato ({td:C}).");

        return problemas;
    }
}
