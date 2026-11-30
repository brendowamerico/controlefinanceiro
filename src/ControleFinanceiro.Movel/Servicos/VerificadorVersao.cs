using System.Net;
using System.Net.Http.Headers;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Procura uma versão nova do app do celular na última Release do GitHub (o APK anexado). A consulta envia só o
/// pedido padrão à API pública do GitHub, sem dados do usuário. Baixar e instalar fica com o navegador e o Android
/// (que só aceita a atualização se ela for assinada com a mesma chave).
/// </summary>
public static class VerificadorVersao
{
    private static readonly Uri UltimaRelease = new("https://api.github.com/repos/brendowamerico/controlefinanceiro/releases/latest");

    private static readonly HttpClient Http = CriarCliente();

    /// <summary>O APK da última Release, se for mais novo que <paramref name="atual"/>; senão (ou sem internet), nulo.</summary>
    public static async Task<ReleaseGitHub?> VerificarAsync(Version atual)
    {
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, UltimaRelease);
            pedido.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var resposta = await Http.SendAsync(pedido);
            if (resposta.StatusCode == HttpStatusCode.NotFound || !resposta.IsSuccessStatusCode) return null;

            var apk = ReleaseGitHub.InterpretarAndroid(await resposta.Content.ReadAsStringAsync());
            return apk is not null && apk.EhMaisNovaQue(atual) ? apk : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null; // sem internet ou GitHub fora do ar: tenta de novo na próxima abertura
        }
    }

    private static HttpClient CriarCliente()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ControleFinanceiro-Android", "1.0"));
        return http;
    }
}
