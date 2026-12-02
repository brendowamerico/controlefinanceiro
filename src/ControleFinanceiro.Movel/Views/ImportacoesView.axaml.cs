using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ControleFinanceiro.Apresentacao.ViewModels;
using ControleFinanceiro.Apresentacao.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Views;

public partial class ImportacoesView : UserControl
{
    public ImportacoesView() => InitializeComponent();

    private ImportacoesViewModel? Tela => DataContext as ImportacoesViewModel;

    /// <summary>
    /// Escolhe o arquivo no seletor do Android (Downloads, Drive...) e copia para a pasta do app: a leitura do
    /// extrato trabalha com um caminho de arquivo, e o seletor entrega só o conteúdo.
    /// </summary>
    private async void EscolherArquivo(object? sender, RoutedEventArgs e)
    {
        if (Tela is not { } tela || TopLevel.GetTopLevel(this)?.StorageProvider is not { } armazenamento) return;
        try
        {
            var escolhidos = await armazenamento.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Escolha o extrato ou a fatura (PDF ou OFX)",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Extrato ou fatura")
                    {
                        Patterns = ["*.pdf", "*.ofx"],
                        MimeTypes = ["application/pdf", "application/x-ofx", "application/ofx", "text/plain", "application/octet-stream"],
                    },
                ],
            });
            if (escolhidos.Count == 0) return;

            var pasta = Path.Combine(App.PastaDados, "importar");
            if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true);
            Directory.CreateDirectory(pasta);

            var nome = string.Join("_", escolhidos[0].Name.Split(Path.GetInvalidFileNameChars()));
            var caminho = Path.Combine(pasta, nome.Length > 0 ? nome : "extrato");
            await using (var origem = await escolhidos[0].OpenReadAsync())
            await using (var destino = File.Create(caminho))
            {
                await origem.CopyToAsync(destino);
            }

            await tela.AbrirArquivoAsync(caminho);
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
            App.Servicos.GetService<INotificacao>()?.Erro("Não foi possível abrir o arquivo escolhido.");
        }
    }

    private void Filtrar(object? sender, RoutedEventArgs e)
    {
        if (Tela is { } tela && sender is Button { Tag: string filtro }) tela.FiltroStatus = filtro;
    }
}
