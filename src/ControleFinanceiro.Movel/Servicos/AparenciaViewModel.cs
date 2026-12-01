using System.Text.Json;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Tema escolhido (<c>aparencia.json</c>, na pasta privada): "Sistema" (segue o celular), "Claro" ou "Escuro".</summary>
public static class Aparencia
{
    private const string Arquivo = "aparencia.json";

    private sealed class Dados
    {
        public string Tema { get; set; } = "Sistema";
    }

    public static string Ler(string pasta)
    {
        try
        {
            var caminho = Path.Combine(pasta, Arquivo);
            if (File.Exists(caminho) && JsonSerializer.Deserialize<Dados>(File.ReadAllText(caminho)) is { } dados) return dados.Tema;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return "Sistema";
    }

    public static void Gravar(string pasta, string tema) =>
        File.WriteAllText(Path.Combine(pasta, Arquivo), JsonSerializer.Serialize(new Dados { Tema = tema }));

    public static ThemeVariant Variante(string tema) => tema switch
    {
        "Claro" => ThemeVariant.Light,
        "Escuro" => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    /// <summary>Aplica o tema no aplicativo inteiro.</summary>
    public static void Aplicar(string tema)
    {
        if (Avalonia.Application.Current is { } app) app.RequestedThemeVariant = Variante(tema);
    }
}

/// <summary>Tela "Aparência" (aba Mais): seguir o tema do celular, claro ou escuro.</summary>
public sealed partial class AparenciaViewModel(INotificacao notificacao, ShellViewModel shell) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private string _tema = "Sistema";

    private bool _carregando;

    public override Task CarregarAsync()
    {
        _carregando = true;
        Tema = Aparencia.Ler(App.PastaDados);
        _carregando = false;
        return Task.CompletedTask;
    }

    partial void OnTemaChanged(string value)
    {
        if (_carregando) return;
        try
        {
            Aparencia.Gravar(App.PastaDados, value);
        }
        catch (IOException ex)
        {
            RegistroErros.Registrar(ex);
        }

        Aparencia.Aplicar(value);
        // As cores calculadas (verde/vermelho dos valores) são refeitas ao redesenhar a tela.
        shell.RedesenharTela();
    }
}
