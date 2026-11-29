using System.IO;
using System.Text.Json;
using ControleFinanceiro.Core.Abstracoes;
using Microsoft.Win32;

namespace ControleFinanceiro.App.Servicos;

/// <summary>
/// Preferências dos lembretes e da bandeja, gravadas em <c>configuracoes.json</c> na pasta de dados
/// (junto do banco, entra na mesma pasta dos backups do usuário).
/// </summary>
public sealed class ConfiguracoesLembretes
{
    public bool Ativos { get; set; } = true;
    public int DiasAntesDoVencimento { get; set; } = 3;
    public bool FaturaFechando { get; set; } = true;
    public bool Orcamentos { get; set; } = true;
    public bool ImportarExtrato { get; set; } = true;
    public int DiaParaImportar { get; set; } = 5;

    /// <summary>Fechar a janela deixa o aplicativo na bandeja (perto do relógio), para os lembretes continuarem.</summary>
    public bool ManterNaBandeja { get; set; } = true;

    /// <summary>Abre junto com o Windows, direto na bandeja.</summary>
    public bool IniciarComWindows { get; set; }

    /// <summary>Já mostrou o aviso de que o aplicativo continua na bandeja ao fechar a janela.</summary>
    public bool AvisoBandejaMostrado { get; set; }

    public OpcoesLembretes Opcoes() =>
        new(Math.Clamp(DiasAntesDoVencimento, 0, 30), FaturaFechando, Orcamentos, ImportarExtrato, Math.Clamp(DiaParaImportar, 1, 28));

    private static string Arquivo => Path.Combine(App.PastaDados, "configuracoes.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static ConfiguracoesLembretes Carregar()
    {
        try
        {
            if (File.Exists(Arquivo))
                return JsonSerializer.Deserialize<ConfiguracoesLembretes>(File.ReadAllText(Arquivo)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            App.RegistrarErro(ex); // arquivo corrompido: segue com o padrão
        }

        return new();
    }

    public void Salvar()
    {
        File.WriteAllText(Arquivo, JsonSerializer.Serialize(this, Json));
        AplicarInicioComWindows();
    }

    private const string ChaveExecutar = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NomeNoRegistro = "ControleFinanceiro";

    /// <summary>
    /// Cria ou remove a entrada de inicialização do usuário (HKCU\...\Run), apontando para o executável atual
    /// com <c>--bandeja</c>. Chamado também ao abrir, para acompanhar o caminho depois de uma atualização.
    /// </summary>
    public void AplicarInicioComWindows()
    {
        try
        {
            using var chave = Registry.CurrentUser.CreateSubKey(ChaveExecutar);
            if (IniciarComWindows && Environment.ProcessPath is { } exe)
                chave.SetValue(NomeNoRegistro, $"\"{exe}\" --bandeja");
            else if (chave.GetValue(NomeNoRegistro) is not null)
                chave.DeleteValue(NomeNoRegistro, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            App.RegistrarErro(ex);
        }
    }
}
