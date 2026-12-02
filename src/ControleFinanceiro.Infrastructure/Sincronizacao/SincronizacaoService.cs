using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>Uma alteração de um registro, como vai para o armazenamento. As referências levam o Uid do outro registro.</summary>
internal sealed class Alteracao
{
    [JsonPropertyName("t")] public string Tabela { get; set; } = string.Empty;
    [JsonPropertyName("u")] public string Uid { get; set; } = string.Empty;

    /// <summary>Selo "data UTC|aparelho": decide qual alteração é a mais recente (comparado como texto).</summary>
    [JsonPropertyName("s")] public string Selo { get; set; } = string.Empty;

    [JsonPropertyName("x")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Excluir { get; set; }

    /// <summary>Reenvio de um registro que outro aparelho excluiu mas que ainda é usado aqui: volta a existir lá.</summary>
    [JsonPropertyName("r")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Restaurar { get; set; }

    /// <summary>O registro inteiro: quem nunca o viu consegue criá-lo a partir de qualquer alteração.</summary>
    [JsonPropertyName("d")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonNode?>? Dados { get; set; }

    /// <summary>Os campos que mudaram nesta alteração (só eles disputam com as alterações locais).</summary>
    [JsonPropertyName("c")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Campos { get; set; }
}

internal sealed class ArquivoAlteracoes
{
    [JsonPropertyName("v")] public int Versao { get; set; }
    [JsonPropertyName("a")] public string Aparelho { get; set; } = string.Empty;
    [JsonPropertyName("l")] public List<Alteracao> Alteracoes { get; set; } = [];
}

internal sealed record InfoAparelho(string Nome, string Plataforma);

/// <summary>Um arquivo que ainda não pôde ser lido (normalmente: ainda baixando da nuvem).</summary>
internal sealed class ArquivoIlegivelException(string mensagem) : Exception(mensagem);

/// <summary>
/// Sincronização por um armazenamento compartilhado (pasta ou Google Drive). Estrutura dos arquivos:
/// <code>
///   sincronizacao.json            sal e verificador da senha
///   aparelhos/&lt;id&gt;/aparelho.json  nome do aparelho
///   aparelhos/&lt;id&gt;/00000001.cfs   alterações (compactadas e criptografadas), nunca reescritas
/// </code>
/// Cada aparelho só grava os próprios arquivos, então nada é sobrescrito por outro aparelho. Ao sincronizar:
/// 1) as alterações anotadas pelos gatilhos viram um arquivo novo; 2) os arquivos novos dos outros aparelhos são
/// aplicados em ordem de selo, campo a campo, vencendo o mais recente.
/// </summary>
public sealed class SincronizacaoService(IDbContextFactory<AppDbContext> fabrica, IBackupService backup) : ISincronizacaoService
{
    public const string ArquivoConfiguracao = "sincronizacao.json";
    private const string ArquivoAparelho = "aparelho.json";
    private const string PastaAparelhos = "aparelhos";
    private const string Extensao = ".cfs";
    private const int VersaoFormato = 1;
    private const int AlteracoesPorArquivo = 1000;

    private static readonly string[] TabelasDeControle =
        ["SyncPendente", "SyncBase", "SyncExcluido", "SyncAlias", "SyncAdiada", "SyncRefPendente"];

    private static readonly JsonSerializerOptions JsonLegivel = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly SemaphoreSlim _trava = new(1, 1);
    private MapaSincronizacao? _mapa;

    /// <summary>Selo de tempo UTC, no mesmo formato do <c>strftime</c> dos gatilhos.</summary>
    internal static string Agora() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private MapaSincronizacao Mapa()
    {
        if (_mapa is not null) return _mapa;
        using var db = fabrica.CreateDbContext();
        return _mapa = MapaSincronizacao.Criar(db.Model);
    }

    // Fora da thread da tela: no celular, cada consulta à pasta do Drive pode levar segundos.
    public Task<bool> ExisteAsync(IArmazenamentoSync armazenamento) =>
        Task.Run(async () => (await Conteudo.ListarAsync(armazenamento)).TemConfiguracao);

    public Task<bool> AtivaAsync() => Task.Run(() =>
    {
        using var c = ConexaoSync.Abrir(fabrica);
        return c.LerEstado("Capturar") == "1" && c.LerEstado("Aparelho") is not null;
    });

    // ───────────────────────────── Criar, entrar, desativar ─────────────────────────────

    public Task<byte[]> CriarAsync(IArmazenamentoSync armazenamento, string senha, string nomeAparelho, string plataforma) => ComTrava(async () =>
    {
        ValidarSenha(senha);
        var conteudo = await Conteudo.ListarAsync(armazenamento);
        if (conteudo.TemConfiguracao)
            throw new RegraNegocioException("Já existe uma sincronização aqui. Para usá-la, entre nela com a senha.");

        // Restos de uma tentativa anterior que não chegou ao fim (sem a configuração, ninguém os usa).
        foreach (var resto in conteudo.Arquivos.Where(a => a.Caminho.StartsWith(PastaAparelhos + "/", StringComparison.Ordinal)))
            await armazenamento.ExcluirAsync(resto.Caminho);

        var (configuracao, chave) = CriptografiaSync.NovaConfiguracao(senha);
        var aparelho = Entidade.NovoUid();

        using var c = ConexaoSync.Abrir(fabrica);
        c.Iniciar();
        LimparEstado(c);
        c.GravarEstado("Aparelho", aparelho);

        // Primeiro envio: todos os registros deste aparelho.
        var selo = $"{Agora()}|{aparelho}";
        var exportacao = new Exportacao(c);
        var alteracoes = new List<Alteracao>();
        foreach (var tabela in Mapa().Tabelas.Values)
        {
            foreach (var dados in exportacao.LerTodas(tabela))
            {
                var uid = (string)dados["Uid"]!.GetValue<string>();
                dados.Remove("Uid");
                GravarBase(c, tabela.Nome, uid, dados, tabela.Colunas.ToDictionary(col => col, _ => selo));
                alteracoes.Add(new Alteracao { Tabela = tabela.Nome, Uid = uid, Selo = selo, Dados = dados, Campos = [.. tabela.Colunas] });
            }
        }

        c.GravarEstado("Capturar", "1");
        await GravarInfoAparelhoAsync(armazenamento, aparelho, nomeAparelho, plataforma);
        var gravado = await EscreverArquivosAsync(armazenamento, aparelho, chave, alteracoes, ultimo: 0);
        c.GravarEstado("UltimoArquivo", gravado.ToString(CultureInfo.InvariantCulture));
        // A configuração vai por último: só com ela a sincronização passa a existir.
        await armazenamento.GravarAsync(ArquivoConfiguracao, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(configuracao, JsonLegivel)), substituir: true);
        c.GravarEstado("UltimaSincronizacao", Agora());
        c.Confirmar();
        return chave;
    });

    public async Task<byte[]> EntrarAsync(IArmazenamentoSync armazenamento, string senha, string nomeAparelho, string plataforma)
    {
        var configuracao = await LerConfiguracaoAsync(armazenamento);
        var chave = CriptografiaSync.ChaveDaSenha(configuracao, senha);

        // Os dados deste aparelho serão substituídos: antes, uma cópia de segurança.
        await backup.CriarAsync(TipoBackup.AntesDeRestaurar);

        return await ComTrava(async () =>
        {
            var conteudo = await Conteudo.ListarAsync(armazenamento);
            var aparelho = Entidade.NovoUid();
            using var c = ConexaoSync.Abrir(fabrica);

            // Sem checagem de chave estrangeira enquanto tudo é apagado e recriado (conferida no fim).
            c.Executar("PRAGMA foreign_keys = OFF");
            try
            {
                c.Iniciar();
                LimparEstado(c);
                foreach (var tabela in Mapa().Tabelas.Keys) c.Executar($"DELETE FROM \"{tabela}\"");
                c.GravarEstado("Aparelho", aparelho);

                await AplicarRemotasAsync(c, armazenamento, conteudo, chave, aparelho);

                if (c.Consultar("PRAGMA foreign_key_check").Count > 0)
                    throw new RegraNegocioException("Os dados da sincronização estão incompletos (ainda baixando?). Tente de novo em alguns minutos.");

                c.GravarEstado("Capturar", "1");
                c.GravarEstado("UltimaSincronizacao", Agora());
                await GravarInfoAparelhoAsync(armazenamento, aparelho, nomeAparelho, plataforma);
                c.Confirmar();
            }
            finally
            {
                c.Executar("PRAGMA foreign_keys = ON");
            }

            return chave;
        });
    }

    public Task MigrarAsync(IArmazenamentoSync origem, IArmazenamentoSync destino, byte[] chave) => ComTrava(async () =>
    {
        var deOrigem = await Conteudo.ListarAsync(origem);
        CriptografiaSync.ConferirChave(await LerConfiguracaoAsync(origem), chave);

        var noDestino = await Conteudo.ListarAsync(destino);
        if (noDestino.TemConfiguracao)
            throw new RegraNegocioException("O destino já tem uma sincronização. Desative a deste aparelho e entre nela.");
        foreach (var resto in noDestino.Arquivos) await destino.ExcluirAsync(resto.Caminho);

        // A configuração vai por último: só com ela a sincronização passa a existir no destino.
        foreach (var arquivo in deOrigem.Arquivos.OrderBy(a => a.Caminho == ArquivoConfiguracao))
        {
            var bytes = await origem.LerAsync(arquivo.Caminho)
                        ?? throw new RegraNegocioException($"Não foi possível ler o arquivo {arquivo.Caminho} da sincronização.");
            await destino.GravarAsync(arquivo.Caminho, bytes, substituir: false);
        }

        return true;
    });

    public Task DesativarAsync() => ComTrava(() =>
    {
        using var c = ConexaoSync.Abrir(fabrica);
        c.Iniciar();
        LimparEstado(c);
        c.Confirmar();
        return Task.FromResult(true);
    });

    public Task<IReadOnlyList<AparelhoSincronizado>> ListarAparelhosAsync(IArmazenamentoSync armazenamento) =>
        Task.Run(() => ListarAparelhosForaDaTelaAsync(armazenamento));

    private async Task<IReadOnlyList<AparelhoSincronizado>> ListarAparelhosForaDaTelaAsync(IArmazenamentoSync armazenamento)
    {
        string? este;
        using (var c = ConexaoSync.Abrir(fabrica)) este = c.LerEstado("Aparelho");

        var conteudo = await Conteudo.ListarAsync(armazenamento);
        var aparelhos = new List<AparelhoSincronizado>();
        foreach (var id in conteudo.Aparelhos)
        {
            InfoAparelho? info = null;
            try
            {
                if (await armazenamento.LerAsync(CaminhoInfo(id)) is { } bytes) info = JsonSerializer.Deserialize<InfoAparelho>(bytes, JsonLegivel);
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
            }

            var ultimo = conteudo.Arquivos
                .Where(a => a.Caminho.StartsWith($"{PastaAparelhos}/{id}/", StringComparison.Ordinal) && a.Caminho.EndsWith(Extensao, StringComparison.Ordinal))
                .Select(a => a.Modificado).Max();
            aparelhos.Add(new AparelhoSincronizado(id, info?.Nome ?? "Aparelho", info?.Plataforma ?? string.Empty, ultimo, id == este));
        }

        return aparelhos.OrderByDescending(a => a.EsteAparelho).ThenBy(a => a.Nome).ToList();
    }

    // ───────────────────────────── Sincronizar ─────────────────────────────

    public Task<ResultadoSincronizacao> SincronizarAsync(IArmazenamentoSync armazenamento, byte[] chave) => ComTrava(async () =>
    {
        var conteudo = await Conteudo.ListarAsync(armazenamento);
        CriptografiaSync.ConferirChave(await LerConfiguracaoAsync(armazenamento), chave);

        using var c = ConexaoSync.Abrir(fabrica);
        var aparelho = c.LerEstado("Aparelho");
        if (aparelho is null || c.LerEstado("Capturar") != "1")
            throw new RegraNegocioException("A sincronização não está ativa neste aparelho.");

        if (!conteudo.Contem(CaminhoInfo(aparelho))) await GravarInfoAparelhoAsync(armazenamento, aparelho, "Aparelho", string.Empty);

        // 1) Envia o que mudou aqui. Se a gravação falhar, a transação volta e tudo fica para a próxima vez.
        c.Iniciar();
        var locais = ColetarLocais(c, aparelho);
        if (locais.Count > 0)
        {
            // O último número vem da listagem e também do que este aparelho já gravou (a listagem pode vir incompleta).
            var ultimo = Math.Max(conteudo.UltimoNumero(aparelho), int.TryParse(c.LerEstado("UltimoArquivo"), out var u) ? u : 0);
            var gravado = await EscreverArquivosAsync(armazenamento, aparelho, chave, locais, ultimo);
            c.GravarEstado("UltimoArquivo", gravado.ToString(CultureInfo.InvariantCulture));
        }
        c.Confirmar();

        // 2) Aplica o que mudou nos outros aparelhos.
        c.Iniciar();
        var (recebidas, conflitos, adiadas) = await AplicarRemotasAsync(c, armazenamento, conteudo, chave, aparelho);
        c.GravarEstado("UltimaSincronizacao", Agora());
        c.Confirmar();

        return new ResultadoSincronizacao(locais.Count, recebidas, conflitos, adiadas);
    });

    /// <summary>Transforma as anotações dos gatilhos em alterações (só os campos que mudaram desde a última sincronização).</summary>
    private List<Alteracao> ColetarLocais(ConexaoSync c, string aparelho)
    {
        var mapa = Mapa();
        var exportacao = new Exportacao(c);
        var alteracoes = new List<Alteracao>();
        Reconciliar(c, mapa);

        foreach (var p in c.Consultar("SELECT \"Tabela\", \"Uid\", \"AlteradoEm\", \"Excluido\" FROM \"SyncPendente\" ORDER BY \"AlteradoEm\""))
        {
            if (!mapa.Tabelas.TryGetValue((string)p[0]!, out var tabela)) continue;
            var uid = (string)p[1]!;
            var selo = $"{(string)p[2]!}|{aparelho}";
            var dados = exportacao.Ler(tabela, uid);
            var anterior = LerBase(c, tabela.Nome, uid);
            var restaurar = Convert.ToInt64(p[3]) == 2;

            if (dados is null)
            {
                // Excluído aqui. Se nunca foi enviado, os outros aparelhos nem o conhecem.
                if (anterior is null) continue;
                c.Executar("DELETE FROM \"SyncBase\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela.Nome), ("$u", uid));
                RegistrarExclusao(c, tabela.Nome, uid, selo);
                alteracoes.Add(new Alteracao { Tabela = tabela.Nome, Uid = uid, Selo = selo, Excluir = true });
                continue;
            }

            var tempos = anterior?.Tempos ?? new Dictionary<string, string>();
            var mudados = tabela.Colunas
                .Where(col => anterior is null || !MesmoValor(anterior.Dados.GetValueOrDefault(col), dados.GetValueOrDefault(col)))
                .ToList();
            if (mudados.Count == 0) continue;

            foreach (var col in mudados) tempos[col] = selo;
            GravarBase(c, tabela.Nome, uid, dados, tempos);
            c.Executar("DELETE FROM \"SyncExcluido\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela.Nome), ("$u", uid));
            alteracoes.Add(new Alteracao { Tabela = tabela.Nome, Uid = uid, Selo = selo, Dados = dados, Campos = mudados, Restaurar = restaurar });
        }

        c.Executar("DELETE FROM \"SyncPendente\"");
        return alteracoes;
    }

    /// <summary>
    /// Conferência completa (barata: só os Uids): o que já foi enviado mas não existe mais aqui vira exclusão, e o que
    /// existe aqui mas nunca foi enviado vira registro novo — mesmo que os gatilhos não tenham anotado (ex.: o Uid
    /// regravado numa edição na versão 1.6.0). Assim a sincronização se corrige sozinha.
    /// </summary>
    private static void Reconciliar(ConexaoSync c, MapaSincronizacao mapa)
    {
        var agora = Agora();
        foreach (var tabela in mapa.Tabelas.Keys)
        {
            var noBanco = c.Consultar($"SELECT \"Uid\" FROM \"{tabela}\"").Select(l => (string)l[0]!).ToHashSet(StringComparer.Ordinal);
            var naBase = c.Consultar("SELECT \"Uid\" FROM \"SyncBase\" WHERE \"Tabela\" = $t", ("$t", tabela))
                .Select(l => (string)l[0]!).ToHashSet(StringComparer.Ordinal);
            var pendentes = c.Consultar("SELECT \"Uid\" FROM \"SyncPendente\" WHERE \"Tabela\" = $t", ("$t", tabela))
                .Select(l => (string)l[0]!).ToHashSet(StringComparer.Ordinal);

            foreach (var uid in naBase.Except(noBanco).Concat(noBanco.Except(naBase)).Where(u => !pendentes.Contains(u)))
            {
                c.Executar("INSERT INTO \"SyncPendente\" (\"Tabela\", \"Uid\", \"Excluido\", \"AlteradoEm\") VALUES ($t, $u, $x, $s)",
                    ("$t", tabela), ("$u", uid), ("$x", noBanco.Contains(uid) ? 0 : 1), ("$s", agora));
            }
        }
    }

    // ───────────────────────────── Aplicar alterações dos outros ─────────────────────────────

    private async Task<(int Recebidas, int Conflitos, int Adiadas)> AplicarRemotasAsync(
        ConexaoSync c, IArmazenamentoSync armazenamento, Conteudo conteudo, byte[] chave, string aparelho)
    {
        var lote = new List<Alteracao>();
        var lidos = new Dictionary<string, int>();

        foreach (var outro in conteudo.Aparelhos.Where(a => a != aparelho))
        {
            var lido = int.TryParse(c.LerEstado($"Lido:{outro}"), out var n) ? n : 0;
            var pendentes = conteudo.ArquivosDoAparelho(outro).Where(a => a.Numero > lido).ToList();
            // Baixa vários ao mesmo tempo (na conta do Google, cada arquivo é um pedido pela internet: um por vez, entrar
            // num aparelho novo levava minutos); a aplicação continua na ordem.
            var baixando = BaixarEmParalelo(armazenamento, pendentes.Select(p => p.Caminho));
            foreach (var (numero, caminho) in pendentes)
            {
                // Os arquivos de cada aparelho são numerados em sequência. Se falta um na listagem (a nuvem ainda não
                // mostrou), para aqui: o resto espera a próxima vez, senão o que falta seria pulado para sempre.
                if (numero != (lidos.TryGetValue(outro, out var anterior) ? anterior : lido) + 1) break;
                try
                {
                    var baixado = await baixando[caminho];
                    if (baixado.Erro is { } erro) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(erro);
                    var bytes = baixado.Bytes ?? throw new ArquivoIlegivelException("Arquivo sumiu.");
                    var arquivo = CriptografiaSync.DecifrarJson<ArquivoAlteracoes>(chave, bytes);
                    if (arquivo.Versao > VersaoFormato)
                        throw new RegraNegocioException("Outro aparelho usa uma versão mais nova do aplicativo. Atualize este aparelho para sincronizar.");
                    lote.AddRange(arquivo.Alteracoes);
                    lidos[outro] = numero;
                }
                catch (Exception e) when (e is IOException or ArquivoIlegivelException)
                {
                    // Provavelmente ainda chegando pela nuvem: os próximos deste aparelho ficam para a próxima vez.
                    break;
                }
            }
        }

        // Alterações que esperavam algo que ainda não tinha chegado.
        foreach (var linha in c.Consultar("SELECT \"Dados\" FROM \"SyncAdiada\" ORDER BY \"Id\""))
            lote.Add(JsonSerializer.Deserialize<Alteracao>((string)linha[0]!, JsonSync.Opcoes)!);
        c.Executar("DELETE FROM \"SyncAdiada\"");

        var aplicacao = new Aplicacao(c, Mapa(), lote);
        var resultado = aplicacao.Aplicar();

        foreach (var (outro, numero) in lidos) c.GravarEstado($"Lido:{outro}", numero.ToString(CultureInfo.InvariantCulture));
        return resultado;
    }


    private const int DownloadsSimultaneos = 6;

    /// <summary>Começa a baixar os arquivos, até <see cref="DownloadsSimultaneos"/> por vez; o erro de cada um fica no resultado.</summary>
    private static Dictionary<string, Task<(byte[]? Bytes, Exception? Erro)>> BaixarEmParalelo(
        IArmazenamentoSync armazenamento, IEnumerable<string> caminhos)
    {
        var vagas = new SemaphoreSlim(DownloadsSimultaneos);
        return caminhos.Distinct().ToDictionary(caminho => caminho, async caminho =>
        {
            await vagas.WaitAsync();
            try
            {
                return ((byte[]?)await armazenamento.LerAsync(caminho), (Exception?)null);
            }
            catch (Exception ex)
            {
                return (null, ex);
            }
            finally
            {
                vagas.Release();
            }
        });
    }

    /// <summary>Aplica um lote de alterações recebidas dentro da transação aberta.</summary>
    private sealed class Aplicacao(ConexaoSync c, MapaSincronizacao mapa, List<Alteracao> lote)
    {
        private readonly Dictionary<(string, string), long> _ids = [];
        private readonly Dictionary<(string, string), string> _alias = [];
        private readonly List<(string Tabela, string Uid, ReferenciaSync Ref, string UidRef)> _referencias = [];
        private readonly HashSet<(string, string)> _noLote = lote.Where(a => !a.Excluir).Select(a => (a.Tabela, a.Uid)).ToHashSet();
        private int _recebidas, _conflitos, _adiadas;

        public (int, int, int) Aplicar()
        {
            if (lote.Count == 0 && !TemReferenciasPendentes()) return (0, 0, 0);

            c.GravarEstado("Capturar", "0");
            c.Executar("PRAGMA defer_foreign_keys = ON");

            foreach (var alteracao in lote.OrderBy(a => a.Selo, StringComparer.Ordinal))
            {
                if (!mapa.Tabelas.TryGetValue(alteracao.Tabela, out var tabela)) continue;
                if (alteracao.Excluir) Excluir(tabela, alteracao);
                else Gravar(tabela, alteracao);
            }

            ResolverReferencias();
            c.GravarEstado("Capturar", "1");
            return (_recebidas, _conflitos, _adiadas);
        }

        private bool TemReferenciasPendentes() => Convert.ToInt64(c.Escalar("SELECT COUNT(*) FROM \"SyncRefPendente\"")) > 0;

        private string UidLocal(string tabela, string uid)
        {
            if (_alias.TryGetValue((tabela, uid), out var local)) return local;
            local = c.Escalar("SELECT \"UidLocal\" FROM \"SyncAlias\" WHERE \"Tabela\" = $t AND \"UidRemoto\" = $u", ("$t", tabela), ("$u", uid)) as string ?? uid;
            return _alias[(tabela, uid)] = local;
        }

        private long? IdLocal(string tabela, string uid)
        {
            if (_ids.TryGetValue((tabela, uid), out var id)) return id;
            if (c.Escalar($"SELECT \"Id\" FROM \"{tabela}\" WHERE \"Uid\" = $u", ("$u", uid)) is not long encontrado) return null;
            return _ids[(tabela, uid)] = encontrado;
        }

        private void Excluir(TabelaSync tabela, Alteracao alteracao)
        {
            var uid = UidLocal(tabela.Nome, alteracao.Uid);
            // A exclusão vence as alterações (mesmo as mais recentes): o que foi excluído num aparelho some de todos.
            if (IdLocal(tabela.Nome, uid) is { } id)
            {
                try
                {
                    // Checagem imediata nesta exclusão: um registro ainda usado aqui falha já, e não no fim da transação.
                    c.Executar("PRAGMA defer_foreign_keys = OFF");
                    c.Executar($"DELETE FROM \"{tabela.Nome}\" WHERE \"Id\" = $id", ("$id", id));
                }
                catch (SqliteException e) when (e.SqliteErrorCode == 19)
                {
                    // Ainda é usado por registros daqui (ex.: conta com lançamentos novos): fica, e é reenviado
                    // inteiro como "restauração" (Excluido = 2), que os outros aparelhos aceitam mesmo já tendo excluído.
                    _conflitos++;
                    c.Executar("DELETE FROM \"SyncBase\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela.Nome), ("$u", uid));
                    c.Executar("INSERT OR REPLACE INTO \"SyncPendente\" (\"Tabela\", \"Uid\", \"Excluido\", \"AlteradoEm\") VALUES ($t, $u, 2, $s)",
                        ("$t", tabela.Nome), ("$u", uid), ("$s", Agora()));
                    return;
                }
                finally
                {
                    c.Executar("PRAGMA defer_foreign_keys = ON");
                }

                _ids.Clear(); // a exclusão pode ter levado outros registros junto (cascata)
                c.Executar("DELETE FROM \"SyncBase\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela.Nome), ("$u", uid));
                _recebidas++;
            }

            RegistrarExclusao(c, tabela.Nome, uid, alteracao.Selo);
        }

        private void Gravar(TabelaSync tabela, Alteracao alteracao)
        {
            var dados = alteracao.Dados ?? [];
            var campos = alteracao.Campos ?? [.. dados.Keys];
            var uid = UidLocal(tabela.Nome, alteracao.Uid);
            var id = IdLocal(tabela.Nome, uid);

            // Referência obrigatória a algo que não existe aqui nem chegou agora: espera a próxima sincronização.
            foreach (var r in tabela.Referencias.Values.Where(r => !r.AceitaNulo))
            {
                if (dados.GetValueOrDefault(r.Coluna) is not JsonValue v || !v.TryGetValue<string>(out var uidRef)) continue;
                if (IdLocal(r.TabelaRef, UidLocal(r.TabelaRef, uidRef)) is null && !_noLote.Contains((r.TabelaRef, uidRef)))
                {
                    c.Executar("INSERT INTO \"SyncAdiada\" (\"Dados\") VALUES ($d)", ("$d", JsonSerializer.Serialize(alteracao, JsonSync.Opcoes)));
                    _adiadas++;
                    return;
                }
            }

            if (id is null)
            {
                // Já excluído aqui: só volta se for uma restauração (registro que o outro aparelho ainda usa).
                if (!alteracao.Restaurar && c.Escalar("SELECT 1 FROM \"SyncExcluido\" WHERE \"Tabela\" = $t AND \"Uid\" = $u",
                        ("$t", tabela.Nome), ("$u", uid)) is not null) return;

                var colunas = tabela.Colunas.Where(dados.ContainsKey).ToList();
                var parametros = new List<(string, object?)> { ("$uid", uid) };
                parametros.AddRange(colunas.Select((col, i) => ($"$p{i}", (object?)Valor(tabela, col, dados[col], uid))));
                var sql = $"INSERT INTO \"{tabela.Nome}\" (\"Uid\"{string.Concat(colunas.Select(col => $", \"{col}\""))}) " +
                          $"VALUES ($uid{string.Concat(colunas.Select((_, i) => $", $p{i}"))})";
                try
                {
                    c.Executar(sql, [.. parametros]);
                }
                catch (SqliteException e) when (e.SqliteErrorCode == 19 && Equivalente(tabela, colunas, parametros) is { } existente)
                {
                    // Criado nos dois aparelhos (ex.: a mesma categoria): passa a ser um só registro.
                    _referencias.RemoveAll(r => r.Tabela == tabela.Nome && r.Uid == uid);
                    c.Executar("INSERT OR REPLACE INTO \"SyncAlias\" (\"Tabela\", \"UidRemoto\", \"UidLocal\") VALUES ($t, $r, $l)",
                        ("$t", tabela.Nome), ("$r", alteracao.Uid), ("$l", existente));
                    _alias[(tabela.Nome, alteracao.Uid)] = existente;
                    Gravar(tabela, alteracao);
                    return;
                }

                _ids[(tabela.Nome, uid)] = Convert.ToInt64(c.Escalar("SELECT last_insert_rowid()"));
                c.Executar("DELETE FROM \"SyncExcluido\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela.Nome), ("$u", uid));
                var tempos = colunas.ToDictionary(col => col, col => campos.Contains(col) ? alteracao.Selo : string.Empty);
                GravarBase(c, tabela.Nome, uid, Copia(dados, colunas), tempos);
                _recebidas++;
                return;
            }

            // Já existe: cada campo alterado lá entra se for mais recente que a última alteração dele aqui.
            var anterior = LerBase(c, tabela.Nome, uid) ?? new Base([], []);
            var aplicar = new List<string>();
            foreach (var col in campos.Where(col => tabela.Colunas.Contains(col) && dados.ContainsKey(col)))
            {
                var local = anterior.Tempos.GetValueOrDefault(col) ?? string.Empty;
                if (string.CompareOrdinal(alteracao.Selo, local) > 0)
                {
                    aplicar.Add(col);
                    anterior.Dados[col] = dados[col]?.DeepClone();
                    anterior.Tempos[col] = alteracao.Selo;
                }
                else if (!MesmoValor(anterior.Dados.GetValueOrDefault(col), dados[col]))
                {
                    _conflitos++;
                }
            }

            if (aplicar.Count == 0) return;

            var sets = aplicar.Select((col, i) => ($"\"{col}\" = $p{i}", ($"$p{i}", (object?)Valor(tabela, col, dados[col], uid)))).ToList();
            c.Executar($"UPDATE \"{tabela.Nome}\" SET {string.Join(", ", sets.Select(s => s.Item1))} WHERE \"Id\" = $id",
                [.. sets.Select(s => s.Item2), ("$id", id)]);
            GravarBase(c, tabela.Nome, uid, anterior.Dados, anterior.Tempos);
            _recebidas++;
        }

        /// <summary>Valor para o banco; referência vira o Id local (ou fica para depois, se o registro ainda não existir).</summary>
        private object? Valor(TabelaSync tabela, string coluna, JsonNode? valor, string uid)
        {
            if (!tabela.Referencias.TryGetValue(coluna, out var r)) return ValorDoBanco(valor);
            if (valor is not JsonValue v || !v.TryGetValue<string>(out var uidRef)) return null;

            uidRef = UidLocal(r.TabelaRef, uidRef);
            if (IdLocal(r.TabelaRef, uidRef) is { } id) return id;

            _referencias.Add((tabela.Nome, uid, r, uidRef));
            return r.AceitaNulo ? null : 0L; // a chave estrangeira só é conferida no fim da transação
        }

        /// <summary>Registro daqui com a mesma chave única (ex.: categoria de mesmo tipo e nome), se houver.</summary>
        private string? Equivalente(TabelaSync tabela, List<string> colunas, List<(string Nome, object? Valor)> parametros)
        {
            foreach (var chave in tabela.ChavesUnicas.Where(k => k.All(colunas.Contains)))
            {
                var filtro = chave.Select(col => $"\"{col}\" IS {parametros[colunas.IndexOf(col) + 1].Nome}");
                var uid = c.Escalar($"SELECT \"Uid\" FROM \"{tabela.Nome}\" WHERE {string.Join(" AND ", filtro)}",
                    [.. chave.Select(col => parametros[colunas.IndexOf(col) + 1])]) as string;
                if (uid is not null) return uid;
            }

            return null;
        }

        /// <summary>Referências a registros que chegaram depois (no mesmo lote ou em sincronizações anteriores).</summary>
        private void ResolverReferencias()
        {
            foreach (var p in c.Consultar("SELECT \"Tabela\", \"Uid\", \"Coluna\", \"TabelaRef\", \"UidRef\" FROM \"SyncRefPendente\""))
            {
                if (mapa.Tabelas.TryGetValue((string)p[0]!, out var tabela) && tabela.Referencias.TryGetValue((string)p[2]!, out var r))
                    _referencias.Add((tabela.Nome, (string)p[1]!, r, (string)p[4]!));
            }

            c.Executar("DELETE FROM \"SyncRefPendente\"");

            foreach (var (tabela, uid, r, uidRef) in _referencias)
            {
                if (IdLocal(tabela, uid) is not { } id) continue; // o próprio registro não existe mais
                if (IdLocal(r.TabelaRef, UidLocal(r.TabelaRef, uidRef)) is { } idRef)
                {
                    c.Executar($"UPDATE \"{tabela}\" SET \"{r.Coluna}\" = $r WHERE \"Id\" = $id", ("$r", idRef), ("$id", id));
                }
                else if (r.AceitaNulo)
                {
                    c.Executar("INSERT OR REPLACE INTO \"SyncRefPendente\" (\"Tabela\", \"Uid\", \"Coluna\", \"TabelaRef\", \"UidRef\") VALUES ($t, $u, $c, $tr, $ur)",
                        ("$t", tabela), ("$u", uid), ("$c", r.Coluna), ("$tr", r.TabelaRef), ("$ur", uidRef));
                }
                else
                {
                    throw new RegraNegocioException("Os dados da sincronização estão incompletos (ainda baixando?). Tente de novo em alguns minutos.");
                }
            }
        }
    }

    // ───────────────────────────── Leitura dos registros daqui ─────────────────────────────

    /// <summary>Lê registros do banco como na pasta: referências trocadas pelo Uid do registro apontado.</summary>
    private sealed class Exportacao(ConexaoSync c)
    {
        private readonly Dictionary<string, Dictionary<long, string>> _uids = [];

        public Dictionary<string, JsonNode?>? Ler(TabelaSync tabela, string uid) =>
            Ler(tabela, $"SELECT * FROM \"{tabela.Nome}\" WHERE \"Uid\" = $u", ("$u", uid)).FirstOrDefault();

        public IEnumerable<Dictionary<string, JsonNode?>> LerTodas(TabelaSync tabela) =>
            Ler(tabela, $"SELECT * FROM \"{tabela.Nome}\" ORDER BY \"Id\"", incluirUid: true);

        private List<Dictionary<string, JsonNode?>> Ler(TabelaSync tabela, string sql, (string, object?) parametro = default, bool incluirUid = false)
        {
            using var comando = parametro.Item1 is null ? c.Comando(sql) : c.Comando(sql, parametro);
            using var leitor = comando.ExecuteReader();
            var linhas = new List<Dictionary<string, JsonNode?>>();
            while (leitor.Read())
            {
                var linha = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
                if (incluirUid) linha["Uid"] = JsonValue.Create(leitor.GetString(leitor.GetOrdinal("Uid")));
                foreach (var col in tabela.Colunas)
                {
                    var i = leitor.GetOrdinal(col);
                    var valor = leitor.IsDBNull(i) ? null : leitor.GetValue(i);
                    linha[col] = tabela.Referencias.TryGetValue(col, out var r)
                        ? valor is null ? null : JsonValue.Create(UidDoId(r.TabelaRef, Convert.ToInt64(valor)))
                        : ParaJson(valor);
                }

                linhas.Add(linha);
            }

            return linhas;
        }

        private string? UidDoId(string tabela, long id)
        {
            if (!_uids.TryGetValue(tabela, out var mapa))
            {
                mapa = c.Consultar($"SELECT \"Id\", \"Uid\" FROM \"{tabela}\"").ToDictionary(l => (long)l[0]!, l => (string)l[1]!);
                _uids[tabela] = mapa;
            }

            return mapa.GetValueOrDefault(id); // apontando para algo que não existe mais: vai como vazio
        }
    }

    // ───────────────────────────── Apoio ─────────────────────────────

    private sealed record Base(Dictionary<string, JsonNode?> Dados, Dictionary<string, string> Tempos);

    private static Base? LerBase(ConexaoSync c, string tabela, string uid)
    {
        var linha = c.Consultar("SELECT \"Dados\", \"Tempos\" FROM \"SyncBase\" WHERE \"Tabela\" = $t AND \"Uid\" = $u", ("$t", tabela), ("$u", uid))
            .FirstOrDefault();
        if (linha is null) return null;
        return new Base(
            JsonSerializer.Deserialize<Dictionary<string, JsonNode?>>((string)linha[0]!, JsonSync.Opcoes)!,
            JsonSerializer.Deserialize<Dictionary<string, string>>((string)linha[1]!, JsonSync.Opcoes)!);
    }

    private static void GravarBase(ConexaoSync c, string tabela, string uid, Dictionary<string, JsonNode?> dados, Dictionary<string, string> tempos) =>
        c.Executar("INSERT OR REPLACE INTO \"SyncBase\" (\"Tabela\", \"Uid\", \"Dados\", \"Tempos\") VALUES ($t, $u, $d, $m)",
            ("$t", tabela), ("$u", uid), ("$d", JsonSerializer.Serialize(dados, JsonSync.Opcoes)), ("$m", JsonSerializer.Serialize(tempos, JsonSync.Opcoes)));

    private static void RegistrarExclusao(ConexaoSync c, string tabela, string uid, string selo) =>
        c.Executar("""
            INSERT INTO "SyncExcluido" ("Tabela", "Uid", "Em") VALUES ($t, $u, $s)
            ON CONFLICT ("Tabela", "Uid") DO UPDATE SET "Em" = max("Em", excluded."Em")
            """, ("$t", tabela), ("$u", uid), ("$s", selo));

    private static Dictionary<string, JsonNode?> Copia(Dictionary<string, JsonNode?> dados, IEnumerable<string> colunas) =>
        colunas.ToDictionary(col => col, col => dados[col]?.DeepClone(), StringComparer.Ordinal);

    private static bool MesmoValor(JsonNode? a, JsonNode? b) => (a?.ToJsonString() ?? "null") == (b?.ToJsonString() ?? "null");

    private static JsonNode? ParaJson(object? valor) => valor switch
    {
        null => null,
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        string s => JsonValue.Create(s),
        byte[] b => JsonValue.Create(Convert.ToBase64String(b)),
        _ => JsonValue.Create(Convert.ToString(valor, CultureInfo.InvariantCulture)),
    };

    private static object? ValorDoBanco(JsonNode? valor) => valor switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.TryGetValue<long>(out var l) ? l : v.GetValue<double>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.True => 1L,
        JsonValue v when v.GetValueKind() == JsonValueKind.False => 0L,
        _ => valor.ToJsonString(),
    };


    private static void LimparEstado(ConexaoSync c)
    {
        foreach (var tabela in TabelasDeControle) c.Executar($"DELETE FROM \"{tabela}\"");
        c.Executar("DELETE FROM \"SyncEstado\"");
        c.GravarEstado("Capturar", "0");
    }

    private static void ValidarSenha(string senha)
    {
        if (string.IsNullOrWhiteSpace(senha) || senha.Length < 6)
            throw new RegraNegocioException("A senha da sincronização precisa ter pelo menos 6 caracteres.");
    }

    private static async Task<ConfiguracaoPasta> LerConfiguracaoAsync(IArmazenamentoSync armazenamento)
    {
        var bytes = await armazenamento.LerAsync(ArquivoConfiguracao)
                    ?? throw new RegraNegocioException("Não há uma sincronização do Controle Financeiro aqui.");
        try
        {
            return JsonSerializer.Deserialize<ConfiguracaoPasta>(bytes, JsonLegivel)
                   ?? throw new RegraNegocioException("A configuração da sincronização está danificada.");
        }
        catch (JsonException)
        {
            throw new RegraNegocioException("A configuração da sincronização está danificada.");
        }
    }

    private static string CaminhoInfo(string aparelho) => $"{PastaAparelhos}/{aparelho}/{ArquivoAparelho}";

    private static Task GravarInfoAparelhoAsync(IArmazenamentoSync armazenamento, string aparelho, string nome, string plataforma) =>
        armazenamento.GravarAsync(CaminhoInfo(aparelho),
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new InfoAparelho(nome, plataforma), JsonLegivel)), substituir: true);

    /// <summary>Grava as alterações em arquivos novos, numerados a partir do último (nunca reescreve um existente).</summary>
    private static async Task<int> EscreverArquivosAsync(IArmazenamentoSync armazenamento, string aparelho, byte[] chave, List<Alteracao> alteracoes, int ultimo)
    {
        var numero = ultimo;
        foreach (var parte in alteracoes.Chunk(AlteracoesPorArquivo))
        {
            numero++;
            var conteudo = new ArquivoAlteracoes { Versao = VersaoFormato, Aparelho = aparelho, Alteracoes = [.. parte] };
            var caminho = $"{PastaAparelhos}/{aparelho}/{numero.ToString("D8", CultureInfo.InvariantCulture)}{Extensao}";
            await armazenamento.GravarAsync(caminho, CriptografiaSync.CifrarJson(chave, conteudo), substituir: false);
        }

        return numero;
    }

    /// <summary>O que há no armazenamento, organizado por aparelho.</summary>
    private sealed class Conteudo(IReadOnlyList<ArquivoSync> arquivos)
    {
        public IReadOnlyList<ArquivoSync> Arquivos { get; } = arquivos;

        public static async Task<Conteudo> ListarAsync(IArmazenamentoSync armazenamento) => new(await armazenamento.ListarAsync());

        public bool Contem(string caminho) => Arquivos.Any(a => a.Caminho == caminho);

        public bool TemConfiguracao => Contem(ArquivoConfiguracao);

        private IEnumerable<(string Aparelho, string Nome, string Caminho)> DosAparelhos() =>
            Arquivos.Select(a => (Partes: a.Caminho.Split('/'), a.Caminho))
                .Where(a => a.Partes.Length == 3 && a.Partes[0] == PastaAparelhos)
                .Select(a => (a.Partes[1], a.Partes[2], a.Caminho));

        public IEnumerable<string> Aparelhos => DosAparelhos().Select(a => a.Aparelho).Distinct();

        public IEnumerable<(int Numero, string Caminho)> ArquivosDoAparelho(string aparelho) =>
            DosAparelhos()
                .Where(a => a.Aparelho == aparelho && a.Nome.EndsWith(Extensao, StringComparison.Ordinal))
                .Select(a => (Numero: int.TryParse(a.Nome[..^Extensao.Length], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0, a.Caminho))
                .Where(a => a.Numero > 0)
                .OrderBy(a => a.Numero);

        public int UltimoNumero(string aparelho) => ArquivosDoAparelho(aparelho).Select(a => a.Numero).DefaultIfEmpty(0).Max();
    }

    private async Task<T> ComTrava<T>(Func<Task<T>> acao)
    {
        await _trava.WaitAsync();
        try
        {
            return await Task.Run(acao);
        }
        finally
        {
            _trava.Release();
        }
    }
}
