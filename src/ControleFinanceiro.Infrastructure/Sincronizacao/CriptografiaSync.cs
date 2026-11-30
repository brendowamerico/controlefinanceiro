using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleFinanceiro.Core;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>Configuração gravada na raiz da pasta sincronizada: com ela e a senha, qualquer aparelho deriva a chave.</summary>
internal sealed record ConfiguracaoPasta(int Versao, string Sal, int Iteracoes, string Verificador);

/// <summary>
/// Os arquivos da pasta vão compactados e criptografados com AES-GCM (que também detecta qualquer alteração no arquivo).
/// A chave vem da senha da sincronização (PBKDF2-SHA256); a senha nunca é gravada.
/// </summary>
internal static class CriptografiaSync
{
    private static readonly byte[] Assinatura = "CFS1"u8.ToArray();
    private const string TextoVerificador = "ControleFinanceiro-Sincronizacao";
    private const int IteracoesPadrao = 210_000;

    public static (ConfiguracaoPasta Configuracao, byte[] Chave) NovaConfiguracao(string senha)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        var chave = DerivarChave(senha, sal, IteracoesPadrao);
        var verificador = Convert.ToBase64String(Cifrar(chave, Encoding.UTF8.GetBytes(TextoVerificador)));
        return (new ConfiguracaoPasta(1, Convert.ToBase64String(sal), IteracoesPadrao, verificador), chave);
    }

    /// <summary>A chave da senha informada, ou erro se a senha não for a da sincronização.</summary>
    public static byte[] ChaveDaSenha(ConfiguracaoPasta configuracao, string senha)
    {
        var chave = DerivarChave(senha, Convert.FromBase64String(configuracao.Sal), configuracao.Iteracoes);
        try
        {
            var texto = Encoding.UTF8.GetString(Decifrar(chave, Convert.FromBase64String(configuracao.Verificador)));
            if (texto == TextoVerificador) return chave;
        }
        catch (CryptographicException)
        {
        }

        throw new RegraNegocioException("Senha incorreta para esta sincronização.");
    }

    public static void ConferirChave(ConfiguracaoPasta configuracao, byte[] chave)
    {
        try
        {
            if (Encoding.UTF8.GetString(Decifrar(chave, Convert.FromBase64String(configuracao.Verificador))) == TextoVerificador) return;
        }
        catch (CryptographicException)
        {
        }

        throw new RegraNegocioException("A senha da sincronização mudou ou a pasta é de outra sincronização. Desative e entre de novo.");
    }

    private static byte[] DerivarChave(string senha, byte[] sal, int iteracoes) =>
        Rfc2898DeriveBytes.Pbkdf2(senha, sal, iteracoes, HashAlgorithmName.SHA256, 32);

    public static byte[] CifrarJson<T>(byte[] chave, T conteudo)
    {
        using var compactado = new MemoryStream();
        using (var gzip = new GZipStream(compactado, CompressionLevel.Optimal, leaveOpen: true))
            JsonSerializer.Serialize(gzip, conteudo, JsonSync.Opcoes);
        return Cifrar(chave, compactado.ToArray());
    }

    public static T DecifrarJson<T>(byte[] chave, byte[] arquivo)
    {
        try
        {
            using var gzip = new GZipStream(new MemoryStream(Decifrar(chave, arquivo)), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(gzip, JsonSync.Opcoes)!;
        }
        catch (Exception e) when (e is CryptographicException or InvalidDataException or JsonException)
        {
            throw new ArquivoIlegivelException("Um arquivo da sincronização não pôde ser lido (incompleto ou danificado).");
        }
    }

    // Formato: "CFS1" | nonce (12) | tag (16) | dados cifrados
    private static byte[] Cifrar(byte[] chave, byte[] dados)
    {
        var resultado = new byte[4 + 12 + 16 + dados.Length];
        Assinatura.CopyTo(resultado, 0);
        var nonce = resultado.AsSpan(4, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(chave, 16);
        aes.Encrypt(nonce, dados, resultado.AsSpan(32), resultado.AsSpan(16, 16));
        return resultado;
    }

    private static byte[] Decifrar(byte[] chave, byte[] arquivo)
    {
        if (arquivo.Length < 32 || !arquivo.AsSpan(0, 4).SequenceEqual(Assinatura))
            throw new CryptographicException("Arquivo de sincronização inválido.");

        var dados = new byte[arquivo.Length - 32];
        using var aes = new AesGcm(chave, 16);
        aes.Decrypt(arquivo.AsSpan(4, 12), arquivo.AsSpan(32), arquivo.AsSpan(16, 16), dados);
        return dados;
    }
}

internal static class JsonSync
{
    public static readonly JsonSerializerOptions Opcoes = new(JsonSerializerDefaults.Web) { WriteIndented = false };
}
