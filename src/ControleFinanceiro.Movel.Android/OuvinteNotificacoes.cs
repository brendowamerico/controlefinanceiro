// Fica de fora só no APK gerado com -p:LerNotificacoes=false (veja o .csproj).
#if LER_NOTIFICACOES
using Android.App;
using Android.Content;
using Android.OS;
using Android.Service.Notification;
using ControleFinanceiro.Movel.Servicos;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// Recebe as notificações do celular (com o acesso que a pessoa libera em Configurações › Acesso a notificações).
/// Cada uma é lida na hora: só as que parecem movimentação de banco (valor em R$ + compra/Pix/pagamento...) são
/// guardadas, na pasta privada do aplicativo; as outras são ignoradas e não ficam em lugar nenhum.
/// </summary>
[Service(Label = "Controle Financeiro", Exported = true, Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
public sealed class OuvinteNotificacoes : NotificationListenerService
{
    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        try
        {
            if (sbn?.Notification is not { } notificacao || sbn.PackageName is not { } pacote || pacote == PackageName) return;
            // Resumo de um grupo repete o conteúdo das notificações do grupo.
            if ((notificacao.Flags & NotificationFlags.GroupSummary) != 0) return;

            var extras = notificacao.Extras;
            var titulo = extras?.GetCharSequence(Notification.ExtraTitle)?.ToString();
            var texto = extras?.GetCharSequence(Notification.ExtraBigText)?.ToString() ?? extras?.GetCharSequence(Notification.ExtraText)?.ToString();
            if (string.IsNullOrWhiteSpace(texto) && string.IsNullOrWhiteSpace(titulo)) return;

            var quando = DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime).LocalDateTime;
            CaixaNotificacoes.Registrar(FilesDir!.AbsolutePath, pacote, NomeDoApp(pacote), titulo, texto, quando);
        }
        catch (Exception ex)
        {
            // Nunca derrubar o serviço por causa de uma notificação estranha.
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Notificação ignorada: {ex.Message}");
        }
    }

    private string NomeDoApp(string pacote)
    {
        try
        {
            var gerenciador = PackageManager!;
            var info = gerenciador.GetApplicationInfo(pacote, 0);
            return gerenciador.GetApplicationLabel(info)?.ToString() ?? pacote;
        }
        catch (Exception)
        {
            return pacote;
        }
    }

    /// <summary>O acesso a notificações está liberado para este aplicativo?</summary>
    public static bool AcessoLiberado(Context contexto)
    {
        var liberados = global::Android.Provider.Settings.Secure.GetString(contexto.ContentResolver, "enabled_notification_listeners") ?? string.Empty;
        return liberados.Split(':').Any(c => c.StartsWith(contexto.PackageName + "/", StringComparison.Ordinal));
    }

    /// <summary>Abre a tela do Android onde a pessoa libera o acesso.</summary>
    public static void AbrirConfiguracao(Context contexto)
    {
        var intencao = new Intent(global::Android.Provider.Settings.ActionNotificationListenerSettings);
        intencao.AddFlags(ActivityFlags.NewTask);
        contexto.StartActivity(intencao);
    }
}
#endif
