using ControleFinanceiro.Apresentacao;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Serviços do aplicativo para celular: os mesmos dados e telas do Windows, com avisos e diálogos próprios.</summary>
public static class Composicao
{
    public static ServiceProvider Criar(string pastaDados)
    {
        var services = new ServiceCollection();
        services.AddInfraestrutura(Path.Combine(pastaDados, "financas.db"));
        services.AddTelasCompartilhadas();

        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<INavegacao>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<INotificacao>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<IDialogos, DialogosMovel>();
        services.AddSingleton<ICofreSincronizacao, CofreSincronizacaoArquivo>();
        // Pasta no celular: a escolhida no seletor do Android (o Drive inclusive), não um caminho de disco.
        services.AddSingleton<ControleFinanceiro.Infrastructure.Sincronizacao.ArmazenamentosSync>();
        services.AddSingleton<IArmazenamentosSync, ArmazenamentosMovel>();
        services.AddSingleton<Sincronizador>();
        services.AddSingleton<SincronizacaoMovelViewModel>();
        services.AddSingleton<NotificacoesBancosViewModel>();
        services.AddSingleton<MaisViewModel>();
        services.AddSingleton<BloqueioViewModel>();
        services.AddSingleton<BloqueioConfigViewModel>();
        services.AddSingleton<LembretesConfigViewModel>();
        services.AddSingleton<AparenciaViewModel>();
        services.AddSingleton<RelatorioMesViewModel>();
        return services.BuildServiceProvider();
    }
}
