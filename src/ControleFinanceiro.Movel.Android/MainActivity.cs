using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

namespace ControleFinanceiro.Movel.Android;

[Activity(
    Label = "Controle Financeiro",
    Theme = "@style/TemaApp.SemBarra",
    Icon = "@drawable/icon",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    /// <summary>A tela aberta (o pedido de digital e o de permissão precisam dela).</summary>
    public static MainActivity? Atual { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Atual = this;
        AbrirLembrete(Intent);
    }

    /// <summary>Tocou na notificação com o app já aberto.</summary>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        AbrirLembrete(intent);
    }

    private static void AbrirLembrete(Intent? intencao)
    {
        if (intencao?.HasExtra(LembretesAndroid.ExtraChave) != true) return;
        var chave = intencao.GetStringExtra(LembretesAndroid.ExtraChave) ?? string.Empty;
        intencao.RemoveExtra(LembretesAndroid.ExtraChave);
        App.AbrirLembrete(chave);
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Atual, this)) Atual = null;
        base.OnDestroy();
    }
}
