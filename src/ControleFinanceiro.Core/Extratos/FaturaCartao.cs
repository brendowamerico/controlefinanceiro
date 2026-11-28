using System.Text.RegularExpressions;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Extratos;

/// <summary>Regras de texto comuns às faturas de cartão, independentes do formato (PDF ou OFX).</summary>
public static partial class FaturaCartao
{
    /// <summary>
    /// Separa a parcela do fim da descrição: "LOJA 03/10", "LOJA PARC 03/10", "LOJA - PARCELA 3 DE 10", "LOJA (3/10)".
    /// Só reconhece quando a parcela não passa do total e o total está entre 2 e 99.
    /// </summary>
    public static (string Descricao, int? Parcela, int? Total) SepararParcela(string descricao)
    {
        var texto = descricao.Trim();
        var m = PadraoParcela().Match(texto);
        if (!m.Success) return (texto, null, null);

        var parcela = int.Parse(m.Groups["p"].Value);
        var total = int.Parse(m.Groups["t"].Value);
        if (parcela < 1 || total < 2 || parcela > total) return (texto, null, null);

        var limpa = texto[..m.Index].Trim().TrimEnd('-', '–', '/', '(').Trim();
        return limpa.Length == 0 ? (texto, null, null) : (limpa, parcela, total);
    }

    /// <summary>Pagamento da fatura anterior ("PAGAMENTO RECEBIDO", "PAGTO EFETUADO", "PAGAMENTO DE FATURA").</summary>
    public static bool EhPagamento(string descricao)
    {
        var t = Texto.Normalizar(descricao);
        return PadraoPagamento().IsMatch(t) && !t.Contains("ESTORNO") && !t.Contains("IOF");
    }

    /// <summary>Lançamento que reduz a fatura: estorno, crédito, devolução, reembolso, cashback.</summary>
    public static bool EhCredito(string descricao)
    {
        var t = Texto.Normalizar(descricao);
        return PadraoCredito().IsMatch(t);
    }

    [GeneratedRegex(@"(?:\(|\b)(?:PARC(?:ELA)?\.?\s*)?(?<p>\d{1,2})\s*(?:/|DE)\s*(?<t>\d{1,2})\)?$", RegexOptions.IgnoreCase)]
    private static partial Regex PadraoParcela();

    [GeneratedRegex(@"\b(PAGAMENTO|PAGTO|PGTO)\b")]
    private static partial Regex PadraoPagamento();

    [GeneratedRegex(@"\b(ESTORNO|ESTORNADO|CREDITO|DEVOLUCAO|DEVOLUC|REEMBOLSO|CASHBACK|AJUSTE A CREDITO)\b")]
    private static partial Regex PadraoCredito();
}
