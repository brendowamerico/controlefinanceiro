namespace ControleFinanceiro.Core;

/// <summary>Violação de regra de negócio — a mensagem é exibida diretamente ao usuário.</summary>
public sealed class RegraNegocioException(string mensagem) : Exception(mensagem);
