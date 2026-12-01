using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

namespace ControleFinanceiro.Movel.Android;

[Activity(
    Label = "Controle Financeiro",
    Theme = "@style/TemaApp.SemBarra",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    /// <summary>A tela aberta (o pedido de digital precisa dela).</summary>
    public static MainActivity? Atual { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Atual = this;
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Atual, this)) Atual = null;
        base.OnDestroy();
    }
}
