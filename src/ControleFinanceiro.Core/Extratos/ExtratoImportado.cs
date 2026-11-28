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

    /// <summary>Fatura de cartão: parcela de uma compra parcelada (ex.: 3 de 10).</summary>
    public int? Parcela { get; init; }
    public int? TotalParcelas { get; init; }

    /// <summary>Fatura de cartão: pagamento da fatura anterior (não é compra nem estorno).</summary>
    public bool EhPagamentoFatura { get; init; }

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

    // ---------- Fatura de cartão ----------

    /// <summary>O arquivo é a fatura de um cartão de crédito (os lançamentos vão para o cartão, não para uma conta).</summary>
    public bool EhFaturaCartao { get; set; }

    /// <summary>Últimos 4 dígitos do cartão, quando a fatura informa.</summary>
    public string? FinalCartao { get; set; }

    public DateOnly? Vencimento { get; set; }

    /// <summary>Total a pagar informado na fatura.</summary>
    public decimal? TotalFatura { get; set; }

    public List<LancamentoExtrato> Lancamentos { get; } = new();

    public decimal TotalCreditos => Lancamentos.Where(l => l.Valor > 0).Sum(l => l.Valor);
    public decimal TotalDebitos => Lancamentos.Where(l => l.Valor < 0).Sum(l => l.Valor);

    /// <summary>Fatura: compras e encargos (positivo).</summary>
    public decimal TotalCompras => -Lancamentos.Where(l => l.Valor < 0 && !l.EhPagamentoFatura).Sum(l => l.Valor);

    /// <summary>Fatura: estornos e créditos, sem os pagamentos (positivo).</summary>
    public decimal TotalEstornos => Lancamentos.Where(l => l.Valor > 0 && !l.EhPagamentoFatura).Sum(l => l.Valor);

    /// <summary>Fatura: pagamentos da fatura anterior (positivo).</summary>
    public decimal TotalPagamentos => Lancamentos.Where(l => l.EhPagamentoFatura).Sum(l => Math.Abs(l.Valor));

    public int QuantidadePagamentos => Lancamentos.Count(l => l.EhPagamentoFatura);

    /// <summary>
    /// Mês da fatura sugerido para o cartão: o mês do vencimento informado ou, sem ele, a fatura em que a compra
    /// mais recente (à vista) cairia pelo dia de fechamento do cartão.
    /// </summary>
    public DateOnly SugerirMesFatura(Entities.CartaoCredito cartao)
    {
        if (Vencimento is { } vencimento) return new DateOnly(vencimento.Year, vencimento.Month, 1);

        var compras = Lancamentos.Where(l => !l.EhPagamentoFatura && l.Parcela is null).ToList();
        var referencia = compras.Count > 0 ? compras.Max(l => l.Data) : PeriodoFim ?? Lancamentos.Select(l => l.Data).DefaultIfEmpty(DateOnly.FromDateTime(DateTime.Today)).Max();
        return cartao.CalcularMesFatura(referencia);
    }

    /// <summary>
    /// Confere a integridade do extrato: saldo anterior + movimentações = saldo final,
    /// saldo linha a linha e totais declarados. Retorna as inconsistências encontradas.
    /// Na fatura de cartão, compara a soma dos lançamentos com o total a pagar informado.
    /// </summary>
    public IReadOnlyList<string> Validar()
    {
        var problemas = new List<string>();

        if (Lancamentos.Count == 0)
            problemas.Add("Nenhum lançamento foi encontrado no arquivo.");

        if (EhFaturaCartao)
        {
            if (TotalFatura is { } total && Lancamentos.Count > 0 && TotalCompras - TotalEstornos != total)
                problemas.Add($"Compras menos estornos ({TotalCompras - TotalEstornos:C}) diferem do total da fatura ({total:C}). " +
                              "Pode ser saldo da fatura anterior, encargos ou algum lançamento que não foi lido; confira antes de aprovar.");
            return problemas;
        }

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
