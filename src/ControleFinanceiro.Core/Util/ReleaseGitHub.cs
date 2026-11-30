using System.Text.Json;
using System.Text.RegularExpressions;

namespace ControleFinanceiro.Core.Util;

/// <summary>
/// Uma versão publicada no GitHub Releases com o instalador do aplicativo. Interpretada da resposta de
/// <c>GET /repos/{dono}/{repositorio}/releases/latest</c>, que já ignora rascunhos e pré-lançamentos.
/// </summary>
public sealed partial record ReleaseGitHub(
    Version Versao,
    string Tag,
    string? Notas,
    string NomeArquivo,
    string UrlInstalador,
    long Tamanho,
    string? Sha256)
{
    /// <summary>Lê a release; nulo quando a tag não é uma versão ("v1.3.0") ou não há instalador anexado.</summary>
    public static ReleaseGitHub? Interpretar(string json)
    {
        using var documento = JsonDocument.Parse(json);
        var raiz = documento.RootElement;

        var tag = Texto(raiz, "tag_name");
        if (tag is null || LerVersao(tag) is not { } versao) return null;

        if (!raiz.TryGetProperty("assets", out var anexos) || anexos.ValueKind != JsonValueKind.Array) return null;
        foreach (var anexo in anexos.EnumerateArray())
        {
            var nome = Texto(anexo, "name");
            var url = Texto(anexo, "browser_download_url");
            if (nome is null || url is null || !PadraoInstalador().IsMatch(nome)) continue;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

            var tamanho = anexo.TryGetProperty("size", out var s) && s.TryGetInt64(out var t) ? t : 0;
            // O GitHub informa o hash do arquivo ("sha256:abc..."); com ele o download é conferido antes de instalar.
            var digest = Texto(anexo, "digest");
            var sha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? digest["sha256:".Length..].ToLowerInvariant()
                : null;

            return new ReleaseGitHub(versao, tag, Texto(raiz, "body"), nome, url, tamanho, sha256);
        }

        return null;
    }

    /// <summary>
    /// O APK do Android anexado à release ("ControleFinanceiro-Android-0.3.0.apk"). A versão vem do nome do arquivo:
    /// o app do celular tem numeração própria, diferente da tag (que é a do Windows). Nulo se não houver APK.
    /// </summary>
    public static ReleaseGitHub? InterpretarAndroid(string json)
    {
        using var documento = JsonDocument.Parse(json);
        var raiz = documento.RootElement;
        if (!raiz.TryGetProperty("assets", out var anexos) || anexos.ValueKind != JsonValueKind.Array) return null;

        foreach (var anexo in anexos.EnumerateArray())
        {
            var nome = Texto(anexo, "name");
            var url = Texto(anexo, "browser_download_url");
            if (nome is null || url is null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            var m = PadraoApk().Match(nome);
            if (!m.Success || LerVersao(m.Groups[1].Value) is not { } versao) continue;

            var tamanho = anexo.TryGetProperty("size", out var s) && s.TryGetInt64(out var t) ? t : 0;
            return new ReleaseGitHub(versao, Texto(raiz, "tag_name") ?? string.Empty, Texto(raiz, "body"), nome, url, tamanho, null);
        }

        return null;
    }

    /// <summary>"v1.3.0", "1.3", "v2.0.1-beta" → 1.3.0 / 1.3.0 / 2.0.1 (três partes, para comparar com a versão do aplicativo).</summary>
    public static Version? LerVersao(string texto)
    {
        var m = PadraoVersao().Match(texto.Trim());
        if (!m.Success) return null;
        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    /// <summary>Compara só maior.menor.revisão (a versão do assembly tem uma quarta parte, sempre 0).</summary>
    public bool EhMaisNovaQue(Version atual) => Versao > new Version(atual.Major, atual.Minor, Math.Max(0, atual.Build));

    private static string? Texto(JsonElement elemento, string propriedade) =>
        elemento.TryGetProperty(propriedade, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    [GeneratedRegex(@"^v?(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex PadraoVersao();

    [GeneratedRegex(@"^ControleFinanceiro-Android-([\d.]+)\.apk$", RegexOptions.IgnoreCase)]
    private static partial Regex PadraoApk();

    [GeneratedRegex(@"^ControleFinanceiro-Setup-[\d.]+\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex PadraoInstalador();
}
