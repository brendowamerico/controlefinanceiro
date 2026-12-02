using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace ControleFinanceiro.Movel.Android;

[Application]
public class Aplicacao : AvaloniaAndroidApplication<App>
{
    protected Aplicacao(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Banco e configurações na pasta privada do aplicativo (só ele acessa; sai junto ao desinstalar).
        App.PastaDados = FilesDir!.AbsolutePath;
        App.Plataforma = "Android";
        App.NomeAparelho = global::Android.OS.Build.Model is { Length: > 0 } modelo ? modelo : "Celular";
        App.Versao = Version.TryParse(PackageManager?.GetPackageInfo(PackageName!, 0)?.VersionName, out var versao) ? versao : null;
#if LER_NOTIFICACOES
        App.AcessoNotificacoes = () => OuvinteNotificacoes.AcessoLiberado(this);
        App.AbrirAcessoNotificacoes = () => OuvinteNotificacoes.AbrirConfiguracao(this);
        App.ReconectarNotificacoes = () =>
        {
            VigiaLeitura.Agendar(this);
            OuvinteNotificacoes.Reconectar(this);
        };
        App.EstadoLeituraNotificacoes = () => (OuvinteNotificacoes.Atual is not null, OuvinteNotificacoes.Estado(this));
#endif
        App.AtualizarWidget = () => WidgetResumo.Atualizar(this);
        App.CompartilharRelatorio = relatorio => RelatorioPdf.CompartilharAsync(this, relatorio);
        App.DigitalDisponivel = () => Digital.Disponivel(this);
        App.PedirDigital = () => MainActivity.Atual is { } atividade ? Digital.PedirAsync(atividade) : Task.FromResult(false);
        App.ProtegerTela = proteger => MainActivity.Atual?.ProtegerTela(proteger);
        App.AgendarLembretes = refazer => LembretesAndroid.Agendar(this, refazer);
        App.VerificarLembretes = () => _ = Task.Run(async () =>
        {
            try
            {
                await LembretesAndroid.VerificarAsync(this);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("ControleFinanceiro", $"Lembretes ao abrir: {ex.Message}");
            }
        });
        App.NotificacoesPermitidas = () => LembretesAndroid.PodeNotificar(this);
        App.PedirPermissaoNotificacoes = () =>
        {
            if (MainActivity.Atual is { } atividade) LembretesAndroid.PedirPermissao(atividade);
        };
        App.AbrirConfiguracaoNotificacoes = () => LembretesAndroid.AbrirConfiguracao(this);
        App.MostrarNotificacao = aviso => LembretesAndroid.Notificar(this, aviso);
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
