using System.Text.Json;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Core.Lembretes;

/// <summary>Preferências dos lembretes no celular (<c>lembretes.json</c>, na pasta privada do app).</summary>
public sealed class ConfiguracaoLembretesCelular
{
    public const string NomeArquivo = "lembretes.json";

    /// <summary>Desligado até a pessoa ativar (o Android pede permissão para notificar).</summary>
    public bool Ativos { get; set; }

    public int DiasAntesDoVencimento { get; set; } = 3;
    public bool FaturaFechando { get; set; } = true;
    public bool Orcamentos { get; set; } = true;

    /// <summary>No celular não se importa extrato: esse aviso fica só no computador.</summary>
    public OpcoesLembretes Opcoes() => new(Math.Clamp(DiasAntesDoVencimento, 0, 30), FaturaFechando, Orcamentos, ImportarExtrato: false);

    public static ConfiguracaoLembretesCelular Ler(string pasta)
    {
        try
        {
            var caminho = Path.Combine(pasta, NomeArquivo);
            if (File.Exists(caminho)) return JsonSerializer.Deserialize<ConfiguracaoLembretesCelular>(File.ReadAllText(caminho)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return new();
    }

    public void Gravar(string pasta)
    {
        Directory.CreateDirectory(pasta);
        File.WriteAllText(Path.Combine(pasta, NomeArquivo), JsonSerializer.Serialize(this));
    }
}

/// <summary>Chaves dos lembretes já avisados (com a data), em <c>lembretes-enviados.json</c>; guarda 60 dias.</summary>
public sealed class RegistroLembretesEnviados
{
    public const string NomeArquivo = "lembretes-enviados.json";

    private readonly string _pasta;
    private Dictionary<string, DateTime> _chaves = new();

    private RegistroLembretesEnviados(string pasta) => _pasta = pasta;

    public static RegistroLembretesEnviados Carregar(string pasta)
    {
        var registro = new RegistroLembretesEnviados(pasta);
        try
        {
            var caminho = Path.Combine(pasta, NomeArquivo);
            if (File.Exists(caminho))
                registro._chaves = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(caminho)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return registro;
    }

    public bool Contem(string chave) => _chaves.ContainsKey(chave);
    public void Registrar(string chave, DateTime quando) => _chaves[chave] = quando;

    public void Salvar(DateTime agora)
    {
        var limite = agora.AddDays(-60);
        _chaves = _chaves.Where(c => c.Value >= limite).ToDictionary(c => c.Key, c => c.Value);
        Directory.CreateDirectory(_pasta);
        File.WriteAllText(Path.Combine(_pasta, NomeArquivo), JsonSerializer.Serialize(_chaves));
    }
}

/// <summary>Uma notificação pronta: um lembrete sozinho ou o resumo de vários. <see cref="Chave"/> diz o que abrir ao tocar.</summary>
public sealed record AvisoLembretes(string Titulo, string Texto, bool Urgente, string Chave, int Quantidade);

/// <summary>Para onde o toque na notificação leva.</summary>
public enum TelaLembrete { Inicio, Cartoes, Orcamentos }

/// <summary>Tela (e cartão/fatura, quando houver) que um lembrete abre, lida da chave dele.</summary>
public sealed record DestinoLembrete(TelaLembrete Tela, int? CartaoId = null, DateOnly? MesFatura = null)
{
    /// <summary>
    /// Chaves do <c>LembreteService</c>: "fatura:{cartão}:{yyyyMM}:...", "fechamento:{cartão}:{yyyyMM}",
    /// "orcamento:...", "conta:...", "cobranca:...". Fatura vai para Cartões; orçamento, para Orçamentos; o resto, Início.
    /// </summary>
    public static DestinoLembrete De(string? chave)
    {
        var partes = (chave ?? string.Empty).Split(':');
        switch (partes[0])
        {
            case "fatura" or "fechamento" when partes.Length >= 3 && int.TryParse(partes[1], out var cartao):
                DateOnly? mes = partes[2].Length == 6 && int.TryParse(partes[2][..4], out var ano) && int.TryParse(partes[2][4..], out var m) && m is >= 1 and <= 12
                    ? new DateOnly(ano, m, 1)
                    : null;
                return new DestinoLembrete(TelaLembrete.Cartoes, cartao, mes);
            case "orcamento":
                return new DestinoLembrete(TelaLembrete.Orcamentos);
            default:
                return new DestinoLembrete(TelaLembrete.Inicio);
        }
    }
}

/// <summary>
/// A verificação do celular (o alarme do Android chama, com o app aberto ou não): calcula os lembretes de hoje,
/// separa os que ainda não foram avisados e monta uma única notificação.
/// </summary>
public static class VerificacaoLembretes
{
    /// <summary>
    /// Nulo quando não há nada novo (ou os lembretes estão desligados). <paramref name="todos"/> avisa todos de novo
    /// (botão "Avisar agora"); sem nenhum, devolve "tudo em dia".
    /// </summary>
    public static async Task<AvisoLembretes?> VerificarAsync(ILembreteService servico, string pasta, DateTime agora, bool todos = false)
    {
        var config = ConfiguracaoLembretesCelular.Ler(pasta);
        if (!config.Ativos && !todos) return null;

        var lembretes = await servico.CalcularAsync(config.Opcoes());
        var enviados = RegistroLembretesEnviados.Carregar(pasta);
        var novos = todos ? lembretes.ToList() : lembretes.Where(l => !enviados.Contem(l.Chave)).ToList();
        if (novos.Count == 0)
            return todos ? new AvisoLembretes("Lembretes", "Nenhum lembrete no momento. Está tudo em dia!", false, string.Empty, 0) : null;

        foreach (var lembrete in novos) enviados.Registrar(lembrete.Chave, agora);
        enviados.Salvar(agora);
        return Montar(novos);
    }

    /// <summary>Um lembrete: título e mensagem dele. Vários: "N lembretes" e um por linha (até 5).</summary>
    public static AvisoLembretes Montar(IReadOnlyList<Lembrete> novos)
    {
        var urgente = novos.Any(l => l.Urgente);
        // Ao tocar, abre o do primeiro (os urgentes vêm antes).
        var chave = novos[0].Chave;
        if (novos.Count == 1) return new AvisoLembretes(novos[0].Titulo, novos[0].Mensagem, urgente, chave, 1);

        var linhas = novos.Take(5).Select(l => $"• {l.Titulo}: {l.Mensagem}").ToList();
        if (novos.Count > 5) linhas.Add($"e mais {novos.Count - 5}...");
        return new AvisoLembretes($"{novos.Count} lembretes", string.Join("\n", linhas), urgente, chave, novos.Count);
    }
}
