namespace ControleFinanceiro.Core;

/// <summary>Violação de regra de negócio — a mensagem é exibida diretamente ao usuário.</summary>
public sealed class RegraNegocioException(string mensagem) : Exception(mensagem);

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
