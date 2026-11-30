using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Tests;

/// <summary>Leitura da Release do GitHub usada pela atualização automática.</summary>
public sealed class AtualizacaoTests
{
    private const string Release = """
        {
          "tag_name": "v1.3.0",
          "name": "1.3.0",
          "body": "## Novidades\n- Lembretes",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "notas.txt", "size": 10, "browser_download_url": "https://github.com/x/y/releases/download/v1.3.0/notas.txt" },
            { "name": "ControleFinanceiro-Setup-1.3.0.exe", "size": 55168591,
              "digest": "sha256:ABCDEF0123",
              "browser_download_url": "https://github.com/x/y/releases/download/v1.3.0/ControleFinanceiro-Setup-1.3.0.exe" }
          ]
        }
        """;

    [Fact]
    public void LeVersaoInstaladorTamanhoEHash()
    {
        var release = ReleaseGitHub.Interpretar(Release)!;

        Assert.Equal(new Version(1, 3, 0), release.Versao);
        Assert.Equal("ControleFinanceiro-Setup-1.3.0.exe", release.NomeArquivo);
        Assert.EndsWith("/ControleFinanceiro-Setup-1.3.0.exe", release.UrlInstalador);
        Assert.Equal(55168591, release.Tamanho);
        Assert.Equal("abcdef0123", release.Sha256);
        Assert.Contains("Lembretes", release.Notas);
    }

    [Theory]
    [InlineData(1, 2, 0, true)]
    [InlineData(1, 2, 9, true)]
    [InlineData(1, 3, 0, false)]
    [InlineData(1, 4, 0, false)]
    public void ComparaComAVersaoInstalada(int maior, int menor, int revisao, bool maisNova) =>
        Assert.Equal(maisNova, ReleaseGitHub.Interpretar(Release)!.EhMaisNovaQue(new Version(maior, menor, revisao, 0)));

    [Theory]
    [InlineData("v1.3.0", 1, 3, 0)]
    [InlineData("1.3", 1, 3, 0)]
    [InlineData("v2.0.1-beta", 2, 0, 1)]
    public void LeAVersaoDaTag(string tag, int maior, int menor, int revisao) =>
        Assert.Equal(new Version(maior, menor, revisao), ReleaseGitHub.LerVersao(tag));

    [Fact]
    public void SemInstaladorOuComTagInvalidaNaoHaAtualizacao()
    {
        Assert.Null(ReleaseGitHub.Interpretar("""{ "tag_name": "v1.3.0", "assets": [ { "name": "outro.exe", "size": 1, "browser_download_url": "https://x/outro.exe" } ] }"""));
        Assert.Null(ReleaseGitHub.Interpretar("""{ "tag_name": "ultima", "assets": [] }"""));
        // Link que não é https não é aceito.
        Assert.Null(ReleaseGitHub.Interpretar("""{ "tag_name": "v1.3.0", "assets": [ { "name": "ControleFinanceiro-Setup-1.3.0.exe", "size": 1, "browser_download_url": "http://x/a.exe" } ] }"""));
    }

    [Fact]
    public void SemHashPublicadoAindaAceitaComConferenciaDeTamanho()
    {
        var release = ReleaseGitHub.Interpretar(Release.Replace("\"digest\": \"sha256:ABCDEF0123\",", string.Empty))!;
        Assert.Null(release.Sha256);
        Assert.Equal(55168591, release.Tamanho);
    }

    [Fact]
    public void ReconheceOApkDoAndroidPelaVersaoDoArquivo()
    {
        const string json = """
            { "tag_name": "v1.7.0", "body": "Notas", "assets": [
                { "name": "ControleFinanceiro-Setup-1.7.0.exe", "size": 10, "browser_download_url": "https://x/s.exe" },
                { "name": "ControleFinanceiro-Android-0.3.0.apk", "size": 41000000, "browser_download_url": "https://x/a.apk" } ] }
            """;
        var apk = ReleaseGitHub.InterpretarAndroid(json)!;
        Assert.Equal(new Version(0, 3, 0), apk.Versao);
        Assert.Equal("ControleFinanceiro-Android-0.3.0.apk", apk.NomeArquivo);
        Assert.Equal("https://x/a.apk", apk.UrlInstalador);
        Assert.True(apk.EhMaisNovaQue(new Version(0, 2, 0)));
        Assert.False(apk.EhMaisNovaQue(new Version(0, 3, 0)));

        // Sem APK (ou só por http): nada a oferecer no celular.
        Assert.Null(ReleaseGitHub.InterpretarAndroid("""{ "tag_name": "v1.7.0", "assets": [ { "name": "ControleFinanceiro-Setup-1.7.0.exe", "size": 1, "browser_download_url": "https://x/s.exe" } ] }"""));
        Assert.Null(ReleaseGitHub.InterpretarAndroid("""{ "tag_name": "v1.7.0", "assets": [ { "name": "ControleFinanceiro-Android-0.3.0.apk", "size": 1, "browser_download_url": "http://x/a.apk" } ] }"""));
    }
}
