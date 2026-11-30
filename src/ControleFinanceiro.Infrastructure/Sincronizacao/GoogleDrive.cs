using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>
/// Identificação do aplicativo no Google (projeto do Google Cloud, cliente do tipo "App para computador").
/// Vem do arquivo google-oauth.json (o que o Google Cloud baixa), embutido na compilação e fora do Git.
/// Em aplicativos instalados o "segredo" não é secreto de verdade: quem protege a conta é a autorização da pessoa.
/// </summary>
public sealed record CredenciaisGoogle(string ClientId, string ClientSecret)
{
    public static CredenciaisGoogle? Embutidas { get; } = Carregar();

    private static CredenciaisGoogle? Carregar()
    {
        // Para testes locais: outro arquivo de credenciais, sem recompilar.
        if (Environment.GetEnvironmentVariable("CF_GOOGLE_OAUTH") is { Length: > 0 } arquivo && File.Exists(arquivo))
        {
            using var fluxo = File.OpenRead(arquivo);
            return Ler(fluxo);
        }

        using var recurso = typeof(CredenciaisGoogle).Assembly.GetManifestResourceStream("google-oauth.json");
        return recurso is null ? null : Ler(recurso);
    }

    public static CredenciaisGoogle? Ler(Stream json)
    {
        var raiz = JsonNode.Parse(json);
        var dados = raiz?["installed"] ?? raiz;
        return dados?["client_id"]?.GetValue<string>() is { Length: > 0 } id && dados["client_secret"]?.GetValue<string>() is { Length: > 0 } segredo
            ? new CredenciaisGoogle(id, segredo)
            : null;
    }
}

/// <summary>
/// Autorização OAuth para aplicativos instalados: abre o navegador na página do Google e recebe a resposta num
/// endereço local (127.0.0.1) que só este aparelho enxerga. Com PKCE, o código só serve para quem o pediu.
/// </summary>
public static class AutorizacaoGoogle
{
    /// <summary>Só a área do aplicativo no Drive (oculta, não vê os outros arquivos) e o e-mail da conta.</summary>
    public const string Escopos = "https://www.googleapis.com/auth/drive.appdata openid email";

    internal const string EnderecoToken = "https://oauth2.googleapis.com/token";

    public static async Task<ContaGoogle> ConectarAsync(CredenciaisGoogle credenciais, HttpClient http, Func<Uri, Task> abrirNavegador,
        CancellationToken cancelamento = default)
    {
        var verificador = Base64Url(RandomNumberGenerator.GetBytes(32));
        var desafio = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
        var estado = Base64Url(RandomNumberGenerator.GetBytes(16));

        var ouvinte = new TcpListener(IPAddress.Loopback, 0);
        ouvinte.Start();
        try
        {
            var retorno = $"http://127.0.0.1:{((IPEndPoint)ouvinte.LocalEndpoint).Port}/";
            var endereco = "https://accounts.google.com/o/oauth2/v2/auth?" + Formulario(
                ("client_id", credenciais.ClientId), ("redirect_uri", retorno), ("response_type", "code"), ("scope", Escopos),
                ("code_challenge", desafio), ("code_challenge_method", "S256"), ("state", estado),
                ("access_type", "offline"), ("prompt", "consent select_account"));
            await abrirNavegador(new Uri(endereco));

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelamento);
            limite.CancelAfter(TimeSpan.FromMinutes(5));
            var resposta = await EsperarRespostaAsync(ouvinte, limite.Token);

            if (resposta.GetValueOrDefault("state") != estado) throw new RegraNegocioException("Resposta do Google inválida. Tente de novo.");
            if (resposta.TryGetValue("error", out var erro))
                throw new RegraNegocioException(erro == "access_denied" ? "O acesso não foi autorizado." : $"O Google recusou a conexão ({erro}).");
            if (!resposta.TryGetValue("code", out var codigo)) throw new RegraNegocioException("O Google não enviou a autorização.");

            var token = await PedirTokenAsync(http, [
                ("code", codigo), ("client_id", credenciais.ClientId), ("client_secret", credenciais.ClientSecret),
                ("redirect_uri", retorno), ("grant_type", "authorization_code"), ("code_verifier", verificador)]);

            var renovacao = token["refresh_token"]?.GetValue<string>()
                            ?? throw new RegraNegocioException("O Google não enviou a permissão de acesso contínuo. Tente de novo.");
            return new ContaGoogle(renovacao, EmailDoToken(token["id_token"]?.GetValue<string>()));
        }
        catch (OperationCanceledException) when (!cancelamento.IsCancellationRequested)
        {
            throw new RegraNegocioException("O tempo para autorizar no navegador acabou. Tente de novo.");
        }
        finally
        {
            ouvinte.Stop();
        }
    }

    /// <summary>Espera o navegador voltar com "?code=…" (ignora outros pedidos, como o do ícone da página).</summary>
    private static async Task<Dictionary<string, string>> EsperarRespostaAsync(TcpListener ouvinte, CancellationToken cancelamento)
    {
        while (true)
        {
            using var cliente = await ouvinte.AcceptTcpClientAsync(cancelamento);
            await using var fluxo = cliente.GetStream();
            using var leitor = new StreamReader(fluxo, Encoding.ASCII, leaveOpen: true);
            var linha = await leitor.ReadLineAsync(cancelamento) ?? string.Empty; // "GET /?code=... HTTP/1.1"
            var caminho = linha.Split(' ').ElementAtOrDefault(1) ?? string.Empty;
            var consulta = caminho.Contains('?') ? LerConsulta(caminho[(caminho.IndexOf('?') + 1)..]) : [];

            var resposta = consulta.Count == 0
                ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                : Pagina(consulta.ContainsKey("code")
                    ? "Pronto! A conta foi conectada. Pode fechar esta página e voltar ao Controle Financeiro."
                    : "A conexão não foi concluída. Volte ao Controle Financeiro e tente de novo.");
            await fluxo.WriteAsync(Encoding.UTF8.GetBytes(resposta), cancelamento);
            if (consulta.Count > 0) return consulta;
        }
    }

    private static string Pagina(string mensagem)
    {
        var html = "<!doctype html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">" +
                   "<title>Controle Financeiro</title></head><body style=\"font-family:sans-serif;max-width:480px;margin:15vh auto;padding:0 24px;" +
                   $"color:#0F172A\"><h2>Controle Financeiro</h2><p style=\"font-size:18px\">{WebUtility.HtmlEncode(mensagem)}</p></body></html>";
        var corpo = Encoding.UTF8.GetBytes(html);
        return $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {corpo.Length}\r\nConnection: close\r\n\r\n{html}";
    }

    internal static async Task<JsonNode> PedirTokenAsync(HttpClient http, IEnumerable<(string, string)> campos)
    {
        using var resposta = await DriveGoogle.EnviarComTratamentoAsync(http,
            () => new HttpRequestMessage(HttpMethod.Post, EnderecoToken) { Content = new FormUrlEncodedContent(campos.Select(c => KeyValuePair.Create(c.Item1, c.Item2))) });
        var json = JsonNode.Parse(await resposta.Content.ReadAsStringAsync()) ?? new JsonObject();
        if (resposta.IsSuccessStatusCode) return json;

        if (json["error"]?.GetValue<string>() is "invalid_grant" or "unauthorized_client") throw new GoogleDesconectadoException();
        throw new RegraNegocioException($"O Google recusou o acesso ({json["error"]?.GetValue<string>() ?? ((int)resposta.StatusCode).ToString()}).");
    }

    private static string? EmailDoToken(string? idToken)
    {
        var partes = idToken?.Split('.');
        if (partes is not { Length: 3 }) return null;
        try
        {
            var meio = partes[1].Replace('-', '+').Replace('_', '/');
            meio += new string('=', (4 - meio.Length % 4) % 4);
            return JsonNode.Parse(Convert.FromBase64String(meio))?["email"]?.GetValue<string>();
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> LerConsulta(string consulta) =>
        consulta.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => Uri.UnescapeDataString((g.First().ElementAtOrDefault(1) ?? string.Empty).Replace('+', ' ')));

    internal static string Formulario(params (string Nome, string Valor)[] campos) =>
        string.Join('&', campos.Select(c => $"{Uri.EscapeDataString(c.Nome)}={Uri.EscapeDataString(c.Valor)}"));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Os arquivos da sincronização na área do aplicativo do Google Drive ("appDataFolder"): oculta na interface do
/// Drive e compartilhada só entre as instalações deste aplicativo na mesma conta (computador e celular).
/// Os nomes dos arquivos são os caminhos relativos (ex.: "aparelhos/abc/00000001.cfs").
/// </summary>
public sealed class DriveGoogle(CredenciaisGoogle credenciais, string tokenRenovacao, HttpClient http) : IArmazenamentoSync
{
    private const string Api = "https://www.googleapis.com/drive/v3/files";
    private const string ApiEnvio = "https://www.googleapis.com/upload/drive/v3/files";

    private readonly SemaphoreSlim _travaToken = new(1, 1);
    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private string? _tokenAcesso;
    private DateTime _validoAte;

    public async Task<IReadOnlyList<ArquivoSync>> ListarAsync()
    {
        var arquivos = new List<ArquivoSync>();
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        string? pagina = null;
        do
        {
            var endereco = Api + "?" + AutorizacaoGoogle.Formulario(
                ("spaces", "appDataFolder"), ("pageSize", "1000"), ("orderBy", "createdTime"), ("q", "trashed = false"),
                ("fields", "nextPageToken,files(id,name,modifiedTime)")) + (pagina is null ? string.Empty : "&pageToken=" + Uri.EscapeDataString(pagina));
            var json = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, endereco));

            foreach (var arquivo in json["files"]?.AsArray() ?? [])
            {
                var nome = arquivo!["name"]!.GetValue<string>();
                if (!ids.TryAdd(nome, arquivo["id"]!.GetValue<string>())) continue; // repetido: vale o mais antigo
                arquivos.Add(new ArquivoSync(nome, arquivo["modifiedTime"]?.GetValue<DateTime>().ToLocalTime()));
            }

            pagina = json["nextPageToken"]?.GetValue<string>();
        } while (pagina is not null);

        lock (_ids)
        {
            _ids.Clear();
            foreach (var (nome, id) in ids) _ids[nome] = id;
        }

        return arquivos;
    }

    public async Task<byte[]?> LerAsync(string caminho)
    {
        if (await IdAsync(caminho) is not { } id) return null;
        using var resposta = await EnviarAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/{id}?alt=media"), aceitarAusente: true);
        if (resposta.StatusCode == HttpStatusCode.NotFound) return null;
        return await resposta.Content.ReadAsByteArrayAsync();
    }

    public async Task GravarAsync(string caminho, byte[] conteudo, bool substituir)
    {
        var existente = await IdAsync(caminho);
        if (existente is not null && !substituir) throw new IOException($"O arquivo {caminho} já existe na sincronização.");

        if (existente is not null)
        {
            using var _ = await EnviarAsync(() => new HttpRequestMessage(HttpMethod.Patch, $"{ApiEnvio}/{existente}?uploadType=media")
            {
                Content = Binario(conteudo),
            });
            return;
        }

        var json = await JsonAsync(() =>
        {
            var metadados = new StringContent(new JsonObject { ["name"] = caminho, ["parents"] = new JsonArray("appDataFolder") }.ToJsonString(),
                Encoding.UTF8, "application/json");
            var corpo = new MultipartContent("related") { metadados, Binario(conteudo) };
            return new HttpRequestMessage(HttpMethod.Post, $"{ApiEnvio}?uploadType=multipart&fields=id") { Content = corpo };
        });
        lock (_ids) _ids[caminho] = json["id"]!.GetValue<string>();
    }

    public async Task ExcluirAsync(string caminho)
    {
        if (await IdAsync(caminho) is not { } id) return;
        using var _ = await EnviarAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"{Api}/{id}"), aceitarAusente: true);
        lock (_ids) _ids.Remove(caminho);
    }

    /// <summary>O id do arquivo no Drive: da última listagem ou, se não estiver nela, procurado pelo nome.</summary>
    private async Task<string?> IdAsync(string caminho)
    {
        lock (_ids)
        {
            if (_ids.TryGetValue(caminho, out var conhecido)) return conhecido;
        }

        var endereco = Api + "?" + AutorizacaoGoogle.Formulario(
            ("spaces", "appDataFolder"), ("orderBy", "createdTime"), ("fields", "files(id)"),
            ("q", $"name = '{caminho.Replace("\\", "\\\\").Replace("'", "\\'")}' and trashed = false"));
        var json = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, endereco));
        var id = json["files"]?.AsArray().FirstOrDefault()?["id"]?.GetValue<string>();
        if (id is not null)
        {
            lock (_ids) _ids[caminho] = id;
        }

        return id;
    }

    private static ByteArrayContent Binario(byte[] conteudo)
    {
        var parte = new ByteArrayContent(conteudo);
        parte.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return parte;
    }

    private async Task<JsonNode> JsonAsync(Func<HttpRequestMessage> criar)
    {
        using var resposta = await EnviarAsync(criar);
        return JsonNode.Parse(await resposta.Content.ReadAsStringAsync()) ?? new JsonObject();
    }

    /// <summary>Envia com o token de acesso; se o Google disser que ele expirou, renova e tenta mais uma vez.</summary>
    private async Task<HttpResponseMessage> EnviarAsync(Func<HttpRequestMessage> criar, bool aceitarAusente = false)
    {
        for (var tentativa = 0; ; tentativa++)
        {
            var token = await TokenAsync(renovar: tentativa > 0);
            var resposta = await EnviarComTratamentoAsync(http, () =>
            {
                var pedido = criar();
                pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return pedido;
            });

            if (resposta.IsSuccessStatusCode || (aceitarAusente && resposta.StatusCode == HttpStatusCode.NotFound)) return resposta;
            var status = resposta.StatusCode;
            var detalhe = await resposta.Content.ReadAsStringAsync();
            resposta.Dispose();

            if (status == HttpStatusCode.Unauthorized && tentativa == 0) continue;
            if ((status is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError) && tentativa < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, tentativa)));
                continue;
            }

            if (status == HttpStatusCode.Forbidden && detalhe.Contains("storageQuotaExceeded", StringComparison.Ordinal))
                throw new RegraNegocioException("O Google Drive desta conta está cheio. Libere espaço para continuar sincronizando.");
            throw new RegraNegocioException($"O Google Drive recusou a operação (erro {(int)status}). Tente de novo mais tarde.");
        }
    }

    private async Task<string> TokenAsync(bool renovar)
    {
        await _travaToken.WaitAsync();
        try
        {
            if (!renovar && _tokenAcesso is not null && DateTime.UtcNow < _validoAte) return _tokenAcesso;

            var json = await AutorizacaoGoogle.PedirTokenAsync(http, [
                ("client_id", credenciais.ClientId), ("client_secret", credenciais.ClientSecret),
                ("refresh_token", tokenRenovacao), ("grant_type", "refresh_token")]);
            _tokenAcesso = json["access_token"]?.GetValue<string>() ?? throw new GoogleDesconectadoException();
            _validoAte = DateTime.UtcNow.AddSeconds((json["expires_in"]?.GetValue<int>() ?? 3600) - 120);
            return _tokenAcesso;
        }
        finally
        {
            _travaToken.Release();
        }
    }

    /// <summary>Sem internet (ou o Google fora do ar) vira uma mensagem clara, não um erro inesperado.</summary>
    internal static async Task<HttpResponseMessage> EnviarComTratamentoAsync(HttpClient http, Func<HttpRequestMessage> criar)
    {
        try
        {
            using var pedido = criar();
            return await http.SendAsync(pedido);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new RegraNegocioException("Não foi possível falar com o Google Drive. Confira a conexão com a internet.");
        }
    }
}

/// <summary>Cria os armazenamentos da sincronização (pasta ou Google Drive).</summary>
public sealed class ArmazenamentosSync : IArmazenamentosSync
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public IArmazenamentoSync Pasta(string pasta) => new ArmazenamentoPasta(pasta);

    public IArmazenamentoSync Google(string token) =>
        new DriveGoogle(CredenciaisGoogle.Embutidas ?? throw new RegraNegocioException(SemCredenciais), token, Http);

    public bool GoogleDisponivel => CredenciaisGoogle.Embutidas is not null;

    public Task<ContaGoogle> ConectarGoogleAsync(Func<Uri, Task> abrirNavegador, CancellationToken cancelamento = default) =>
        AutorizacaoGoogle.ConectarAsync(CredenciaisGoogle.Embutidas ?? throw new RegraNegocioException(SemCredenciais), Http, abrirNavegador, cancelamento);

    private const string SemCredenciais = "Esta versão do aplicativo foi compilada sem a conexão com o Google (falta o google-oauth.json).";
}
