using ControleFinanceiro.Apresentacao.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Apresentacao;

public static class InjecaoDependencia
{
    /// <summary>
    /// Registra as telas compartilhadas. Cada aplicativo registra também a sua implementação de
    /// <see cref="INotificacao"/>, <see cref="IDialogos"/> e <see cref="INavegacao"/>.
    /// </summary>
    public static IServiceCollection AddTelasCompartilhadas(this IServiceCollection services)
    {
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ContasViewModel>();
        services.AddSingleton<TransacoesViewModel>();
        services.AddSingleton<RecorrenciasViewModel>();
        services.AddSingleton<OrcamentosViewModel>();
        services.AddSingleton<MetasViewModel>();
        services.AddSingleton<RegrasViewModel>();
        services.AddSingleton<CartoesViewModel>();
        services.AddSingleton<GraficosViewModel>();
        services.AddSingleton<CategoriasViewModel>();
        services.AddSingleton<ImportacoesViewModel>();
        services.AddSingleton<EmprestimosViewModel>();
        return services;
    }

    /// <summary>As telas compartilhadas, na ordem do menu (para testes e para montar a navegação de cada aplicativo).</summary>
    public static IReadOnlyList<Type> Telas { get; } =
    [
        typeof(DashboardViewModel), typeof(ContasViewModel), typeof(TransacoesViewModel), typeof(RecorrenciasViewModel),
        typeof(OrcamentosViewModel), typeof(MetasViewModel), typeof(EmprestimosViewModel), typeof(CartoesViewModel),
        typeof(GraficosViewModel), typeof(CategoriasViewModel), typeof(RegrasViewModel), typeof(ImportacoesViewModel),
    ];
}
