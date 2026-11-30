using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ControleFinanceiro.App.Servicos;

/// <summary>
/// Configuração da sincronização deste computador, em <c>sincronizacao.json</c> na pasta de dados. A chave e o
/// acesso à conta do Google ficam protegidos pelo Windows (DPAPI): só este usuário, neste computador, consegue usá-los.
/// </summary>
public sealed class CofreSincronizacaoWindows : ICofreSincronizacao
{
    /// <summary>O arquivo como é gravado (mantém o formato da versão 1.6, que só tinha a pasta).</summary>
    private sealed class Arquivo
    {
        public string? Pasta { get; set; }
        public string? ChaveProtegida { get; set; }
        public string? TokenGoogleProtegido { get; set; }
        public string? ContaGoogle { get; set; }
        public string? NomeAparelho { get; set; }
    }

    private static string Caminho => Path.Combine(App.PastaDados, "sincronizacao.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Plataforma => "Windows";

    public ConfiguracaoSincronizacao Carregar()
    {
        try
        {
            if (File.Exists(Caminho) && JsonSerializer.Deserialize<Arquivo>(File.ReadAllText(Caminho)) is { } arquivo)
            {
                var token = Desproteger(arquivo.TokenGoogleProtegido);
                return new ConfiguracaoSincronizacao
                {
                    Pasta = arquivo.Pasta,
                    TokenGoogle = token is null ? null : System.Text.Encoding.UTF8.GetString(token),
                    ContaGoogle = arquivo.ContaGoogle,
                    NomeAparelho = arquivo.NomeAparelho,
                    Chave = Desproteger(arquivo.ChaveProtegida),
                };
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            App.RegistrarErro(ex);
        }

        return new ConfiguracaoSincronizacao();
    }

    public void Salvar(ConfiguracaoSincronizacao configuracao)
    {
        var arquivo = new Arquivo
        {
            Pasta = configuracao.TokenGoogle is null ? configuracao.Pasta : null,
            ChaveProtegida = Proteger(configuracao.Chave),
            TokenGoogleProtegido = Proteger(configuracao.TokenGoogle is null ? null : System.Text.Encoding.UTF8.GetBytes(configuracao.TokenGoogle)),
            ContaGoogle = configuracao.ContaGoogle,
            NomeAparelho = configuracao.NomeAparelho,
        };
        File.WriteAllText(Caminho, JsonSerializer.Serialize(arquivo, Json));
    }

    public void Apagar()
    {
        if (File.Exists(Caminho)) File.Delete(Caminho);
    }

    private static string? Proteger(byte[]? dados) =>
        dados is null ? null : Convert.ToBase64String(ProtectedData.Protect(dados, null, DataProtectionScope.CurrentUser));

    private static byte[]? Desproteger(string? protegido)
    {
        if (protegido is null) return null;
        try
        {
            return ProtectedData.Unprotect(Convert.FromBase64String(protegido), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            App.RegistrarErro(ex);
            return null;
        }
    }
}
