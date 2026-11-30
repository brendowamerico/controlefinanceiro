using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace ControleFinanceiro.Movel.Android;

[Application]
public class Aplicacao : AvaloniaAndroidApplication<App>
{
    protected Aplicacao(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Banco e configurações na pasta privada do aplicativo (só ele acessa; sai junto ao desinstalar).
        App.PastaDados = FilesDir!.AbsolutePath;
        App.Plataforma = "Android";
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
