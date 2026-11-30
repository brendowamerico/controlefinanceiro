using Microsoft.Win32;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App.Servicos;

public interface INotificacao
{
    void Sucesso(string mensagem, string titulo = "Pronto");
    void Aviso(string mensagem, string titulo = "Atenção");
    void Erro(string mensagem, string titulo = "Não foi possível concluir");
}

public interface IDialogos
{
    Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false);
    string? SelecionarArquivo(string titulo, string filtro);
    string? SalvarArquivo(string titulo, string filtro, string nomeSugerido);
    string? SelecionarPasta(string titulo, string? pastaInicial = null);

    /// <summary>Diálogo com duas opções. Retorna 1 (primária), 2 (secundária) ou 0 (cancelado).</summary>
    Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false);

    /// <summary>Pede uma senha (campo mascarado). Retorna nulo se o usuário cancelar.</summary>
    Task<string?> PedirSenhaAsync(string titulo, string mensagem);
}

public sealed class Notificacao(ISnackbarService snackbar) : INotificacao
{
    public void Sucesso(string mensagem, string titulo = "Pronto") =>
        Mostrar(titulo, mensagem, ControlAppearance.Success, SymbolRegular.CheckmarkCircle24);

    public void Aviso(string mensagem, string titulo = "Atenção") =>
        Mostrar(titulo, mensagem, ControlAppearance.Caution, SymbolRegular.Warning24);

    public void Erro(string mensagem, string titulo = "Não foi possível concluir") =>
        Mostrar(titulo, mensagem, ControlAppearance.Danger, SymbolRegular.DismissCircle24);

    private void Mostrar(string titulo, string mensagem, ControlAppearance aparencia, SymbolRegular icone) =>
        snackbar.Show(titulo, mensagem, aparencia, new SymbolIcon { Symbol = icone }, TimeSpan.FromSeconds(5));
}

public sealed class Dialogos(IContentDialogService dialogos) : IDialogos
{
    public async Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false)
    {
        var dialogo = new ContentDialog
        {
            Title = titulo,
            Content = new System.Windows.Controls.TextBlock { Text = mensagem, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = textoConfirmar,
            PrimaryButtonAppearance = destrutivo ? ControlAppearance.Danger : ControlAppearance.Primary,
            CloseButtonText = "Cancelar",
        };

        var resultado = await dialogos.ShowAsync(dialogo, CancellationToken.None);
        return resultado == ContentDialogResult.Primary;
    }

    public async Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false)
    {
        var dialogo = new ContentDialog
        {
            Title = titulo,
            Content = new System.Windows.Controls.TextBlock { Text = mensagem, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = opcaoPrimaria,
            PrimaryButtonAppearance = destrutivo ? ControlAppearance.Danger : ControlAppearance.Primary,
            SecondaryButtonText = opcaoSecundaria,
            CloseButtonText = "Cancelar",
        };

        return await dialogos.ShowAsync(dialogo, CancellationToken.None) switch
        {
            ContentDialogResult.Primary => 1,
            ContentDialogResult.Secondary => 2,
            _ => 0,
        };
    }

    public async Task<string?> PedirSenhaAsync(string titulo, string mensagem)
    {
        var senha = new Wpf.Ui.Controls.PasswordBox { PlaceholderText = "Senha do arquivo", Margin = new System.Windows.Thickness(0, 12, 0, 0) };
        var conteudo = new System.Windows.Controls.StackPanel { MaxWidth = 420 };
        conteudo.Children.Add(new System.Windows.Controls.TextBlock { Text = mensagem, TextWrapping = System.Windows.TextWrapping.Wrap });
        conteudo.Children.Add(senha);

        var dialogo = new ContentDialog
        {
            Title = titulo,
            Content = conteudo,
            PrimaryButtonText = "Abrir",
            PrimaryButtonAppearance = ControlAppearance.Primary,
            CloseButtonText = "Cancelar",
        };
        dialogo.Loaded += (_, _) => senha.Focus();

        return await dialogos.ShowAsync(dialogo, CancellationToken.None) == ContentDialogResult.Primary && senha.Password.Length > 0
            ? senha.Password
            : null;
    }

    public string? SelecionarArquivo(string titulo, string filtro)
    {
        var dialogo = new OpenFileDialog { Title = titulo, Filter = filtro, Multiselect = false };
        return dialogo.ShowDialog() == true ? dialogo.FileName : null;
    }

    public string? SelecionarPasta(string titulo, string? pastaInicial = null)
    {
        var dialogo = new OpenFolderDialog { Title = titulo, Multiselect = false, InitialDirectory = pastaInicial ?? string.Empty };
        return dialogo.ShowDialog() == true ? dialogo.FolderName : null;
    }

    public string? SalvarArquivo(string titulo, string filtro, string nomeSugerido)
    {
        var dialogo = new SaveFileDialog { Title = titulo, Filter = filtro, FileName = nomeSugerido, OverwritePrompt = true };
        return dialogo.ShowDialog() == true ? dialogo.FileName : null;
    }
}
