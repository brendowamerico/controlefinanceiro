using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Resumos;
using ControleFinanceiro.Core.Seguranca;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// Widget da tela inicial: saldo das contas, o que vence nos próximos 7 dias e botões "− Despesa" / "+ Receita" que
/// abrem o app direto no lançamento. Com o bloqueio do app ligado, os valores ficam escondidos (a tela inicial
/// qualquer um vê). Atualiza a cada 30 minutos e quando o app grava algo, sai para o fundo ou recebe a sincronização.
/// </summary>
// Nome fixo: o widget colocado na tela inicial continua valendo depois de atualizar o app.
[BroadcastReceiver(Name = "br.com.controlefinanceiro.WidgetResumo", Label = "Controle Financeiro", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_resumo_info")]
public sealed class WidgetResumo : AppWidgetProvider
{
    private static readonly SemaphoreSlim Atualizando = new(1, 1);

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null) return;
        var pendente = GoAsync();
        _ = AtualizarAsync(context.ApplicationContext ?? context).ContinueWith(_ => pendente?.Finish());
    }

    /// <summary>Pede a atualização (sem esperar): o app chama ao mudar dados.</summary>
    public static void Atualizar(Context contexto) => _ = AtualizarAsync(contexto.ApplicationContext ?? contexto);

    private static async Task AtualizarAsync(Context contexto)
    {
        try
        {
            var gerenciador = AppWidgetManager.GetInstance(contexto);
            var ids = gerenciador?.GetAppWidgetIds(new ComponentName(contexto, Java.Lang.Class.FromType(typeof(WidgetResumo))));
            if (gerenciador is null || ids is not { Length: > 0 }) return;

            await Atualizando.WaitAsync();
            try
            {
                var resumo = await MontarAsync(contexto);
                var tela = Desenhar(contexto, resumo);
                gerenciador.UpdateAppWidget(ids, tela);
            }
            finally
            {
                Atualizando.Release();
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("ControleFinanceiro", $"Widget: {ex.Message}");
        }
    }

    private static async Task<ResumoTelaInicial> MontarAsync(Context contexto)
    {
        var pasta = contexto.FilesDir!.AbsolutePath;
        await using var servicos = new ServiceCollection().AddInfraestrutura(Path.Combine(pasta, "financas.db")).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(servicos.GetRequiredService<IDbContextFactory<AppDbContext>>());
        var relatorios = servicos.GetRequiredService<IRelatorioService>();

        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var resumo = await relatorios.ResumoDoMesAsync(new DateOnly(hoje.Year, hoje.Month, 1));
        var aVencer = await relatorios.ContasAVencerAsync(ResumoTelaInicial.Dias);
        return ResumoTelaInicial.Montar(resumo.SaldoContas, aVencer, hoje, ConfiguracaoBloqueio.Ler(pasta).Ativo);
    }

    private static RemoteViews Desenhar(Context contexto, ResumoTelaInicial resumo)
    {
        var tela = new RemoteViews(contexto.PackageName, Resource.Layout.widget_resumo);
        tela.SetTextViewText(Resource.Id.widget_saldo, resumo.Saldo);
        tela.SetTextViewText(Resource.Id.widget_vencimentos, resumo.Vencimentos);
        tela.SetTextViewText(Resource.Id.widget_proximo, resumo.Proximo);
        if (resumo.Atrasada) tela.SetTextColor(Resource.Id.widget_proximo, global::Android.Graphics.Color.ParseColor("#DC2626"));

        tela.SetOnClickPendingIntent(Resource.Id.widget_raiz, Abrir(contexto, 20, null));
        tela.SetOnClickPendingIntent(Resource.Id.widget_despesa, Abrir(contexto, 21, "Despesa"));
        tela.SetOnClickPendingIntent(Resource.Id.widget_receita, Abrir(contexto, 22, "Receita"));
        return tela;
    }

    /// <summary>Abre o app (no lançamento, com <paramref name="atalho"/>): o mesmo caminho dos atalhos do ícone.</summary>
    private static PendingIntent Abrir(Context contexto, int codigo, string? atalho)
    {
        var intencao = new Intent(contexto, typeof(MainActivity))
            .SetAction(atalho is null ? Intent.ActionMain : $"cf.widget.{atalho}")
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        if (atalho is not null) intencao.PutExtra(Atalhos.Extra, atalho);
        return PendingIntent.GetActivity(contexto, codigo, intencao, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }
}
