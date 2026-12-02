using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Lembretes;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// Lembretes de contas a vencer no celular: um alarme do Android (às 9h e às 21h, sem horário exato, para poupar
/// bateria) verifica com o app fechado e mostra uma notificação; tocar nela abre o app na tela do lembrete.
/// </summary>
internal static class LembretesAndroid
{
    public const string Canal = "lembretes";
    public const string ExtraChave = "cf_lembrete";
    private const int IdNotificacao = 1001;
    private const int CodigoPermissao = 77;

    /// <summary>
    /// Liga (ou desliga) o alarme conforme a configuração. Ao abrir o app e ao ligar o celular, só cria se não existir
    /// (remarcar empurraria a conferência da manhã para a noite); <paramref name="refazer"/> remarca (mudou a opção).
    /// </summary>
    public static void Agendar(Context contexto, bool refazer = false)
    {
        if (contexto.GetSystemService(Context.AlarmService) is not AlarmManager alarmes) return;
        var intencao = new Intent(contexto, typeof(ReceptorLembretes));

        if (!ConfiguracaoLembretesCelular.Ler(contexto.FilesDir!.AbsolutePath).Ativos)
        {
            if (PendingIntent.GetBroadcast(contexto, 0, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate) is { } existente)
            {
                alarmes.Cancel(existente);
                existente.Cancel();
            }

            return;
        }

        if (!refazer && PendingIntent.GetBroadcast(contexto, 0, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate) is not null)
            return;

        var verificar = PendingIntent.GetBroadcast(contexto, 0, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var agora = DateTime.Now;
        var proxima = agora.Date.AddHours(agora.Hour < 9 ? 9 : agora.Hour < 21 ? 21 : 33);
        alarmes.SetInexactRepeating(AlarmType.Rtc, new DateTimeOffset(proxima).ToUnixTimeMilliseconds(), AlarmManager.IntervalHalfDay, verificar);
    }

    public static bool PodeNotificar(Context contexto)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            contexto.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            return false;
        return (contexto.GetSystemService(Context.NotificationService) as NotificationManager)?.AreNotificationsEnabled() == true;
    }

    /// <summary>Android 13+: pede a permissão de notificar (a janela do próprio Android).</summary>
    public static void PedirPermissao(Activity atividade)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            atividade.RequestPermissions([Manifest.Permission.PostNotifications], CodigoPermissao);
    }

    /// <summary>Abre as configurações de notificação deste app (quando a pessoa negou a permissão).</summary>
    public static void AbrirConfiguracao(Context contexto)
    {
        var intencao = new Intent(global::Android.Provider.Settings.ActionAppNotificationSettings)
            .PutExtra(global::Android.Provider.Settings.ExtraAppPackage, contexto.PackageName)
            .AddFlags(ActivityFlags.NewTask);
        contexto.StartActivity(intencao);
    }

    public static void Notificar(Context contexto, AvisoLembretes aviso)
    {
        if (contexto.GetSystemService(Context.NotificationService) is not NotificationManager notificacoes) return;
        notificacoes.CreateNotificationChannel(new NotificationChannel(Canal, "Lembretes de contas", NotificationImportance.Default)
        {
            Description = "Contas e faturas a vencer, faturas fechando e orçamentos",
        });

        var abrir = new Intent(contexto, typeof(MainActivity))
            .PutExtra(ExtraChave, aviso.Chave)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var aoTocar = PendingIntent.GetActivity(contexto, 1, abrir, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var primeiraLinha = aviso.Texto.Split('\n')[0];
        var notificacao = new Notification.Builder(contexto, Canal)
            .SetSmallIcon(Resource.Drawable.ic_notificacao)
            .SetColor(unchecked((int)0xFF2563EB))
            .SetContentTitle(aviso.Titulo)
            .SetContentText(primeiraLinha)
            .SetStyle(new Notification.BigTextStyle().BigText(aviso.Texto))
            .SetContentIntent(aoTocar)
            .SetAutoCancel(true)
            .Build();
        notificacoes.Notify(IdNotificacao, notificacao);
    }

    /// <summary>A verificação em si, com o banco do app (aberto ou não).</summary>
    public static async Task VerificarAsync(Context contexto, bool todos = false)
    {
        var pasta = contexto.FilesDir!.AbsolutePath;
        await using var servicos = new ServiceCollection().AddInfraestrutura(Path.Combine(pasta, "financas.db")).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(servicos.GetRequiredService<IDbContextFactory<AppDbContext>>());
        var aviso = await VerificacaoLembretes.VerificarAsync(servicos.GetRequiredService<ILembreteService>(), pasta, DateTime.Now, todos);
        if (aviso is not null && PodeNotificar(contexto)) Notificar(contexto, aviso);
    }
}

/// <summary>O alarme das 9h/21h: verifica os lembretes e notifica os novos.</summary>
[BroadcastReceiver(Exported = false)]
public sealed class ReceptorLembretes : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        var pendente = GoAsync();
        var contexto = context.ApplicationContext ?? context;
        _ = Task.Run(async () =>
        {
            try
            {
                await LembretesAndroid.VerificarAsync(contexto);
            }
            catch (Exception ex)
            {
                // Um lembrete que falha não pode derrubar nada: fica no log do Android.
                global::Android.Util.Log.Warn("ControleFinanceiro", $"Lembretes: {ex.Message}");
            }
            finally
            {
                pendente?.Finish();
            }
        });
    }
}

/// <summary>Ao ligar o celular, o Android apaga os alarmes: agenda de novo.</summary>
[BroadcastReceiver(Exported = true)]
[IntentFilter([Intent.ActionBootCompleted])]
public sealed class ReceptorInicio : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Action != Intent.ActionBootCompleted) return;
        LembretesAndroid.Agendar(context);
#if LER_NOTIFICACOES
        VigiaLeitura.Agendar(context);
#endif
    }
}
