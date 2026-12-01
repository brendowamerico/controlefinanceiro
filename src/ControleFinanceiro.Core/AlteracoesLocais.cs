namespace ControleFinanceiro.Core;

/// <summary>
/// Aviso de que dados foram gravados neste aparelho pelo aplicativo (para a sincronização enviar logo, sem esperar o
/// ciclo de 5 minutos). Pode ser disparado de qualquer thread.
/// </summary>
public static class AlteracoesLocais
{
    public static event Action? Gravadas;

    public static void Avisar() => Gravadas?.Invoke();
}
