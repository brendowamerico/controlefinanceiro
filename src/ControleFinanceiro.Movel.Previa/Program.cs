using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ControleFinanceiro.Apresentacao.ViewModels;
using ControleFinanceiro.Movel;
using ControleFinanceiro.Movel.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Previa;

/// <summary>
/// Prévia das telas do celular no Windows. Com CF_CAPTURA (pasta), percorre as telas, salva PNGs e fecha.
/// Use sempre com CF_PASTA_DADOS apontando para uma CÓPIA do banco.
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("CF_CAPTURA") is { Length: > 0 } pasta) App.AoAbrirJanela = (j, s) => CapturarAsync(j, s, pasta);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    private static async Task CapturarAsync(Window janela, ShellViewModel shell, string pasta)
    {
        Directory.CreateDirectory(pasta);

        async Task Capturar(string nome)
        {
            await Task.Delay(1500);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var tamanho = new PixelSize((int)janela.Bounds.Width, (int)janela.Bounds.Height);
                using var imagem = new RenderTargetBitmap(tamanho);
                imagem.Render(janela);
                imagem.Save(Path.Combine(pasta, nome + ".png"));
            });
        }

        while (shell.Iniciando) await Task.Delay(200);
        await Capturar("m01-inicio");

        // Rola o Dashboard até o fim para ver os outros cartões.
        if (janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } rolagem)
        {
            rolagem.Offset = new Vector(0, 700);
            await Capturar("m02-inicio-rolado");
            rolagem.Offset = new Vector(0, 99999);
            await Capturar("m03-inicio-fim");
        }

        var transacoes = App.Servicos.GetRequiredService<TransacoesViewModel>();
        shell.NavegarPara<TransacoesViewModel>();
        await Capturar("m04-transacoes");

        transacoes.NovaCommand.Execute("Despesa");
        await Capturar("m05-nova-despesa");
        transacoes.CancelarCommand.Execute(null);

        if (transacoes.Lista.FirstOrDefault(t => !t.EhTransferencia && !t.EhPagamentoFatura) is { } existente)
        {
            await transacoes.EditarCommand.ExecuteAsync(existente);
            await Capturar("m06-editar");
            transacoes.CancelarCommand.Execute(null);
        }

        transacoes.TipoFiltro = "Despesas";
        await Capturar("m07-filtro-despesas");

        shell.Aviso("Exemplo de aviso rápido na parte de baixo da tela.", "Aviso");
        await Capturar("m08-aviso");

        _ = App.Servicos.GetRequiredService<ControleFinanceiro.Apresentacao.Servicos.IDialogos>()
            .ConfirmarAsync("Excluir transação", "Excluir \"Mercado\"? Esta ação não pode ser desfeita.", "Excluir", destrutivo: true);
        await Capturar("m09-confirmacao");
        shell.ResponderCommand.Execute("0");

        janela.Close();
    }
}
