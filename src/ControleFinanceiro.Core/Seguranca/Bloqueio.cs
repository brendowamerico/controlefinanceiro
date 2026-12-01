using System.Security.Cryptography;
using System.Text.Json;

namespace ControleFinanceiro.Core.Seguranca;

/// <summary>
/// Bloqueio do aplicativo (celular): PIN guardado só como hash (PBKDF2-SHA256 com sal), digital opcional e quanto
/// tempo em segundo plano até pedir de novo. Fica num arquivo da pasta privada do app, fora da sincronização.
/// </summary>
public sealed class ConfiguracaoBloqueio
{
    public const string NomeArquivo = "bloqueio.json";

    public bool Ativo { get; set; }
    public string? Hash { get; set; }
    public string? Sal { get; set; }

    /// <summary>Quantidade de dígitos do PIN: a tela confere sozinha ao completar.</summary>
    public int Tamanho { get; set; }

    public bool UsarDigital { get; set; } = true;

    /// <summary>Minutos em segundo plano até bloquear de novo (0 = na hora).</summary>
    public int MinutosParaBloquear { get; set; } = 1;

    /// <summary>Esconde o conteúdo do app na tela de apps recentes (o Android também bloqueia prints).</summary>
    public bool EsconderNosRecentes { get; set; } = true;

    /// <summary>PINs errados seguidos e até quando esperar: gravados, para fechar o app não zerar a contagem.</summary>
    public int Erros { get; set; }

    public DateTime? EsperarAte { get; set; }

    public static ConfiguracaoBloqueio Ler(string pasta)
    {
        var caminho = Path.Combine(pasta, NomeArquivo);
        try
        {
            if (File.Exists(caminho) && JsonSerializer.Deserialize<ConfiguracaoBloqueio>(File.ReadAllText(caminho)) is { } lida)
                return lida.Ativo && (lida.Hash is null || lida.Sal is null) ? new ConfiguracaoBloqueio() : lida;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return new ConfiguracaoBloqueio();
    }

    public void Gravar(string pasta)
    {
        Directory.CreateDirectory(pasta);
        var caminho = Path.Combine(pasta, NomeArquivo);
        var temporario = caminho + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(this));
        File.Move(temporario, caminho, overwrite: true);
    }

    /// <summary>Liga o bloqueio com este PIN (já validado por <see cref="Pin.Validar"/>).</summary>
    public void DefinirPin(string pin)
    {
        (Hash, Sal) = Pin.Criar(pin);
        Tamanho = pin.Length;
        Ativo = true;
        Erros = 0;
        EsperarAte = null;
    }

    public bool Conferir(string pin) => Ativo && Hash is not null && Sal is not null && Pin.Conferir(pin, Hash, Sal);

    public void Desativar()
    {
        Ativo = false;
        Hash = null;
        Sal = null;
        Tamanho = 0;
        Erros = 0;
        EsperarAte = null;
    }

    /// <summary>Voltando do segundo plano: passou tempo suficiente para pedir o PIN de novo?</summary>
    public bool DeveBloquear(DateTime saiuEm, DateTime agora) => Ativo && agora - saiuEm >= TimeSpan.FromMinutes(MinutosParaBloquear);
}

/// <summary>PIN numérico: validação e hash.</summary>
public static class Pin
{
    public const int Minimo = 4;
    public const int Maximo = 8;
    private const int Iteracoes = 100_000;

    /// <summary>Mensagem do problema, ou nulo se o PIN serve.</summary>
    public static string? Validar(string? pin)
    {
        if (string.IsNullOrEmpty(pin) || pin.Length < Minimo || pin.Length > Maximo || !pin.All(char.IsAsciiDigit))
            return $"O PIN tem de ter de {Minimo} a {Maximo} números.";
        if (pin.Distinct().Count() == 1)
            return "Use números diferentes (não um só repetido, como 1111).";
        if ("0123456789".Contains(pin) || "9876543210".Contains(pin))
            return "Evite sequências (como 1234): são as primeiras que alguém tentaria.";
        return null;
    }

    public static (string Hash, string Sal) Criar(string pin)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(Derivar(pin, sal)), Convert.ToBase64String(sal));
    }

    public static bool Conferir(string pin, string hash, string sal)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(Derivar(pin, Convert.FromBase64String(sal)), Convert.FromBase64String(hash));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derivar(string pin, byte[] sal) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, sal, Iteracoes, HashAlgorithmName.SHA256, 32);
}

/// <summary>Tentativas erradas: depois de 5 seguidas, espera 30 s; cada nova rodada de 5 dobra a espera (até 15 min).</summary>
public sealed class TentativasPin(int erros = 0, DateTime? esperarAte = null)
{
    public const int PorRodada = 5;

    public int Erros { get; private set; } = erros;
    public DateTime? EsperarAte { get; private set; } = esperarAte;

    public bool Aguardando(DateTime agora) => EsperarAte is { } ate && agora < ate;

    public TimeSpan Falta(DateTime agora) => EsperarAte is { } ate && ate > agora ? ate - agora : TimeSpan.Zero;

    public void Errou(DateTime agora)
    {
        Erros++;
        if (Erros % PorRodada != 0) return;
        var rodada = Erros / PorRodada;
        var segundos = Math.Min(15 * 60, 30 * Math.Pow(2, rodada - 1));
        EsperarAte = agora.AddSeconds(segundos);
    }

    public void Acertou()
    {
        Erros = 0;
        EsperarAte = null;
    }
}
