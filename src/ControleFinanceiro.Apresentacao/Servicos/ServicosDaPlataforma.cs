namespace ControleFinanceiro.Apresentacao.Servicos;

/// <summary>Mensagens rápidas (no Windows, a faixa que aparece embaixo da tela).</summary>
public interface INotificacao
{
    void Sucesso(string mensagem, string titulo = "Pronto");
    void Aviso(string mensagem, string titulo = "Atenção");
    void Erro(string mensagem, string titulo = "Não foi possível concluir");
}

/// <summary>Diálogos da plataforma: confirmação, escolha de arquivo e de pasta, senha.</summary>
public interface IDialogos
{
    Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false);

    /// <param name="filtro">No formato "Descrição|*.ext;*.ext2" (cada plataforma interpreta do seu jeito).</param>
    string? SelecionarArquivo(string titulo, string filtro);

    string? SalvarArquivo(string titulo, string filtro, string nomeSugerido);
    string? SelecionarPasta(string titulo, string? pastaInicial = null);

    /// <summary>Diálogo com duas opções. Retorna 1 (primária), 2 (secundária) ou 0 (cancelado).</summary>
    Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false);

    /// <summary>Pede uma senha (campo mascarado). Retorna nulo se o usuário cancelar.</summary>
    Task<string?> PedirSenhaAsync(string titulo, string mensagem);

    /// <summary>Abre um endereço no navegador (ex.: a página do Google para autorizar a sincronização).</summary>
    Task AbrirNavegadorAsync(Uri endereco);
}

/// <summary>Troca de tela: no Windows, o item do menu lateral; no celular, a navegação do aplicativo.</summary>
public interface INavegacao
{
    void NavegarPara<T>() where T : ViewModels.PaginaViewModel;
}

/// <summary>Registro de erros inesperados. Cada aplicativo define onde gravar (no Windows, o erros.log).</summary>
public static class RegistroErros
{
    public static Action<Exception>? Destino { get; set; }

    public static void Registrar(Exception ex) => Destino?.Invoke(ex);
}
