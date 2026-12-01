using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// Atalhos do ícone (segurar o ícone do app na tela inicial): Nova despesa, Nova receita e Transferir. Cada um abre o
/// app direto no lançamento; também dá para arrastar para a tela inicial. Registrados a cada abertura do app.
/// </summary>
internal static class Atalhos
{
    public const string Extra = "cf_atalho";

    public static void Registrar(Context contexto)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(25) || contexto.GetSystemService(Java.Lang.Class.FromType(typeof(ShortcutManager))) is not ShortcutManager gerenciador)
            return;

        ShortcutInfo Atalho(string id, string titulo, string acao, int icone) =>
            new ShortcutInfo.Builder(contexto, id)
                .SetShortLabel(titulo)
                .SetLongLabel(titulo)
                .SetIcon(Icon.CreateWithResource(contexto, icone))
                .SetIntent(new Intent(contexto, typeof(MainActivity)).SetAction(Intent.ActionView).PutExtra(Extra, acao))
                .Build();

        try
        {
            gerenciador.SetDynamicShortcuts(
            [
                Atalho("despesa", "Nova despesa", "Despesa", Resource.Drawable.atalho_despesa),
                Atalho("receita", "Nova receita", "Receita", Resource.Drawable.atalho_receita),
                Atalho("transferir", "Transferir", "Transferir", Resource.Drawable.atalho_transferir),
            ]);
        }
        catch (Exception ex)
        {
            // Alguns launchers limitam atalhos: o app funciona igual sem eles.
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Atalhos: {ex.Message}");
        }
    }
}
