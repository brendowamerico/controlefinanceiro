using System.Text.Json;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Configuração da sincronização no celular, em <c>sincronizacao.json</c> na pasta privada do aplicativo: no Android,
/// só o próprio aplicativo lê essa pasta (outros aplicativos não têm acesso, e ela sai junto ao desinstalar).
/// </summary>
public sealed class CofreSincronizacaoArquivo : ICofreSincronizacao
{
    private static string Caminho => Path.Combine(App.PastaDados, "sincronizacao.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Plataforma => App.Plataforma;

    public ConfiguracaoSincronizacao Carregar()
    {
        try
        {
            if (File.Exists(Caminho)) return JsonSerializer.Deserialize<ConfiguracaoSincronizacao>(File.ReadAllText(Caminho), Json) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            RegistroErros.Registrar(ex);
        }

        return new ConfiguracaoSincronizacao();
    }

    public void Salvar(ConfiguracaoSincronizacao configuracao)
    {
        var temporario = Caminho + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(configuracao, Json));
        File.Move(temporario, Caminho, overwrite: true);
    }

    public void Apagar()
    {
        if (File.Exists(Caminho)) File.Delete(Caminho);
    }
}
