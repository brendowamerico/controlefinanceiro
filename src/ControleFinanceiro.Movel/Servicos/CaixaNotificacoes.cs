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
}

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
    }

    /// <summary>Chegou (ou foi conferida) uma notificação. Disparado na thread de quem gravou.</summary>
    public static event Action? Mudou;

    private static string Caminho(string pasta) => Path.Combine(pasta, "notificacoes-bancos.json");

    /// <summary>
    /// Chamado pelo serviço do Android a cada notificação: se for movimentação, guarda (sem repetir a mesma
    /// notificação, que os apps às vezes atualizam). Retorna se guardou.
    /// </summary>
    public static bool Registrar(string pasta, string pacote, string app, string? titulo, string? texto, DateTime quando)
    {
        if (LeitorNotificacaoBancaria.Ler(titulo, texto) is not { } lida) return false;

        var conteudo = $"{titulo?.Trim()} — {texto?.Trim()}".Trim(' ', '—');
        var chave = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{pacote}|{conteudo}")))[..24];
        lock (Trava)
        {
            var arquivo = Ler(pasta);
            // A mesma notificação de novo (atualizada pelo app) em até 10 minutos: é a mesma movimentação.
            if (arquivo.Itens.Any(i => i.Chave == chave && Math.Abs((i.RecebidaEm - quando).TotalMinutes) < 10)) return false;

            arquivo.Itens.Add(new NotificacaoBancaria
            {
                Chave = chave, Pacote = pacote, App = app, Texto = conteudo, RecebidaEm = quando,
                Valor = lida.Valor, Tipo = lida.Tipo, Descricao = lida.Descricao, FinalCartao = lida.FinalCartao,
            });
            Gravar(pasta, arquivo);
        }

        Mudou?.Invoke();
        return true;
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
                if (origem is not null) arquivo.Origens[item.Pacote] = origem;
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
            if (File.Exists(caminho)) return JsonSerializer.Deserialize<Arquivo>(File.ReadAllText(caminho), Json) ?? new Arquivo();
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
