using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Extratos.Ofx;

/// <summary>
/// Leitor de arquivos OFX 1.x (SGML, tags sem fechamento) e 2.x (XML).
/// Trabalha por expressões regulares para tolerar as variações comuns nos bancos brasileiros.
/// </summary>
public static partial class OfxParser
{
    public static ExtratoImportado Ler(byte[] conteudo) => Ler(Decodificar(conteudo));

    public static ExtratoImportado Ler(string conteudo)
    {
        var extrato = new ExtratoImportado
        {
            Banco = Tag(conteudo, "ORG") ?? Tag(conteudo, "BANKID"),
            Agencia = Tag(conteudo, "BRANCHID"),
            NumeroConta = Tag(conteudo, "ACCTID"),
            PeriodoInicio = LerData(Tag(conteudo, "DTSTART")),
            PeriodoFim = LerData(Tag(conteudo, "DTEND")),
        };

        foreach (Match bloco in BlocoTransacao().Matches(conteudo))
        {
            var trn = bloco.Groups[1].Value;
            var data = LerData(Tag(trn, "DTPOSTED"));
            if (data is null || !TryLerDecimal(Tag(trn, "TRNAMT"), out var valor)) continue;

            var memo = Tag(trn, "MEMO");
            var nome = Tag(trn, "NAME");
            var historico = !string.IsNullOrWhiteSpace(memo) ? memo! : nome ?? Tag(trn, "TRNTYPE") ?? "Lançamento";
            var complemento = !string.IsNullOrWhiteSpace(memo) && !string.IsNullOrWhiteSpace(nome) && !Texto.Normalizar(memo).Contains(Texto.Normalizar(nome))
                ? nome
                : null;

            extrato.Lancamentos.Add(new LancamentoExtrato
            {
                Data = data.Value,
                Historico = historico.Trim(),
                Complemento = complemento?.Trim(),
                Documento = Tag(trn, "CHECKNUM") ?? Tag(trn, "REFNUM"),
                IdentificadorOrigem = Tag(trn, "FITID"),
                Valor = valor,
                TextoOriginal = string.Join(" / ", new[] { memo, nome }.Where(t => !string.IsNullOrWhiteSpace(t))),
            });
        }

        // OFX traz o saldo final (LEDGERBAL); o anterior é deduzido das movimentações.
        var saldoFinal = SaldoFinal().Match(conteudo);
        if (saldoFinal.Success && TryLerDecimal(Tag(saldoFinal.Value, "BALAMT"), out var balamt))
        {
            extrato.SaldoFinal = balamt;
            extrato.SaldoAnterior = balamt - extrato.Lancamentos.Sum(l => l.Valor);
        }

        extrato.Lancamentos.Sort((a, b) => a.Data.CompareTo(b.Data));
        extrato.PeriodoInicio ??= extrato.Lancamentos.FirstOrDefault()?.Data;
        extrato.PeriodoFim ??= extrato.Lancamentos.LastOrDefault()?.Data;
        return extrato;
    }

    private static string Decodificar(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var cabecalho = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 600)).ToUpperInvariant();
        var utf8 = cabecalho.Contains("UTF-8") || cabecalho.Contains("CHARSET:UTF") ||
                   (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        return utf8 ? Encoding.UTF8.GetString(bytes) : Encoding.GetEncoding(1252).GetString(bytes);
    }

    /// <summary>Valor de uma tag OFX, com ou sem tag de fechamento.</summary>
    private static string? Tag(string texto, string nome)
    {
        var m = Regex.Match(texto, $@"<{nome}>\s*([^<\r\n]*)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var valor = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
        return valor.Length == 0 ? null : valor;
    }

    private static DateOnly? LerData(string? valor)
    {
        if (valor is null || valor.Length < 8) return null;
        return DateOnly.TryParseExact(valor[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
            ? data
            : null;
    }

    private static bool TryLerDecimal(string? valor, out decimal resultado)
    {
        resultado = 0;
        if (string.IsNullOrWhiteSpace(valor)) return false;
        var normalizado = valor.Trim().Replace(" ", string.Empty);

        // Alguns bancos exportam com vírgula decimal ("-12,50").
        if (normalizado.Contains(',') && !normalizado.Contains('.'))
            normalizado = normalizado.Replace(',', '.');

        return decimal.TryParse(normalizado, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out resultado);
    }

    [GeneratedRegex(@"<STMTTRN>(.*?)(?=</STMTTRN>|<STMTTRN>|</BANKTRANLIST>)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex BlocoTransacao();

    [GeneratedRegex(@"<LEDGERBAL>.*?(?=</LEDGERBAL>|<AVAILBAL>|</STMTRS>|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex SaldoFinal();
}
