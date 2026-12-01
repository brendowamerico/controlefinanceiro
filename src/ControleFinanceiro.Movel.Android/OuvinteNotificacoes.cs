// Fica de fora só no APK gerado com -p:LerNotificacoes=false (veja o .csproj).
#if LER_NOTIFICACOES
using Android.App;
using Android.Content;
using Android.OS;
using Android.Service.Notification;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Movel.Servicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
            var pasta = FilesDir!.AbsolutePath;
            if (CaixaNotificacoes.Registrar(pasta, pacote, NomeDoApp(pacote), titulo, texto, quando) is { } nova &&
                CaixaNotificacoes.Confiavel(pasta, pacote))
                _ = LancarAsync(pasta, nova);
        }
        catch (Exception ex)
        {
            // Nunca derrubar o serviço por causa de uma notificação estranha.
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Notificação ignorada: {ex.Message}");
        }
    }

    // Banco de dados do serviço (o app pode estar fechado): aberto uma vez, na primeira movimentação a lançar.
    private static ServiceProvider? _servicos;
    private static readonly SemaphoreSlim AbrindoBanco = new(1, 1);

    /// <summary>Banco confiável: lança sozinho (fora da thread do Android, que não pode esperar).</summary>
    private static Task LancarAsync(string pasta, NotificacaoBancaria nova) => Task.Run(async () =>
    {
        try
        {
            await AbrindoBanco.WaitAsync();
            try
            {
                if (_servicos is null)
                {
                    var servicos = new ServiceCollection().AddInfraestrutura(Path.Combine(pasta, "financas.db")).BuildServiceProvider();
                    await InicializadorBanco.InicializarAsync(servicos.GetRequiredService<IDbContextFactory<AppDbContext>>());
                    _servicos = servicos;
                }
            }
            finally
            {
                AbrindoBanco.Release();
            }

            await LancadorNotificacoes.TentarAsync(_servicos, pasta, nova);
        }
        catch (Exception ex)
        {
            // Não lançou: a movimentação continua na lista para conferir.
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Lançamento automático: {ex.Message}");
        }
    });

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
