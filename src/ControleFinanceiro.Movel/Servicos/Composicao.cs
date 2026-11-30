using ControleFinanceiro.Apresentacao;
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
        return services.BuildServiceProvider();
    }
}
