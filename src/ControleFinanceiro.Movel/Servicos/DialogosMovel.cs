namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Diálogos no celular: confirmação e escolha aparecem sobre a tela (pela casca). A escolha de arquivos é feita
/// pela própria tela (o seletor do Android entrega o conteúdo, não um caminho).
/// </summary>
public sealed class DialogosMovel(ShellViewModel shell) : IDialogos
{
    public async Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false) =>
        await shell.PerguntarAsync(new PerguntaMovel(titulo, mensagem, textoConfirmar, null, destrutivo)) == 1;

    public Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false) =>
        shell.PerguntarAsync(new PerguntaMovel(titulo, mensagem, opcaoPrimaria, opcaoSecundaria, destrutivo));

    // No celular o arquivo é escolhido pela própria tela (seletor do Android), não por aqui.
    public string? SelecionarArquivo(string titulo, string filtro) => null;
    public string? SalvarArquivo(string titulo, string filtro, string nomeSugerido) => null;
    public string? SelecionarPasta(string titulo, string? pastaInicial = null) => null;
    /// <summary>Senha de um PDF protegido (fatura): só para abrir o arquivo, não fica guardada.</summary>
    public async Task<string?> PedirSenhaAsync(string titulo, string mensagem)
    {
        var pergunta = new PerguntaMovel(titulo, mensagem, "Abrir", null, false) { PedeSenha = true };
        return await shell.PerguntarAsync(pergunta) == 1 && pergunta.Texto.Length > 0 ? pergunta.Texto : null;
    }

    public async Task AbrirNavegadorAsync(Uri endereco)
    {
        if (Avalonia.Controls.TopLevel.GetTopLevel(App.Raiz) is not { } topo || !await topo.Launcher.LaunchUriAsync(endereco))
            throw new ControleFinanceiro.Core.RegraNegocioException("Não foi possível abrir o navegador deste aparelho.");
    }
}
