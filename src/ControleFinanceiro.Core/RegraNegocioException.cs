namespace ControleFinanceiro.Core;

/// <summary>Violação de regra de negócio — a mensagem é exibida diretamente ao usuário.</summary>
public class RegraNegocioException(string mensagem) : Exception(mensagem);

/// <summary>
/// O PDF tem senha (comum em faturas de cartão, geralmente parte do CPF). A tela pede a senha e lê de novo;
/// a senha só é usada para abrir o arquivo e não é guardada.
/// </summary>
public sealed class PdfProtegidoException(bool senhaInformada)
    : Exception(senhaInformada ? "A senha do PDF não confere." : "O PDF é protegido por senha.")
{
    /// <summary>Uma senha foi tentada e não abriu o arquivo.</summary>
    public bool SenhaInformada { get; } = senhaInformada;
}

/// <summary>A conta do Google não autoriza mais o aplicativo (acesso removido, senha trocada etc.): é preciso conectar de novo.</summary>
public sealed class GoogleDesconectadoException() : RegraNegocioException(
    "A conexão com a conta do Google foi perdida (o acesso foi removido ou expirou). Conecte de novo na tela Sincronização.");
