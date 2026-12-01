using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Biometrics;
using Android.OS;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// Digital (ou rosto) pelo BiometricPrompt do próprio Android (9+), sem biblioteca extra. Quem decide o que fazer
/// com o resultado é a tela de bloqueio: falhou ou cancelou, ela pede o PIN.
/// </summary>
internal static class Digital
{
    public static bool Disponivel(Context contexto)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return false;
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var gerenciador = (BiometricManager?)contexto.GetSystemService(Context.BiometricService);
#pragma warning disable CA1422 // CanAuthenticate() sem parâmetros ainda funciona e cobre as versões 10+.
            return gerenciador?.CanAuthenticate() == BiometricCode.Success;
#pragma warning restore CA1422
        }

        return contexto.PackageManager?.HasSystemFeature(PackageManager.FeatureFingerprint) == true;
    }

    /// <summary>Mostra o pedido de digital; verdadeiro só se reconheceu.</summary>
    public static Task<bool> PedirAsync(Activity atividade)
    {
        var resultado = new TaskCompletionSource<bool>();
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            resultado.SetResult(false);
            return resultado.Task;
        }

        try
        {
            var executor = atividade.MainExecutor!;
            var pedido = new BiometricPrompt.Builder(atividade)
                .SetTitle("Controle Financeiro")
                .SetSubtitle("Use a digital para abrir")
                .SetNegativeButton("Usar PIN", executor, new AoUsarPin(resultado))
                .Build();
            pedido.Authenticate(new CancellationSignal(), executor, new Retorno(resultado));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Digital indisponível: {ex.Message}");
            resultado.TrySetResult(false);
        }

        return resultado.Task;
    }

    private sealed class AoUsarPin(TaskCompletionSource<bool> resultado) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => resultado.TrySetResult(false);
    }

    private sealed class Retorno(TaskCompletionSource<bool> resultado) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) => resultado.TrySetResult(true);

        // Cancelou, travou por excesso de tentativas, sem digital cadastrada...: volta para o PIN.
        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString) => resultado.TrySetResult(false);

        // Digital não reconhecida: o próprio Android deixa tentar de novo no mesmo pedido.
        public override void OnAuthenticationFailed()
        {
        }
    }
}
