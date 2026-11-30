using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Infrastructure.Sincronizacao;

namespace ControleFinanceiro.Tests;

/// <summary>
/// Um Google Drive de mentira (só a área do aplicativo), respondendo como a API real: token, listagem paginada,
/// envio multipart, download, substituição e exclusão. Cada aparelho cria o seu <see cref="DriveGoogle"/>.
/// </summary>
internal sealed partial class DriveFalso : HttpMessageHandler
{
    private sealed record Arquivo(string Id, string Nome, byte[] Conteudo, DateTime Modificado);

    private readonly List<Arquivo> _arquivos = [];
    private readonly HashSet<string> _tokens = [];
    private readonly object _trava = new();
    private int _sequencia;

    /// <summary>Poucos por página, para exercitar a paginação.</summary>
    private const int PorPagina = 3;

    public int TokensEmitidos { get; private set; }
    public string? DesafioRecebido { get; set; }
    public bool Revogado { get; set; }

    public IReadOnlyList<(string Nome, byte[] Conteudo)> Arquivos
    {
        get
        {
            lock (_trava) return _arquivos.Select(a => (a.Nome, a.Conteudo)).ToList();
        }
    }

    public IArmazenamentoSync Armazenamento() =>
        new DriveGoogle(new CredenciaisGoogle("cliente", "segredo"), "renovacao", new HttpClient(this, disposeHandler: false));

    public void ExpirarTokens()
    {
        lock (_trava) _tokens.Clear();
    }

    [GeneratedRegex(@"name = '((?:[^'\\]|\\.)*)'")]
    private static partial Regex FiltroNome();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelamento)
    {
        var url = pedido.RequestUri!;
        var consulta = System.Web.HttpUtility.ParseQueryString(url.Query);

        if (url.AbsoluteUri == "https://oauth2.googleapis.com/token")
        {
            var formulario = System.Web.HttpUtility.ParseQueryString(await pedido.Content!.ReadAsStringAsync(cancelamento));
            if (formulario["grant_type"] == "authorization_code")
            {
                // PKCE: o verificador tem de corresponder ao desafio enviado na página de autorização.
                var desafio = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(formulario["code_verifier"]!)))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                Assert.Equal(DesafioRecebido, desafio);
                Assert.Equal("codigo-do-google", formulario["code"]);
                var carga = Convert.ToBase64String("""{"email":"pessoa@exemplo.com"}"""u8.ToArray()).TrimEnd('=');
                return Json(HttpStatusCode.OK, new { access_token = "a", refresh_token = "renovacao", expires_in = 3599, id_token = $"x.{carga}.y" });
            }

            Assert.Equal("refresh_token", formulario["grant_type"]);
            Assert.Equal("renovacao", formulario["refresh_token"]);
            if (Revogado) return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });
            lock (_trava)
            {
                var token = $"acesso-{++TokensEmitidos}";
                _tokens.Add(token);
                return Json(HttpStatusCode.OK, new { access_token = token, expires_in = 3599 });
            }
        }

        lock (_trava)
        {
            if (pedido.Headers.Authorization?.Parameter is not { } t || !_tokens.Contains(t)) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var caminho = url.AbsolutePath;
        if (pedido.Method == HttpMethod.Get && caminho == "/drive/v3/files")
        {
            Assert.Equal("appDataFolder", consulta["spaces"]);
            lock (_trava)
            {
                IEnumerable<Arquivo> lista = _arquivos;
                if (FiltroNome().Match(consulta["q"] ?? string.Empty) is { Success: true } filtro)
                {
                    var nome = filtro.Groups[1].Value.Replace("\\'", "'").Replace("\\\\", "\\");
                    lista = lista.Where(a => a.Nome == nome);
                }

                var inicio = int.TryParse(consulta["pageToken"], out var p) ? p : 0;
                var pagina = lista.Skip(inicio).Take(PorPagina).ToList();
                var proxima = inicio + PorPagina < lista.Count() ? (inicio + PorPagina).ToString() : null;
                return Json(HttpStatusCode.OK, new
                {
                    files = pagina.Select(a => new { id = a.Id, name = a.Nome, modifiedTime = a.Modificado.ToString("o") }),
                    nextPageToken = proxima,
                });
            }
        }

        if (pedido.Method == HttpMethod.Get && caminho.StartsWith("/drive/v3/files/") && consulta["alt"] == "media")
        {
            lock (_trava)
            {
                return _arquivos.FirstOrDefault(a => a.Id == caminho[16..]) is { } arquivo
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(arquivo.Conteudo) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        if (pedido.Method == HttpMethod.Post && caminho == "/upload/drive/v3/files")
        {
            Assert.Equal("multipart", consulta["uploadType"]);
            var partes = Assert.IsType<MultipartContent>(pedido.Content).ToList();
            var metadados = JsonNode.Parse(await partes[0].ReadAsStringAsync(cancelamento))!;
            Assert.Equal("appDataFolder", metadados["parents"]![0]!.GetValue<string>());
            var conteudo = await partes[1].ReadAsByteArrayAsync(cancelamento);
            lock (_trava)
            {
                var id = $"id{++_sequencia}";
                _arquivos.Add(new Arquivo(id, metadados["name"]!.GetValue<string>(), conteudo, DateTime.UtcNow));
                return Json(HttpStatusCode.OK, new { id });
            }
        }

        if (pedido.Method == HttpMethod.Patch && caminho.StartsWith("/upload/drive/v3/files/"))
        {
            var conteudo = await pedido.Content!.ReadAsByteArrayAsync(cancelamento);
            lock (_trava)
            {
                var indice = _arquivos.FindIndex(a => a.Id == caminho[23..]);
                if (indice < 0) return new HttpResponseMessage(HttpStatusCode.NotFound);
                _arquivos[indice] = _arquivos[indice] with { Conteudo = conteudo, Modificado = DateTime.UtcNow };
                return Json(HttpStatusCode.OK, new { id = _arquivos[indice].Id });
            }
        }

        if (pedido.Method == HttpMethod.Delete && caminho.StartsWith("/drive/v3/files/"))
        {
            lock (_trava)
            {
                return _arquivos.RemoveAll(a => a.Id == caminho[16..]) > 0
                    ? new HttpResponseMessage(HttpStatusCode.NoContent)
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object conteudo) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(conteudo), Encoding.UTF8, "application/json") };
}

public sealed class DriveGoogleTests
{
    [Fact]
    public async Task GravaListaLeSubstituiEExclui()
    {
        var drive = new DriveFalso();
        var armazenamento = drive.Armazenamento();

        for (var i = 1; i <= 7; i++) await armazenamento.GravarAsync($"aparelhos/a/{i:D8}.cfs", [(byte)i], substituir: false);
        await armazenamento.GravarAsync("nome com 'aspas'.json", "1"u8.ToArray(), substituir: false);

        // Outro aparelho (outra instância, sem cache) enxerga tudo, inclusive além da primeira página.
        var outro = drive.Armazenamento();
        var lista = await outro.ListarAsync();
        Assert.Equal(8, lista.Count);
        Assert.Equal([7], await outro.LerAsync("aparelhos/a/00000007.cfs"));
        Assert.Equal("1"u8.ToArray(), await drive.Armazenamento().LerAsync("nome com 'aspas'.json"));
        Assert.Null(await outro.LerAsync("nao-existe"));

        // Arquivo novo nunca sobrescreve; substituir troca o conteúdo sem duplicar.
        await Assert.ThrowsAsync<IOException>(() => outro.GravarAsync("aparelhos/a/00000001.cfs", [9], substituir: false));
        await outro.GravarAsync("aparelhos/a/00000001.cfs", [9], substituir: true);
        Assert.Equal([9], await armazenamento.LerAsync("aparelhos/a/00000001.cfs"));
        Assert.Equal(8, drive.Arquivos.Count);

        await outro.ExcluirAsync("aparelhos/a/00000002.cfs");
        Assert.Equal(7, (await armazenamento.ListarAsync()).Count);
    }

    [Fact]
    public async Task RenovaOAcessoQuandoExpira()
    {
        var drive = new DriveFalso();
        var armazenamento = drive.Armazenamento();
        await armazenamento.GravarAsync("a", [1], substituir: false);
        Assert.Equal(1, drive.TokensEmitidos);

        drive.ExpirarTokens();
        Assert.Equal([1], await armazenamento.LerAsync("a"));
        Assert.Equal(2, drive.TokensEmitidos);
    }

    [Fact]
    public async Task AcessoRevogadoPedeParaConectarDeNovo()
    {
        var drive = new DriveFalso { Revogado = true };
        var erro = await Assert.ThrowsAsync<GoogleDesconectadoException>(() => drive.Armazenamento().ListarAsync());
        Assert.Contains("Conecte de novo", erro.Message);
    }

    [Fact]
    public void LeAsCredenciaisNoFormatoBaixadoDoGoogleCloud()
    {
        var json = """{"installed":{"client_id":"123.apps.googleusercontent.com","project_id":"cf","client_secret":"GOCSPX-abc","redirect_uris":["http://localhost"]}}""";
        var credenciais = CredenciaisGoogle.Ler(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(new CredenciaisGoogle("123.apps.googleusercontent.com", "GOCSPX-abc"), credenciais);
        Assert.Null(CredenciaisGoogle.Ler(new MemoryStream("{}"u8.ToArray())));
    }
}

public sealed class AutorizacaoGoogleTests
{
    private static readonly CredenciaisGoogle Credenciais = new("cliente", "segredo");

    [Fact]
    public async Task ConectaAContaPeloNavegador()
    {
        var drive = new DriveFalso();
        using var http = new HttpClient(drive, disposeHandler: false);
        using var navegador = new HttpClient();
        Task? voltaDoGoogle = null;

        var conta = await AutorizacaoGoogle.ConectarAsync(Credenciais, http, endereco =>
        {
            var consulta = System.Web.HttpUtility.ParseQueryString(endereco.Query);
            Assert.Equal("accounts.google.com", endereco.Host);
            Assert.Equal(AutorizacaoGoogle.Escopos, consulta["scope"]);
            Assert.Equal("S256", consulta["code_challenge_method"]);
            Assert.Equal("offline", consulta["access_type"]);
            drive.DesafioRecebido = consulta["code_challenge"];
            var retorno = consulta["redirect_uri"]!;
            Assert.StartsWith("http://127.0.0.1:", retorno);

            // O "navegador" pede o ícone (ignorado) e depois volta do Google com o código.
            voltaDoGoogle = Task.Run(async () =>
            {
                using var icone = await navegador.GetAsync(retorno + "favicon.ico");
                Assert.Equal(HttpStatusCode.NotFound, icone.StatusCode);
                var pagina = await navegador.GetStringAsync($"{retorno}?state={consulta["state"]}&code=codigo-do-google&scope=x");
                Assert.Contains("Pronto!", pagina);
            });
            return Task.CompletedTask;
        });

        Assert.Equal(new ContaGoogle("renovacao", "pessoa@exemplo.com"), conta);
        await voltaDoGoogle!;
    }

    [Fact]
    public async Task RecusaRespostaDeOutroPedidoEAcessoNegado()
    {
        using var http = new HttpClient(new DriveFalso(), disposeHandler: false);
        using var navegador = new HttpClient();

        Task<ContaGoogle> Conectar(Func<string, string, string> resposta) => AutorizacaoGoogle.ConectarAsync(Credenciais, http, endereco =>
        {
            var consulta = System.Web.HttpUtility.ParseQueryString(endereco.Query);
            _ = navegador.GetStringAsync(consulta["redirect_uri"] + resposta(consulta["state"]!, "codigo-do-google"));
            return Task.CompletedTask;
        });

        var outro = await Assert.ThrowsAsync<RegraNegocioException>(() => Conectar((_, codigo) => $"?state=forjado&code={codigo}"));
        Assert.Contains("inválida", outro.Message);
        var negado = await Assert.ThrowsAsync<RegraNegocioException>(() => Conectar((estado, _) => $"?state={estado}&error=access_denied"));
        Assert.Contains("não foi autorizado", negado.Message);
    }

    [Fact]
    public async Task DesistirCancelaAEspera()
    {
        using var http = new HttpClient(new DriveFalso(), disposeHandler: false);
        using var cancelamento = new CancellationTokenSource();
        var espera = AutorizacaoGoogle.ConectarAsync(Credenciais, http, _ => Task.CompletedTask, cancelamento.Token);
        await cancelamento.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => espera);
    }
}
