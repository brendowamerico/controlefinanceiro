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

        // Fatura de cartão: o OFX usa CREDITCARDMSGSRSV1/CCSTMTRS em vez do extrato bancário (STMTRS).
        extrato.EhFaturaCartao = Regex.IsMatch(conteudo, @"<(CCSTMTRS|CCACCTFROM|CREDITCARDMSGSRSV1)>", RegexOptions.IgnoreCase);
        if (extrato.EhFaturaCartao)
        {
            var digitos = new string((extrato.NumeroConta ?? string.Empty).Where(char.IsDigit).ToArray());
            extrato.FinalCartao = digitos.Length >= 4 ? digitos[^4..] : null;
        }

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
            var textoOriginal = string.Join(" / ", new[] { memo, nome }.Where(t => !string.IsNullOrWhiteSpace(t)));

            if (extrato.EhFaturaCartao)
            {
                // Na fatura a descrição é o estabelecimento: vira o complemento (termo aprendido pela categoria), sem a parcela.
                var (descricao, parcela, total) = FaturaCartao.SepararParcela(complemento ?? historico);
                extrato.Lancamentos.Add(new LancamentoExtrato
                {
                    Data = data.Value,
                    Historico = descricao,
                    Complemento = descricao,
                    Documento = Tag(trn, "CHECKNUM") ?? Tag(trn, "REFNUM"),
                    IdentificadorOrigem = Tag(trn, "FITID"),
                    Valor = valor,
                    TextoOriginal = textoOriginal,
                    Parcela = parcela,
                    TotalParcelas = total,
                    EhPagamentoFatura = valor > 0 && (FaturaCartao.EhPagamento(textoOriginal) ||
                                                      string.Equals(Tag(trn, "TRNTYPE"), "PAYMENT", StringComparison.OrdinalIgnoreCase)),
                });
                continue;
            }

            extrato.Lancamentos.Add(new LancamentoExtrato
            {
                Data = data.Value,
                Historico = historico.Trim(),
                Complemento = complemento?.Trim(),
                Documento = Tag(trn, "CHECKNUM") ?? Tag(trn, "REFNUM"),
                IdentificadorOrigem = Tag(trn, "FITID"),
                Valor = valor,
                TextoOriginal = textoOriginal,
            });
        }

        // O padrão é compra negativa; alguns bancos exportam a fatura com as compras positivas. Sem contar pagamentos,
        // se a maioria é positiva, inverte os sinais (assim compra é despesa e estorno é crédito).
        if (extrato.EhFaturaCartao)
        {
            var semPagamentos = extrato.Lancamentos.Where(l => !FaturaCartao.EhPagamento(l.TextoOriginal)).ToList();
            if (semPagamentos.Count(l => l.Valor > 0) > semPagamentos.Count(l => l.Valor < 0))
            {
                var invertidos = extrato.Lancamentos.Select(l => l with
                {
                    Valor = -l.Valor,
                    EhPagamentoFatura = -l.Valor > 0 && FaturaCartao.EhPagamento(l.TextoOriginal),
                }).ToList();
                extrato.Lancamentos.Clear();
                extrato.Lancamentos.AddRange(invertidos);
            }
        }

        // OFX traz o saldo final (LEDGERBAL); o anterior é deduzido das movimentações.
        // Na fatura de cartão o saldo é o que se deve (negativo): vira o total da fatura.
        var saldoFinal = SaldoFinal().Match(conteudo);
        if (saldoFinal.Success && TryLerDecimal(Tag(saldoFinal.Value, "BALAMT"), out var balamt))
        {
            if (extrato.EhFaturaCartao)
            {
                // O sinal do saldo varia entre bancos (negativo = devido é o padrão); o total a pagar é o valor absoluto.
                extrato.TotalFatura = balamt == 0 ? null : Math.Abs(balamt);
            }
            else
            {
                extrato.SaldoFinal = balamt;
                extrato.SaldoAnterior = balamt - extrato.Lancamentos.Sum(l => l.Valor);
            }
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
