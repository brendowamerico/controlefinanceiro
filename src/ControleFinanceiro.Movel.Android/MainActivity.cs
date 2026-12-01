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
        var bloqueio = Core.Seguranca.ConfiguracaoBloqueio.Ler(FilesDir!.AbsolutePath);
        ProtegerTela(bloqueio.Ativo && bloqueio.EsconderNosRecentes);
        Atalhos.Registrar(this);
        Tratar(Intent);
    }

    /// <summary>
    /// Bloqueio ligado: esconde o conteúdo do app na tela de apps recentes (FLAG_SECURE). O Android também impede
    /// prints do app enquanto estiver ligado; a opção fica em Mais › Bloqueio do app.
    /// </summary>
    public void ProtegerTela(bool proteger) => RunOnUiThread(() =>
    {
        if (proteger) Window?.AddFlags(global::Android.Views.WindowManagerFlags.Secure);
        else Window?.ClearFlags(global::Android.Views.WindowManagerFlags.Secure);
    });

    /// <summary>Tocou na notificação ou num atalho com o app já aberto.</summary>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Tratar(intent);
    }

    /// <summary>Aberto por uma notificação de lembrete ou por um atalho do ícone.</summary>
    private static void Tratar(Intent? intencao)
    {
        if (intencao is null) return;
        if (intencao.HasExtra(LembretesAndroid.ExtraChave))
        {
            var chave = intencao.GetStringExtra(LembretesAndroid.ExtraChave) ?? string.Empty;
            intencao.RemoveExtra(LembretesAndroid.ExtraChave);
            App.AbrirLembrete(chave);
        }

        if (intencao.GetStringExtra(Atalhos.Extra) is { Length: > 0 } acao)
        {
            intencao.RemoveExtra(Atalhos.Extra);
            App.AbrirAtalho(acao);
        }
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Atual, this)) Atual = null;
        base.OnDestroy();
    }
}
