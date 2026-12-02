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
    /// <summary>O serviço ligado agora (nulo quando o Android o desligou).</summary>
    public static OuvinteNotificacoes? Atual { get; private set; }

    /// <summary>Ligado (ou religado): lê também as notificações que chegaram enquanto estava desligado e ainda estão na barra.</summary>
    public override void OnListenerConnected()
    {
        base.OnListenerConnected();
        Atual = this;
        _ = Task.Run(LerAbertas);
    }

    /// <summary>A Xiaomi e outros desligam o serviço para poupar bateria: pede ao Android para religar.</summary>
    public override void OnListenerDisconnected()
    {
        if (ReferenceEquals(Atual, this)) Atual = null;
        base.OnListenerDisconnected();
        PedirReligar(this);
        // Se o pedido não bastar (Xiaomi), religa o componente daqui a pouco.
        var app = ApplicationContext ?? this;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (Atual is null) Religar(app);
        });
    }

    public override void OnNotificationPosted(StatusBarNotification? sbn) => Processar(sbn);

    // Diagnóstico mostrado na tela (memória do processo: o serviço roda no mesmo processo do app).
    private static DateTime? _ultimaProcura;
    private static int _abertasVistas;
    private static string? _ultimoErro;

    /// <summary>Uma frase sobre a leitura: ligada (e o que viu na última procura) ou parada pelo Android.</summary>
    public static string Estado(Context contexto)
    {
        if (!AcessoLiberado(contexto)) return "Acesso não liberado.";
        if (Atual is null)
            return "Leitura PARADA: o Android desligou o serviço. Toque em \"Religar a leitura\". Se continuar parada, toque em " +
                   "\"Abrir o acesso às notificações\", desligue o Controle Financeiro, ligue de novo e volte para cá.";
        var procura = _ultimaProcura is { } quando
            ? $" Última procura às {quando:HH:mm}: {_abertasVistas} notificação(ões) aberta(s) na barra."
            : string.Empty;
        return "Leitura ligada." + procura + (_ultimoErro is { } erro ? $" Último erro: {erro}" : string.Empty);
    }

    /// <summary>As notificações abertas na barra agora (as já guardadas não se repetem).</summary>
    public void LerAbertas()
    {
        try
        {
            var abertas = GetActiveNotifications() ?? [];
            _ultimaProcura = DateTime.Now;
            _abertasVistas = abertas.Length;
            foreach (var sbn in abertas) Processar(sbn);
        }
        catch (Exception ex)
        {
            _ultimoErro = ex.Message;
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Notificações abertas: {ex.Message}");
        }
    }

    private void Processar(StatusBarNotification? sbn)
    {
        try
        {
            if (sbn?.Notification is not { } notificacao || sbn.PackageName is not { } pacote || pacote == PackageName) return;
            // Resumo de grupo repete as notificações do grupo; só vale quando é a única do grupo.
            if ((notificacao.Flags & NotificationFlags.GroupSummary) != 0 && TemOutraNoGrupo(sbn)) return;

            var quando = DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime).LocalDateTime;
            var pasta = FilesDir!.AbsolutePath;
            var extras = notificacao.Extras;
            var app = Core.Notificacoes.NomesBancos.Amigavel(pacote, NomeDoApp(pacote, extras));
            var titulo = extras?.GetCharSequence(Notification.ExtraTitle)?.ToString();
            var texto = extras?.GetCharSequence(Notification.ExtraBigText)?.ToString() ?? extras?.GetCharSequence(Notification.ExtraText)?.ToString();
            // Alguns apps põem o texto só nas linhas (InboxStyle) ou no resumo.
            if (string.IsNullOrWhiteSpace(texto) && extras?.GetCharSequenceArray(Notification.ExtraTextLines) is { Length: > 0 } linhas)
                texto = string.Join("\n", linhas.Select(l => l?.ToString()));
            if (string.IsNullOrWhiteSpace(texto)) texto = extras?.GetCharSequence(Notification.ExtraSummaryText)?.ToString();

            // Para a tela mostrar que a leitura está funcionando (só o nome do app, nada do conteúdo).
            CaixaNotificacoes.RegistrarLida(pasta, app, Core.Notificacoes.LeitorNotificacaoBancaria.Ler(titulo, texto) is not null, quando);
            if (string.IsNullOrWhiteSpace(texto) && string.IsNullOrWhiteSpace(titulo)) return;

            if (CaixaNotificacoes.Registrar(pasta, pacote, app, titulo, texto, quando) is { } nova &&
                CaixaNotificacoes.Confiavel(pasta, pacote))
                _ = LancarAsync(pasta, nova);
        }
        catch (Exception ex)
        {
            // Nunca derrubar o serviço por causa de uma notificação estranha.
            _ultimoErro = ex.Message;
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Notificação ignorada: {ex.Message}");
        }
    }

    private bool TemOutraNoGrupo(StatusBarNotification resumo)
    {
        try
        {
            return (GetActiveNotifications() ?? []).Any(s => s.Key != resumo.Key && s.GroupKey == resumo.GroupKey &&
                                                             (s.Notification!.Flags & NotificationFlags.GroupSummary) == 0);
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Ao abrir o app (e a cada meia hora, pelo alarme da vigia): lê as notificações abertas, ou religa o serviço se o
    /// Android o desligou. Primeiro pede com jeito (RequestRebind); se em 3 segundos ele não ligou (a Xiaomi ignora o
    /// pedido), desliga e liga o próprio serviço, o mesmo que a pessoa faria em Acesso a notificações.
    /// </summary>
    public static async Task ReconectarAsync(Context contexto)
    {
        if (!AcessoLiberado(contexto)) return;
        if (Atual is { } ligado)
        {
            await Task.Run(ligado.LerAbertas);
            return;
        }

        PedirReligar(contexto);
        await Task.Delay(TimeSpan.FromSeconds(3));
        if (Atual is null) Religar(contexto);
    }

    public static void Reconectar(Context contexto) => _ = ReconectarAsync(contexto);

    private static DateTime _ultimaReligacao;

    /// <summary>Desliga e liga o componente do serviço: o Android desfaz a ligação antiga e liga de novo.</summary>
    private static void Religar(Context contexto)
    {
        if (!AcessoLiberado(contexto)) return;
        if (DateTime.Now - _ultimaReligacao < TimeSpan.FromSeconds(30)) return;
        _ultimaReligacao = DateTime.Now;
        try
        {
            var componente = new ComponentName(contexto, Java.Lang.Class.FromType(typeof(OuvinteNotificacoes)));
            var pacotes = contexto.PackageManager!;
            pacotes.SetComponentEnabledSetting(componente, global::Android.Content.PM.ComponentEnabledState.Disabled,
                global::Android.Content.PM.ComponentEnableOption.DontKillApp);
            pacotes.SetComponentEnabledSetting(componente, global::Android.Content.PM.ComponentEnabledState.Enabled,
                global::Android.Content.PM.ComponentEnableOption.DontKillApp);
            PedirReligar(contexto);
        }
        catch (Exception ex)
        {
            _ultimoErro = ex.Message;
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Religar o serviço: {ex.Message}");
        }
    }

    private static void PedirReligar(Context contexto)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24))
                RequestRebind(new ComponentName(contexto, Java.Lang.Class.FromType(typeof(OuvinteNotificacoes))));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Religar a leitura: {ex.Message}");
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
            App.AtualizarWidget?.Invoke();
        }
        catch (Exception ex)
        {
            // Não lançou: a movimentação continua na lista para conferir.
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Lançamento automático: {ex.Message}");
        }
    });

    /// <summary>
    /// O nome do app (ex.: "Next"). A própria notificação traz os dados do app que a postou; a busca pelo pacote é a
    /// segunda opção (no Android 11+ ela só enxerga os apps declarados no manifesto).
    /// </summary>
    private string? NomeDoApp(string pacote, Bundle? extras)
    {
        var gerenciador = PackageManager!;
        try
        {
#pragma warning disable CA1422, CS0618 // GetParcelable(string) está obsoleto no Android 13, mas é o que existe nos anteriores
            if (extras?.GetParcelable("android.appInfo") is global::Android.Content.PM.ApplicationInfo infoNaNotificacao &&
                gerenciador.GetApplicationLabel(infoNaNotificacao)?.ToString() is { Length: > 0 } nome)
                return nome;
#pragma warning restore CA1422, CS0618
        }
        catch (Exception)
        {
            // Segue para a busca pelo pacote.
        }

        try
        {
            var info = gerenciador.GetApplicationInfo(pacote, 0);
            return gerenciador.GetApplicationLabel(info)?.ToString();
        }
        catch (Exception)
        {
            return null;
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

/// <summary>
/// Vigia da leitura: a cada meia hora (sem acordar o celular; só quando ele já está em uso) confere se o Android
/// desligou o serviço de notificações e o religa. Também é armada ao ligar o celular.
/// </summary>
[BroadcastReceiver(Exported = false)]
public sealed class VigiaLeitura : BroadcastReceiver
{
    public static void Agendar(Context contexto)
    {
        if (contexto.GetSystemService(Context.AlarmService) is not AlarmManager alarmes) return;
        var intencao = new Intent(contexto, typeof(VigiaLeitura));
        if (PendingIntent.GetBroadcast(contexto, 1, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate) is not null) return;

        var conferir = PendingIntent.GetBroadcast(contexto, 1, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        alarmes.SetInexactRepeating(AlarmType.ElapsedRealtime, global::Android.OS.SystemClock.ElapsedRealtime() + AlarmManager.IntervalHalfHour,
            AlarmManager.IntervalHalfHour, conferir);
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        var pendente = GoAsync();
        var contexto = context.ApplicationContext ?? context;
        _ = Task.Run(async () =>
        {
            try
            {
                await OuvinteNotificacoes.ReconectarAsync(contexto);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("ControleFinanceiro", $"Vigia da leitura: {ex.Message}");
            }
            finally
            {
                pendente?.Finish();
            }
        });
    }
}
#endif
