using Android.App;
using Android.Content.PM;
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
}
