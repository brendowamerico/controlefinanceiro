using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.App.Servicos;

public interface IAtualizador
{
    /// <summary>Versão em execução (maior.menor.revisão).</summary>
    Version VersaoAtual { get; }

    /// <summary>A release mais recente, se for mais nova que a versão em execução; senão, nulo.</summary>
    Task<ReleaseGitHub?> VerificarAsync(CancellationToken ct = default);

    /// <summary>Baixa o instalador para a pasta temporária e confere tamanho e SHA-256. Devolve o caminho do arquivo.</summary>
    Task<string> BaixarAsync(ReleaseGitHub release, IProgress<double>? progresso = null, CancellationToken ct = default);

    /// <summary>Inicia o instalador em modo silencioso; ele fecha o aplicativo, atualiza e o abre de novo.</summary>
    void Instalar(string instalador);
}

/// <summary>
/// Atualização automática pelo GitHub Releases do repositório do aplicativo. A consulta envia só o pedido padrão
/// à API pública do GitHub (sem dados do usuário). O instalador baixado só é executado se o tamanho e o hash
/// conferirem com o que o GitHub informa.
/// </summary>
public sealed class Atualizador : IAtualizador
{
    public const string Repositorio = "brendowamerico/controlefinanceiro";
    private static readonly Uri UltimaRelease = new($"https://api.github.com/repos/{Repositorio}/releases/latest");

    private static readonly HttpClient Http = CriarCliente();

    public Version VersaoAtual { get; } = LerVersaoAtual();

    public async Task<ReleaseGitHub?> VerificarAsync(CancellationToken ct = default)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get, UltimaRelease);
        pedido.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resposta = await Http.SendAsync(pedido, ct);
        if (resposta.StatusCode == HttpStatusCode.NotFound) return null; // ainda não há versão publicada
        if (!resposta.IsSuccessStatusCode)
            throw new RegraNegocioException($"O GitHub respondeu {(int)resposta.StatusCode} ao verificar atualizações. Tente mais tarde.");

        var release = ReleaseGitHub.Interpretar(await resposta.Content.ReadAsStringAsync(ct));
        return release is not null && release.EhMaisNovaQue(VersaoAtual) ? release : null;
    }

    public async Task<string> BaixarAsync(ReleaseGitHub release, IProgress<double>? progresso = null, CancellationToken ct = default)
    {
        var pasta = Path.Combine(Path.GetTempPath(), "ControleFinanceiro-Atualizacao");
        Directory.CreateDirectory(pasta);
        var destino = Path.Combine(pasta, Path.GetFileName(release.NomeArquivo));

        using (var resposta = await Http.GetAsync(release.UrlInstalador, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resposta.EnsureSuccessStatusCode();
            var total = resposta.Content.Headers.ContentLength ?? release.Tamanho;

            await using var origem = await resposta.Content.ReadAsStreamAsync(ct);
            await using var arquivo = File.Create(destino);
            var buffer = new byte[81920];
            long lidos = 0;
            int n;
            while ((n = await origem.ReadAsync(buffer, ct)) > 0)
            {
                await arquivo.WriteAsync(buffer.AsMemory(0, n), ct);
                lidos += n;
                if (total > 0) progresso?.Report((double)lidos / total);
            }
        }

        var info = new FileInfo(destino);
        if (release.Tamanho > 0 && info.Length != release.Tamanho)
        {
            info.Delete();
            throw new RegraNegocioException("O download da atualização veio incompleto. Tente de novo.");
        }

        if (release.Sha256 is { } esperado)
        {
            await using var leitura = File.OpenRead(destino);
            var obtido = Convert.ToHexString(await SHA256.HashDataAsync(leitura, ct)).ToLowerInvariant();
            if (obtido != esperado)
            {
                leitura.Close();
                File.Delete(destino);
                throw new RegraNegocioException("O arquivo baixado não confere com o publicado no GitHub; a atualização foi cancelada por segurança.");
            }
        }

        return destino;
    }

    public void Instalar(string instalador)
    {
        // /SILENT mostra só o progresso; o próprio instalador fecha o aplicativo (CloseApplications) e o reabre no fim.
        Process.Start(new ProcessStartInfo(instalador, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS")
        {
            UseShellExecute = true,
        });
    }

    private static HttpClient CriarCliente()
    {
        var cliente = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        // A API do GitHub exige um User-Agent; vai só o nome genérico do aplicativo.
        cliente.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ControleFinanceiro-Atualizador", "1.0"));
        return cliente;
    }

    private static Version LerVersaoAtual()
    {
        var versao = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
        return new Version(versao.Major, versao.Minor, Math.Max(0, versao.Build));
    }
}
