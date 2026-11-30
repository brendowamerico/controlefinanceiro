using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Backups do banco: lista, backup manual, cópia para outro lugar e restauração.</summary>
public partial class BackupViewModel(INotificacao notificacao, IDialogos dialogos, IBackupService backups, IServiceProvider servicos)
    : PaginaViewModel(notificacao)
{
    private const string FiltroArquivos = "Backup do Controle Financeiro (*.db)|*.db";

    /// <summary>Estado da atualização (versão instalada, versão nova, download), o mesmo mostrado no menu.</summary>
    public MainViewModel Principal => servicos.GetRequiredService<MainViewModel>();

    /// <summary>Abre no navegador a página com todas as versões publicadas e o que mudou em cada uma.</summary>
    [RelayCommand]
    private static void AbrirPaginaVersoes() =>
        Process.Start(new ProcessStartInfo($"https://github.com/{Atualizador.Repositorio}/releases") { UseShellExecute = true });

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UltimoBackup), nameof(TemBackups))]
    private IReadOnlyList<Backup> _lista = [];

    public string PastaBackups => backups.PastaBackups;
    public bool TemBackups => Lista.Count > 0;
    public Backup? UltimoBackup => Lista.FirstOrDefault();

    public override Task CarregarAsync() => ExecutarAsync(() =>
    {
        Lista = backups.Listar();
        return Task.CompletedTask;
    });

    [RelayCommand]
    private async Task FazerBackup()
    {
        Backup? criado = null;
        if (await ExecutarAsync(async () => criado = await backups.CriarAsync(TipoBackup.Manual)))
        {
            Notificacao.Sucesso($"Backup criado: {criado!.NomeArquivo}");
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task SalvarCopia()
    {
        var destino = dialogos.SalvarArquivo("Salvar cópia dos dados", FiltroArquivos,
            $"ControleFinanceiro_{DateTime.Now:yyyy-MM-dd}.db");
        if (destino is null) return;

        if (await ExecutarAsync(() => backups.SalvarCopiaAsync(destino)))
            Notificacao.Sucesso($"Cópia salva em {destino}");
    }

    [RelayCommand]
    private Task Restaurar(Backup? backup) =>
        backup is null ? Task.CompletedTask : RestaurarArquivoAsync(backup.Caminho, $"o backup de {backup.CriadoEm:dd/MM/yyyy HH:mm}");

    [RelayCommand]
    private Task RestaurarDeArquivo()
    {
        var arquivo = dialogos.SelecionarArquivo("Restaurar dados de um arquivo", FiltroArquivos);
        return arquivo is null ? Task.CompletedTask : RestaurarArquivoAsync(arquivo, $"o arquivo \"{Path.GetFileName(arquivo)}\"");
    }

    private async Task RestaurarArquivoAsync(string arquivo, string descricao)
    {
        if (!await dialogos.ConfirmarAsync("Restaurar backup",
                $"Os dados atuais serão substituídos pelos de {descricao}.\n\n" +
                "Antes disso, os dados atuais são guardados num backup \"Antes de restaurar\", para você poder voltar atrás.",
                "Restaurar", destrutivo: true))
            return;

        if (await ExecutarAsync(() => backups.RestaurarAsync(arquivo)))
        {
            // Os dados voltaram no tempo: a sincronização deste computador é desligada (para não misturar com os outros aparelhos).
            var sincronizador = servicos.GetRequiredService<Sincronizador>();
            if (sincronizador.Ativa)
            {
                await ExecutarAsync(sincronizador.DesativarAsync);
                Notificacao.Aviso("Dados restaurados. A sincronização foi desativada neste computador: para voltar a sincronizar, " +
                                  "entre de novo em Sincronização (os dados restaurados serão substituídos pelos da sincronização).");
                await CarregarAsync();
                return;
            }

            Notificacao.Sucesso("Dados restaurados. As telas mostram os dados do backup ao serem abertas.");
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private void AbrirPasta()
    {
        Directory.CreateDirectory(PastaBackups);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{PastaBackups}\"") { UseShellExecute = true });
    }
}
