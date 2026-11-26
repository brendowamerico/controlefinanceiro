using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ControleFinanceiro.Core.Util;

public static class Texto
{
    /// <summary>Maiúsculas, sem acentos e com espaços simples — base para comparações.</summary>
    public static string Normalizar(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return string.Empty;

        var decomposto = valor.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToUpperInvariant(c));
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }
}

public static partial class ValorMonetario
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    [GeneratedRegex(@"-?\s*\d{1,3}(?:\.\d{3})*,\d{2}|-?\s*\d+,\d{2}|-?\d+\.\d{2}(?!\d)")]
    private static partial Regex PadraoValor();

    /// <summary>
    /// Lê valores no formato brasileiro ("R$ -1.234,56"). Aceita também "-143.95",
    /// formato que alguns bancos usam pontualmente.
    /// </summary>
    public static bool TryParse(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        var m = PadraoValor().Match(texto);
        if (!m.Success) return false;

        var bruto = m.Value.Replace(" ", string.Empty);
        if (bruto.Contains(','))
            return decimal.TryParse(bruto, NumberStyles.Number, PtBr, out valor);

        return decimal.TryParse(bruto, NumberStyles.Number, CultureInfo.InvariantCulture, out valor);
    }

    public static bool ContemValor(string? texto) => !string.IsNullOrEmpty(texto) && PadraoValor().IsMatch(texto);
}

public static class ChaveLancamento
{
    public static string Gerar(DateOnly data, decimal valor, string? documento, string? identificadorOrigem, string texto)
    {
        var bruto = string.Join('|',
            data.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            valor.ToString("0.00", CultureInfo.InvariantCulture),
            documento?.Trim() ?? string.Empty,
            identificadorOrigem?.Trim() ?? string.Empty,
            Texto.Normalizar(texto));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bruto)))[..32];
    }
}
