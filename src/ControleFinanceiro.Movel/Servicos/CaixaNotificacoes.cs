using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Notificacoes;

namespace ControleFinanceiro.Movel.Servicos;

public enum SituacaoNotificacao { Nova, Lancada, Ignorada }

/// <summary>Uma movimentação lida de uma notificação de banco, esperando ser conferida e lançada.</summary>
public sealed class NotificacaoBancaria
{
    public string Chave { get; set; } = string.Empty;
    public string Pacote { get; set; } = string.Empty;
    public string App { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public DateTime RecebidaEm { get; set; }
    public decimal Valor { get; set; }
    public TipoTransacao Tipo { get; set; }
    public string Descricao { get; set; } = string.Empty;
    public string? FinalCartao { get; set; }
    public SituacaoNotificacao Situacao { get; set; }

    /// <summary>Lançada sozinha (banco confiável), sem passar pela conferência.</summary>
    public bool Automatica { get; set; }

    /// <summary>A transação criada no lançamento automático (para desfazer).</summary>
    public int? TransacaoId { get; set; }

    /// <summary>Lançada sozinha e já conferida (categoria confirmada ou trocada).</summary>
    public bool Revisada { get; set; }
}

/// <summary>Um app de banco já visto, com a opção de lançar sozinho.</summary>
public sealed record AppBanco(string Pacote, string App, bool Confiavel, bool TemOrigem);

/// <summary>Conta ou cartão usado da última vez para um app de banco (sugerido nas próximas).</summary>
public sealed record OrigemLembrada(int? ContaId, int? CartaoId);

/// <summary>
/// As notificações de bancos captadas pelo serviço do Android, guardadas em <c>notificacoes-bancos.json</c> na pasta
/// privada do aplicativo. Só ficam aqui as que parecem movimentação (as outras notificações nem são gravadas); as
/// conferidas somem depois de 30 dias. O serviço e as telas rodam no mesmo processo: uma trava basta.
/// </summary>
public static class CaixaNotificacoes
{
    private static readonly object Trava = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private static readonly TimeSpan Guardar = TimeSpan.FromDays(30);

    private sealed class Arquivo
    {
        public List<NotificacaoBancaria> Itens { get; set; } = [];
        public Dictionary<string, OrigemLembrada> Origens { get; set; } = [];

        /// <summary>Apps de banco marcados para lançar sozinho.</summary>
        public List<string> Confiaveis { get; set; } = [];

        /// <summary>Nome de cada app já visto (para a lista de bancos, mesmo depois que as notificações antigas saem).</summary>
        public Dictionary<string, string> NomesApps { get; set; } = [];
    }

    /// <summary>Chegou (ou foi conferida) uma notificação. Disparado na thread de quem gravou.</summary>
    public static event Action? Mudou;

    private static string Caminho(string pasta) => Path.Combine(pasta, "notificacoes-bancos.json");

    /// <summary>
    /// Chamado pelo serviço do Android a cada notificação: se for movimentação, guarda (sem repetir a mesma
    /// notificação, que os apps às vezes atualizam). Devolve a movimentação guardada, ou nulo.
    /// </summary>
    public static NotificacaoBancaria? Registrar(string pasta, string pacote, string app, string? titulo, string? texto, DateTime quando)
    {
        if (LeitorNotificacaoBancaria.Ler(titulo, texto) is not { } lida) return null;
        app = NomesBancos.Amigavel(pacote, app);

        var conteudo = $"{titulo?.Trim()} — {texto?.Trim()}".Trim(' ', '—');
        // A hora entra na chave: dois Pix do mesmo valor têm o mesmo texto ("Você fez uma transação Pix de R$ 25,00"), e
        // lançar, ignorar ou desfazer um não pode mexer no outro.
        var chave = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{pacote}|{conteudo}|{quando:O}")))[..24];
        NotificacaoBancaria nova;
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            // A mesma notificação de novo (atualizada pelo app) em até 10 minutos: é a mesma movimentação.
            if (arquivo.Itens.Any(i => i.Pacote == pacote && i.Texto == conteudo && Math.Abs((i.RecebidaEm - quando).TotalMinutes) < 10)) return null;

            nova = new NotificacaoBancaria
            {
                Chave = chave, Pacote = pacote, App = app, Texto = conteudo, RecebidaEm = quando,
                Valor = lida.Valor, Tipo = lida.Tipo, Descricao = lida.Descricao, FinalCartao = lida.FinalCartao,
            };
            arquivo.Itens.Add(nova);
            arquivo.NomesApps[pacote] = app;
            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
        return nova;
    }

    // ---------- Diagnóstico: o último aviso lido pelo serviço ----------

    /// <summary>O último aviso que o serviço leu (de qualquer app): só o nome do app, a hora e se parecia movimentação.</summary>
    public sealed record AvisoLido(string App, DateTime Em, bool Movimentacao);

    private static string CaminhoUltimaLida(string pasta) => Path.Combine(pasta, "ultimo-aviso-lido.json");

    public static void RegistrarLida(string pasta, string app, bool movimentacao, DateTime quando)
    {
        try
        {
            // Notificação antiga relida da barra não muda "o último lido".
            if (UltimaLida(pasta) is { } anterior && anterior.Em > quando) return;
            File.WriteAllText(CaminhoUltimaLida(pasta), JsonSerializer.Serialize(new AvisoLido(app, quando, movimentacao), Json));
        }
        catch (IOException)
        {
        }
    }

    public static AvisoLido? UltimaLida(string pasta)
    {
        try
        {
            var caminho = CaminhoUltimaLida(pasta);
            return File.Exists(caminho) ? JsonSerializer.Deserialize<AvisoLido>(File.ReadAllText(caminho), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    // ---------- Bancos confiáveis (lançar sozinho) ----------

    public static bool Confiavel(string pasta, string pacote)
    {
        lock (Trava)
        {
            return Ler(pasta).Confiaveis.Contains(pacote);
        }
    }

    public static void DefinirConfiavel(string pasta, string pacote, bool confiavel)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            arquivo.Confiaveis.Remove(pacote);
            if (confiavel) arquivo.Confiaveis.Add(pacote);
            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
    }

    /// <summary>Os apps de banco que já avisaram alguma movimentação.</summary>
    public static IReadOnlyList<AppBanco> Apps(string pasta)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            var nomes = new Dictionary<string, string>(arquivo.NomesApps);
            foreach (var item in arquivo.Itens) nomes.TryAdd(item.Pacote, item.App);
            return nomes
                .Select(n => new AppBanco(n.Key, n.Value, arquivo.Confiaveis.Contains(n.Key), arquivo.Origens.ContainsKey(n.Key)))
                .OrderBy(a => a.App, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    /// <summary>Lançadas sozinhas nos últimos 30 dias (para revisar ou desfazer).</summary>
    public static IReadOnlyList<NotificacaoBancaria> LancadasAutomaticamente(string pasta)
    {
        lock (Trava)
        {
            return Ler(pasta).Itens.Where(i => i is { Situacao: SituacaoNotificacao.Lancada, Automatica: true })
                .OrderByDescending(i => i.RecebidaEm).ToList();
        }
    }

    /// <summary>Lançadas sozinhas que ainda não foram conferidas (a faixa "para revisar").</summary>
    public static IReadOnlyList<NotificacaoBancaria> ParaRevisar(string pasta)
    {
        lock (Trava)
        {
            return Ler(pasta).Itens.Where(i => i is { Situacao: SituacaoNotificacao.Lancada, Automatica: true, Revisada: false })
                .OrderByDescending(i => i.RecebidaEm).ToList();
        }
    }

    public static void MarcarRevisada(string pasta, string chave)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            foreach (var item in arquivo.Itens.Where(i => i.Chave == chave)) item.Revisada = true;
            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
    }

    public static void MarcarAutomatica(string pasta, string chave, int transacaoId)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            foreach (var item in arquivo.Itens.Where(i => i.Chave == chave))
            {
                item.Situacao = SituacaoNotificacao.Lancada;
                item.Automatica = true;
                item.TransacaoId = transacaoId;
            }

            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
    }

    /// <summary>Desfez o lançamento automático: a movimentação volta para a lista de conferir.</summary>
    public static void Desfazer(string pasta, string chave)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            foreach (var item in arquivo.Itens.Where(i => i.Chave == chave))
            {
                item.Situacao = SituacaoNotificacao.Nova;
                item.Automatica = false;
                item.TransacaoId = null;
                item.Revisada = false;
            }

            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
    }

    public static IReadOnlyList<NotificacaoBancaria> Pendentes(string pasta)
    {
        lock (Trava)
        {
            return Ler(pasta).Itens.Where(i => i.Situacao == SituacaoNotificacao.Nova).OrderByDescending(i => i.RecebidaEm).ToList();
        }
    }

    public static void Marcar(string pasta, string chave, SituacaoNotificacao situacao, OrigemLembrada? origem = null)
    {
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            foreach (var item in arquivo.Itens.Where(i => i.Chave == chave))
            {
                item.Situacao = situacao;
                // Lembra a última conta E o último cartão do banco: um Pix não apaga o cartão (nem uma compra, a conta).
                if (origem is not null)
                {
                    var anterior = arquivo.Origens.GetValueOrDefault(item.Pacote);
                    arquivo.Origens[item.Pacote] = new OrigemLembrada(origem.ContaId ?? anterior?.ContaId, origem.CartaoId ?? anterior?.CartaoId);
                }
            }

            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
    }

    public static OrigemLembrada? Origem(string pasta, string pacote)
    {
        lock (Trava)
        {
            return Ler(pasta).Origens.GetValueOrDefault(pacote);
        }
    }

    private static Arquivo Ler(string pasta)
    {
        try
        {
            var caminho = Caminho(pasta);
            if (File.Exists(caminho))
            {
                var arquivo = JsonSerializer.Deserialize<Arquivo>(File.ReadAllText(caminho), Json) ?? new Arquivo();
                // Gravadas antes com o nome do pacote ("br.com.bradesco.next"): mostra o nome do banco.
                foreach (var item in arquivo.Itens) item.App = NomesBancos.Amigavel(item.Pacote, item.App);
                foreach (var pacote in arquivo.NomesApps.Keys.ToList()) arquivo.NomesApps[pacote] = NomesBancos.Amigavel(pacote, arquivo.NomesApps[pacote]);
                return arquivo;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            RegistroErros.Registrar(ex);
        }

        return new Arquivo();
    }

    private static void Gravar(string pasta, Arquivo arquivo)
    {
        // Conferidas há mais de 30 dias saem; as novas ficam até serem conferidas.
        var limite = DateTime.Now - Guardar;
        arquivo.Itens.RemoveAll(i => i.Situacao != SituacaoNotificacao.Nova && i.RecebidaEm < limite);

        var caminho = Caminho(pasta);
        var temporario = caminho + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(arquivo, Json));
        File.Move(temporario, caminho, overwrite: true);
    }
}
