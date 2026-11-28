using System.Globalization;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Extratos.Pdf;

/// <summary>
/// Leitura genérica de fatura de cartão de crédito em PDF, para bancos sem layout próprio.
/// Cada lançamento é "data → descrição → valor" na mesma linha ("15/03 LOJA EXEMPLO 03/10 123,45" ou "15 MAR LOJA 123,45");
/// como a linha é percorrida em segmentos, faturas com duas colunas de lançamentos também são lidas.
/// Do cabeçalho vêm o vencimento (que define o ano das datas sem ano e o mês da fatura), o total a pagar e o final do cartão.
/// A conferência mostra tudo antes de gravar, e a soma é comparada com o total da fatura.
/// </summary>
public sealed partial class LayoutFaturaCartaoPdf : ILayoutExtratoPdf
{
    private static readonly string[] Meses = ["JAN", "FEV", "MAR", "ABR", "MAI", "JUN", "JUL", "AGO", "SET", "OUT", "NOV", "DEZ"];

    /// <summary>Linhas de resumo que têm data e valor, mas não são lançamentos.</summary>
    private static readonly string[] TermosDeResumo =
    [
        "TOTAL", "SALDO", "LIMITE", "VENCIMENTO", "MINIMO", "FECHAMENTO", "MELHOR DIA", "MELHOR DATA",
        "PROXIMA FATURA", "PROXIMAS FATURAS", "FATURA ANTERIOR", "PERIODO", "EMISSAO",
    ];

    private static readonly (string Termo, string Nome)[] Bancos =
    [
        ("NUBANK", "Nubank"), ("NU PAGAMENTOS", "Nubank"), ("PAGBANK", "PagBank"), ("PAGSEGURO", "PagBank"),
        ("ITAU", "Itaú"), ("BRADESCO", "Bradesco"), ("SANTANDER", "Santander"), ("BANCO INTER", "Inter"),
        ("C6 BANK", "C6 Bank"), ("CAIXA", "Caixa"), ("BANCO DO BRASIL", "Banco do Brasil"), ("OUROCARD", "Banco do Brasil"),
        ("MERCADO PAGO", "Mercado Pago"), ("PICPAY", "PicPay"), ("BTG", "BTG Pactual"), ("XP ", "XP"),
        ("SICOOB", "Sicoob"), ("SICREDI", "Sicredi"), ("NEON", "Neon"), ("WILL BANK", "Will Bank"), ("NEXT", "next"),
    ];

    public string Nome => "Fatura de cartão (leitura genérica)";

    public bool Reconhece(DocumentoPdf documento)
    {
        if (documento.Paginas.Count == 0) return false;
        var texto = Texto.Normalizar(documento.TextoCompleto);
        return texto.Contains("FATURA")
               && texto.Contains("VENCIMENTO")
               && (texto.Contains("CARTAO") || texto.Contains("LIMITE"))
               && !texto.Contains("EXTRATO DE CONTA");
    }

    public ExtratoImportado Interpretar(DocumentoPdf documento) => Interpretar(documento, DateOnly.FromDateTime(DateTime.Today));

    /// <param name="hoje">Referência para o ano das datas quando a fatura não informa o vencimento.</param>
    public ExtratoImportado Interpretar(DocumentoPdf documento, DateOnly hoje)
    {
        var texto = Texto.Normalizar(documento.TextoCompleto);
        var extrato = new ExtratoImportado
        {
            EhFaturaCartao = true,
            Banco = Bancos.FirstOrDefault(b => texto.Contains(b.Termo)).Nome,
            // Primeiro "rótulo: valor" na mesma linha; senão, o valor logo abaixo do rótulo (cabeçalho em colunas).
            Vencimento = LerVencimento(texto) ?? LerData(ValorAbaixoDoRotulo(documento, RotulosVencimento, PadraoDataCompleta())),
            TotalFatura = LerTotal(texto) ?? LerValor(ValorAbaixoDoRotulo(documento, RotulosTotal, PadraoValorIsolado())),
            FinalCartao = LerFinal(texto),
        };
        extrato.NumeroConta = extrato.FinalCartao;

        var referencia = extrato.Vencimento ?? hoje;
        var ocorrencias = new Dictionary<string, int>();

        foreach (var pagina in documento.Paginas)
        foreach (var linha in LinhaPdf.Agrupar(pagina.Palavras))
        foreach (var (data, descricao, valor, negativo) in Segmentar(linha.Palavras.Select(p => p.Texto).ToList(), referencia))
        {
            var normalizada = Texto.Normalizar(descricao);
            if (normalizada.Length < 2 || TermosDeResumo.Any(normalizada.Contains)) continue;

            var pagamento = FaturaCartao.EhPagamento(descricao);
            var credito = negativo || pagamento || FaturaCartao.EhCredito(descricao);
            var (limpa, parcela, total) = FaturaCartao.SepararParcela(descricao);
            var valorComSinal = credito ? valor : -valor;

            // O mesmo texto, valor e data duas vezes na fatura são duas compras: a ocorrência entra na chave.
            var assinatura = $"{data:yyyyMMdd}|{valorComSinal}|{normalizada}";
            var ocorrencia = ocorrencias[assinatura] = ocorrencias.GetValueOrDefault(assinatura) + 1;

            extrato.Lancamentos.Add(new LancamentoExtrato
            {
                Data = data,
                Historico = limpa,
                Complemento = limpa,
                Valor = valorComSinal,
                TextoOriginal = descricao,
                IdentificadorOrigem = ocorrencia > 1 ? ocorrencia.ToString(CultureInfo.InvariantCulture) : null,
                Parcela = parcela,
                TotalParcelas = total,
                EhPagamentoFatura = pagamento,
            });
        }

        extrato.Lancamentos.Sort((a, b) => a.Data.CompareTo(b.Data));
        extrato.PeriodoInicio = extrato.Lancamentos.FirstOrDefault()?.Data;
        extrato.PeriodoFim = extrato.Lancamentos.LastOrDefault()?.Data;
        return extrato;
    }

    /// <summary>
    /// Percorre as palavras de uma linha e devolve cada "data, descrição, valor" encontrado. A descrição vai até o
    /// primeiro valor em reais (um valor em moeda estrangeira, precedido de USD/US$/EUR, fica na descrição).
    /// </summary>
    private static IEnumerable<(DateOnly Data, string Descricao, decimal Valor, bool Negativo)> Segmentar(IReadOnlyList<string> palavras, DateOnly referencia)
    {
        var i = 0;
        while (i < palavras.Count)
        {
            if (!TentarLerData(palavras, i, referencia, out var data, out var usadas))
            {
                i++;
                continue;
            }

            var descricao = new List<string>();
            var menosPendente = false;
            var moedaEstrangeira = false;
            decimal? valor = null;
            var negativo = false;
            var j = i + usadas;

            for (; j < palavras.Count; j++)
            {
                var p = palavras[j];
                if (TentarLerValor(p, out var lido, out var sinalNoValor))
                {
                    if (moedaEstrangeira)
                    {
                        descricao.Add(p);
                        moedaEstrangeira = false;
                        continue;
                    }

                    valor = lido;
                    negativo = sinalNoValor || menosPendente;
                    if (j + 1 < palavras.Count && palavras[j + 1] is "-" or "−")
                    {
                        negativo = true;
                        j++;
                    }

                    break;
                }

                if (p is "R$") continue;
                if (p is "-" or "−" or "–")
                {
                    menosPendente = true;
                    continue;
                }

                if (menosPendente) descricao.Add("-");
                menosPendente = false;
                if (p.ToUpperInvariant() is "USD" or "US$" or "EUR" or "€" or "U$") moedaEstrangeira = true;
                descricao.Add(p);
            }

            if (valor is null) yield break; // não há mais valores nesta linha
            if (valor.Value != 0 && descricao.Count > 0)
                yield return (data, string.Join(' ', descricao).Trim(), valor.Value, negativo);

            i = j + 1;
        }
    }

    /// <summary>"15/03", "15/03/2026", "15/03/26", "15/mar" ou "15 MAR". Sem ano, a data fica no último ano que não passa da referência.</summary>
    private static bool TentarLerData(IReadOnlyList<string> palavras, int i, DateOnly referencia, out DateOnly data, out int usadas)
    {
        data = default;
        usadas = 0;
        int dia, mes;
        int? ano = null;

        var m = PadraoDataNumerica().Match(palavras[i]);
        if (m.Success)
        {
            dia = int.Parse(m.Groups["d"].Value);
            var textoMes = m.Groups["m"].Value;
            mes = char.IsDigit(textoMes[0]) ? int.Parse(textoMes) : MesPorNome(textoMes);
            if (m.Groups["a"].Success)
            {
                var a = int.Parse(m.Groups["a"].Value);
                ano = a < 100 ? 2000 + a : a;
            }
            usadas = 1;
        }
        else if (PadraoDia().IsMatch(palavras[i]) && i + 1 < palavras.Count && MesPorNome(palavras[i + 1]) > 0)
        {
            dia = int.Parse(palavras[i]);
            mes = MesPorNome(palavras[i + 1]);
            usadas = 2;
        }
        else
        {
            return false;
        }

        if (mes is < 1 or > 12 || dia < 1 || dia > 31) return false;

        var anoFinal = ano ?? referencia.Year;
        if (dia > DateTime.DaysInMonth(anoFinal, mes)) return false;
        data = new DateOnly(anoFinal, mes, dia);
        if (ano is null && data > referencia)
        {
            if (dia > DateTime.DaysInMonth(anoFinal - 1, mes)) return false;
            data = new DateOnly(anoFinal - 1, mes, dia);
        }

        return true;
    }

    private static int MesPorNome(string texto)
    {
        var t = Texto.Normalizar(texto).TrimEnd('.');
        if (t.Length < 3) return 0;
        return Array.IndexOf(Meses, t[..3]) + 1 is var mes && mes > 0 && (t.Length == 3 || NomesCompletos().IsMatch(t)) ? mes : 0;
    }

    private static bool TentarLerValor(string palavra, out decimal valor, out bool negativo)
    {
        valor = 0;
        negativo = false;
        var m = PadraoValor().Match(palavra);
        if (!m.Success) return false;

        negativo = palavra.StartsWith('-') || palavra.StartsWith('−') || palavra.EndsWith('-');
        return decimal.TryParse(m.Groups["v"].Value, NumberStyles.Number, CultureInfo.GetCultureInfo("pt-BR"), out valor);
    }

    private static DateOnly? LerVencimento(string texto)
    {
        var m = PadraoVencimentoNumerico().Match(texto);
        if (m.Success)
        {
            var ano = int.Parse(m.Groups["a"].Value);
            if (ano < 100) ano += 2000;
            return CriarData(ano, int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value));
        }

        m = PadraoVencimentoPorExtenso().Match(texto);
        return m.Success ? CriarData(int.Parse(m.Groups["a"].Value), MesPorNome(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value)) : null;
    }

    private static readonly string[] RotulosVencimento = ["DATA DE VENCIMENTO", "VENCIMENTO DA FATURA", "VENCIMENTO"];
    private static readonly string[] RotulosTotal = ["TOTAL DA FATURA", "TOTAL DESTA FATURA", "VALOR TOTAL DA FATURA", "TOTAL A PAGAR", "VALOR DA FATURA"];

    /// <summary>
    /// Cabeçalho em colunas ("Vencimento" numa linha, "15/11/2026" na de baixo): procura o rótulo e devolve a primeira
    /// palavra que casa com o padrão nas linhas logo abaixo (até 45 pt), começando na faixa horizontal do rótulo.
    /// </summary>
    private static string? ValorAbaixoDoRotulo(DocumentoPdf documento, string[] rotulos, Regex padrao)
    {
        foreach (var rotulo in rotulos)
        {
            var termos = rotulo.Split(' ');
            foreach (var pagina in documento.Paginas)
            {
                var linhas = LinhaPdf.Agrupar(pagina.Palavras);
                foreach (var linha in linhas)
                {
                    var palavras = linha.Palavras;
                    for (var i = 0; i + termos.Length <= palavras.Count; i++)
                    {
                        if (!termos.Select((t, k) => Texto.Normalizar(palavras[i + k].Texto).TrimEnd(':') == t).All(ok => ok)) continue;

                        var inicio = palavras[i].X - 15;
                        var fim = palavras[i + termos.Length - 1].X + palavras[i + termos.Length - 1].Largura + 15;
                        var valor = linhas
                            .Where(l => l.Y > linha.Y && l.Y <= linha.Y + 45)
                            .OrderBy(l => l.Y)
                            .SelectMany(l => l.Palavras)
                            .FirstOrDefault(p => p.X >= inicio && p.X <= fim && padrao.IsMatch(p.Texto));
                        if (valor is not null) return valor.Texto;
                    }
                }
            }
        }

        return null;
    }

    private static DateOnly? LerData(string? texto)
    {
        var m = texto is null ? Match.Empty : PadraoDataCompleta().Match(texto);
        return m.Success ? CriarData(int.Parse(m.Groups["a"].Value), int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value)) : null;
    }

    private static decimal? LerValor(string? texto) =>
        texto is not null && ValorMonetario.TryParse(texto, out var valor) ? Math.Abs(valor) : null;

    private static DateOnly? CriarData(int ano, int mes, int dia) =>
        mes is >= 1 and <= 12 && dia >= 1 && dia <= DateTime.DaysInMonth(ano, mes) ? new DateOnly(ano, mes, dia) : null;

    private static decimal? LerTotal(string texto)
    {
        var m = PadraoTotal().Match(texto);
        return m.Success && ValorMonetario.TryParse(m.Groups["v"].Value, out var total) ? Math.Abs(total) : null;
    }

    private static string? LerFinal(string texto)
    {
        var m = PadraoFinal().Match(texto);
        return m.Success ? m.Groups["f"].Value : null;
    }

    [GeneratedRegex(@"^(?<d>\d{1,2})/(?<m>\d{2}|[A-Za-zçÇ]{3})(?:/(?<a>\d{2}|\d{4}))?$")]
    private static partial Regex PadraoDataNumerica();

    [GeneratedRegex(@"^\d{1,2}$")]
    private static partial Regex PadraoDia();

    [GeneratedRegex(@"^(JANEIRO|FEVEREIRO|MARCO|ABRIL|MAIO|JUNHO|JULHO|AGOSTO|SETEMBRO|OUTUBRO|NOVEMBRO|DEZEMBRO)$")]
    private static partial Regex NomesCompletos();

    [GeneratedRegex(@"^[-−+]?(?:R\$)?[-−]?(?<v>\d{1,3}(?:\.\d{3})*,\d{2}|\d+,\d{2})-?$")]
    private static partial Regex PadraoValor();

    [GeneratedRegex(@"VENCIMENTO(?: EM| DA FATURA)?\s*:?\D{0,20}?(?<d>\d{1,2})/(?<m>\d{2})/(?<a>\d{4}|\d{2})")]
    private static partial Regex PadraoVencimentoNumerico();

    [GeneratedRegex(@"VENCIMENTO(?: EM| DA FATURA)?\s*:?\D{0,20}?(?<d>\d{1,2}) (?:DE )?(?<m>[A-Z]{3,9})\.?(?: DE)? (?<a>\d{4})")]
    private static partial Regex PadraoVencimentoPorExtenso();

    [GeneratedRegex(@"(?:TOTAL (?:DA|DESTA|DA SUA) FATURA|VALOR TOTAL(?: DA FATURA)?|TOTAL A PAGAR|VALOR DA FATURA|SALDO TOTAL DA FATURA)\s*:?\s*(?:R\$)?\s*(?<v>-?\s?\d{1,3}(?:\.\d{3})*,\d{2})")]
    private static partial Regex PadraoTotal();

    // "final 1234", "**** 1234", "5502.****.****.1234", "5502 XXXX XXXX 1234".
    [GeneratedRegex(@"(?:FINAL\s*:?\s*|(?:\*|X|•){4}[\s.\-]?)(?<f>\d{4})\b")]
    private static partial Regex PadraoFinal();

    [GeneratedRegex(@"^(?<d>\d{2})/(?<m>\d{2})/(?<a>\d{4})$")]
    private static partial Regex PadraoDataCompleta();

    [GeneratedRegex(@"^(?:R\$)?-?\d{1,3}(?:\.\d{3})*,\d{2}$")]
    private static partial Regex PadraoValorIsolado();
}
