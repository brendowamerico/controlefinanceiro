namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Diálogos no celular: confirmação e escolha aparecem sobre a tela (pela casca). Escolha de arquivos e pastas
/// ainda não existe no celular (importação e backup ficam no computador por enquanto).
/// </summary>
public sealed class DialogosMovel(ShellViewModel shell) : IDialogos
{
    public async Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false) =>
        await shell.PerguntarAsync(new PerguntaMovel(titulo, mensagem, textoConfirmar, null, destrutivo)) == 1;

    public Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false) =>
        shell.PerguntarAsync(new PerguntaMovel(titulo, mensagem, opcaoPrimaria, opcaoSecundaria, destrutivo));

    public string? SelecionarArquivo(string titulo, string filtro) => null;
    public string? SalvarArquivo(string titulo, string filtro, string nomeSugerido) => null;
    public string? SelecionarPasta(string titulo, string? pastaInicial = null) => null;
    public Task<string?> PedirSenhaAsync(string titulo, string mensagem) => Task.FromResult<string?>(null);

    public async Task AbrirNavegadorAsync(Uri endereco)
    {
        if (Avalonia.Controls.TopLevel.GetTopLevel(App.Raiz) is not { } topo || !await topo.Launcher.LaunchUriAsync(endereco))
            throw new ControleFinanceiro.Core.RegraNegocioException("Não foi possível abrir o navegador deste aparelho.");
    }
}
