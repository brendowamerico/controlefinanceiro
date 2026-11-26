using System.Globalization;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Extratos.Pdf;

/// <summary>
/// Extrato de conta corrente do next / Bradesco ("Extrato de Conta Corrente").
/// Colunas: Data | Histórico | Docto. | Crédito (R$) | Débito (R$) | Saldo (R$).
/// Cada lançamento ocupa uma ou duas linhas de histórico, com documento e valores
/// centralizados verticalmente — por isso a leitura é feita pela posição das palavras,
/// e não pela ordem do texto.
/// </summary>
public sealed partial class LayoutBradescoNextPdf : ILayoutExtratoPdf
{
    /// <summary>Distância vertical máxima (pt) entre uma linha de histórico e a linha de valores à qual pertence.</summary>
    private const double ToleranciaVinculo = 16.0;

    public string Nome => "next / Bradesco - Extrato de Conta Corrente";

    public bool Reconhece(DocumentoPdf documento)
    {
        if (documento.Paginas.Count == 0) return false;
        var texto = Texto.Normalizar(string.Join(' ', documento.Paginas[0].Palavras.Select(p => p.Texto)));
        return texto.Contains("EXTRATO DE CONTA CORRENTE")
               && texto.Contains("MOVIMENTACAO ENTRE")
               && texto.Contains("HISTORICO")
               && texto.Contains("DOCTO");
    }

    public ExtratoImportado Interpretar(DocumentoPdf documento)
    {
        var extrato = new ExtratoImportado();
        if (documento.Paginas.Count == 0) return extrato;

        LerCabecalho(LinhaPdf.Agrupar(documento.Paginas[0].Palavras), extrato);

        Colunas? colunas = null;
        var historicoPendente = new List<string>(); // linhas de histórico separadas dos valores por quebra de página
        DateOnly? dataAtual = null;
        decimal? ultimoSaldo = null;
        var concluido = false;

        foreach (var pagina in documento.Paginas)
        {
            if (concluido) break;

            var linhas = LinhaPdf.Agrupar(pagina.Palavras);
            var inicio = 0;

            var indiceCabecalho = IndiceCabecalhoTabela(linhas);
            if (indiceCabecalho >= 0)
            {
                // Um segundo cabeçalho depois de já termos lançamentos indica outra seção ("Últimos lançamentos").
                if (extrato.Lancamentos.Count > 0) break;
                colunas = Colunas.APartirDoCabecalho(linhas[indiceCabecalho]);
                inicio = indiceCabecalho + 1;
            }

            if (colunas is null) continue;

            var tabela = linhas.Skip(inicio)
                .Select(colunas.Separar)
                .Where(c => c.Relevante)
                .ToList();

            var linhasValor = tabela.Where(c => c.EhLinhaDeValor).ToList();
            var vinculos = linhasValor.ToDictionary(v => v, _ => new List<CelulasLinha>());
            var orfas = new HashSet<CelulasLinha>();

            foreach (var descricao in tabela.Where(c => !c.EhLinhaDeValor))
            {
                // Linha com código ("901-COMPRA...") abre um lançamento: seus valores estão na mesma altura ou abaixo.
                // Linha sem código é complemento: seus valores estão na mesma altura ou acima.
                var abreLancamento = CodigoHistorico().IsMatch(descricao.Historico);
                var maisProxima = linhasValor
                    .Where(v => abreLancamento ? v.Y >= descricao.Y - 1 : v.Y <= descricao.Y + 1)
                    .OrderBy(v => Math.Abs(v.Y - descricao.Y))
                    .FirstOrDefault();

                if (maisProxima is not null && Math.Abs(maisProxima.Y - descricao.Y) <= ToleranciaVinculo)
                    vinculos[maisProxima].Add(descricao);
                else
                    orfas.Add(descricao);
            }

            foreach (var linha in tabela)
            {
                if (linha.Data is { } data) dataAtual = data;

                if (!linha.EhLinhaDeValor)
                {
                    if (orfas.Contains(linha)) historicoPendente.Add(linha.Historico);
                    continue;
                }

                var historicoNormalizado = Texto.Normalizar(linha.Historico);

                if (historicoNormalizado.StartsWith("SALDO ANTERIOR"))
                {
                    extrato.SaldoAnterior = linha.Saldo;
                    ultimoSaldo = linha.Saldo;
                    continue;
                }

                if (historicoNormalizado.StartsWith("SALDO DO DIA"))
                {
                    ultimoSaldo = linha.Saldo ?? ultimoSaldo;
                    continue;
                }

                if (historicoNormalizado == "TOTAL")
                {
                    extrato.TotalCreditosInformado = linha.Credito;
                    extrato.TotalDebitosInformado = linha.Debito;
                    extrato.SaldoFinal = linha.Saldo;
                    concluido = true;
                    break;
                }

                if (dataAtual is null || (linha.Credito is null && linha.Debito is null)) continue;

                var valor = linha.Credito is { } credito ? Math.Abs(credito) : -Math.Abs(linha.Debito!.Value);

                var textos = historicoPendente
                    .Concat(vinculos[linha].Append(linha)
                        .Where(c => !string.IsNullOrWhiteSpace(c.Historico))
                        .OrderBy(c => c.Y)
                        .Select(c => c.Historico))
                    .ToList();
                historicoPendente.Clear();

                extrato.Lancamentos.Add(CriarLancamento(dataAtual.Value, textos, linha.Documento, valor, linha.Saldo));
                ultimoSaldo = linha.Saldo ?? ultimoSaldo;
            }
        }

        extrato.SaldoFinal ??= ultimoSaldo;
        return extrato;
    }

    private static LancamentoExtrato CriarLancamento(DateOnly data, IReadOnlyList<string> textos, string? documento, decimal valor, decimal? saldo)
    {
        var historico = textos.Count > 0 ? CodigoHistorico().Replace(textos[0], string.Empty).Trim() : "Lançamento";
        var complemento = textos.Count > 1 ? string.Join(' ', textos.Skip(1)) : null;

        if (complemento is not null)
        {
            complemento = PrefixoComplemento().Replace(complemento, string.Empty);
            complemento = SufixoData().Replace(complemento, string.Empty).Trim();
        }

        return new LancamentoExtrato
        {
            Data = data,
            Historico = historico,
            Complemento = string.IsNullOrWhiteSpace(complemento) ? null : complemento,
            Documento = string.IsNullOrWhiteSpace(documento) ? null : documento,
            Valor = valor,
            Saldo = saldo,
            TextoOriginal = string.Join(" / ", textos),
        };
    }

    private static void LerCabecalho(IReadOnlyList<LinhaPdf> linhas, ExtratoImportado extrato)
    {
        foreach (var texto in linhas.Select(l => l.Texto))
        {
            if (Banco().Match(texto) is { Success: true } banco)
                extrato.Banco = banco.Groups[1].Value.Trim();

            if (AgenciaConta().Match(texto) is { Success: true } conta)
            {
                extrato.Agencia = conta.Groups[1].Value.Trim();
                extrato.NumeroConta = conta.Groups[2].Value.Trim();
            }

            if (Titular().Match(texto) is { Success: true } titular)
                extrato.Titular = titular.Groups[1].Value.Trim();

            if (Periodo().Match(texto) is { Success: true } periodo)
            {
                extrato.PeriodoInicio = LerData(periodo.Groups[1].Value);
                extrato.PeriodoFim = LerData(periodo.Groups[2].Value);
            }
        }
    }

    private static int IndiceCabecalhoTabela(IReadOnlyList<LinhaPdf> linhas)
    {
        for (var i = 0; i < linhas.Count; i++)
        {
            var normalizado = Texto.Normalizar(linhas[i].Texto);
            if (normalizado.Contains("HISTORICO") && normalizado.Contains("DOCTO") && normalizado.Contains("SALDO"))
                return i;
        }

        return -1;
    }

    private static DateOnly? LerData(string texto) =>
        DateOnly.TryParseExact(texto.Trim(), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Limites horizontais das colunas, calculados a partir das palavras do cabeçalho.</summary>
    private sealed class Colunas
    {
        private const double Folga = 8;

        private double _historico, _documento, _credito, _debito, _saldo;

        public static Colunas APartirDoCabecalho(LinhaPdf cabecalho)
        {
            double X(string inicio) => cabecalho.Palavras
                .First(p => Texto.Normalizar(p.Texto).StartsWith(inicio)).X;

            return new Colunas
            {
                _historico = X("HISTORICO") - Folga,
                _documento = X("DOCTO") - Folga,
                _credito = X("CREDITO") - Folga,
                _debito = X("DEBITO") - Folga,
                _saldo = X("SALDO") - Folga,
            };
        }

        public CelulasLinha Separar(LinhaPdf linha)
        {
            var data = linha.TextoEntre(double.MinValue, _historico);
            var credito = linha.TextoEntre(_credito, _debito);
            var debito = linha.TextoEntre(_debito, _saldo);
            var saldo = linha.TextoEntre(_saldo, double.MaxValue);

            return new CelulasLinha
            {
                Y = linha.Y,
                Data = LerData(data),
                Historico = linha.TextoEntre(_historico, _documento),
                Documento = linha.TextoEntre(_documento, _credito),
                Credito = ValorMonetario.TryParse(credito, out var c) ? c : null,
                Debito = ValorMonetario.TryParse(debito, out var d) ? d : null,
                Saldo = ValorMonetario.TryParse(saldo, out var s) ? s : null,
            };
        }
    }

    private sealed class CelulasLinha
    {
        public double Y { get; init; }
        public DateOnly? Data { get; init; }
        public string Historico { get; init; } = string.Empty;
        public string Documento { get; init; } = string.Empty;
        public decimal? Credito { get; init; }
        public decimal? Debito { get; init; }
        public decimal? Saldo { get; init; }

        public bool EhLinhaDeValor => Saldo is not null || Credito is not null || Debito is not null;

        /// <summary>Descarta cabeçalhos/rodapés de página que caem fora das colunas de histórico e valores.</summary>
        public bool Relevante => EhLinhaDeValor || !string.IsNullOrWhiteSpace(Historico);
    }

    [GeneratedRegex(@"^\d+-")]
    private static partial Regex CodigoHistorico();

    [GeneratedRegex(@"^(REM|DES):\s*", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixoComplemento();

    [GeneratedRegex(@"\s\d{2}/\d{2}$")]
    private static partial Regex SufixoData();

    [GeneratedRegex(@"Banco de origem:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Banco();

    [GeneratedRegex(@"Ag[êe]ncia:\s*([\w-]+)\s*\|\s*Conta:\s*([\w-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AgenciaConta();

    [GeneratedRegex(@"^\s*Nome:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Titular();

    [GeneratedRegex(@"Movimenta[çc][ãa]o entre:\s*(\d{2}/\d{2}/\d{4})\s*e\s*(\d{2}/\d{2}/\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex Periodo();
}
