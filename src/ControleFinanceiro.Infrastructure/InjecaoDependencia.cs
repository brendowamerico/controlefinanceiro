using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Servicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Infrastructure;

public static class InjecaoDependencia
{
    public static IServiceCollection AddInfraestrutura(this IServiceCollection services, string caminhoBanco)
    {
        services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite($"Data Source={caminhoBanco}"));

        // Layouts de PDF suportados — adicione aqui novos bancos.
        services.AddSingleton<ILayoutExtratoPdf, LayoutBradescoNextPdf>();

        services.AddSingleton<IContaService, ContaService>();
        services.AddSingleton<ICategoriaService, CategoriaService>();
        services.AddSingleton<ICartaoService, CartaoService>();
        services.AddSingleton<ITransacaoService, TransacaoService>();
        services.AddSingleton<IRelatorioService, RelatorioService>();
        services.AddSingleton<IImportacaoService, ImportacaoService>();
        services.AddSingleton<IRecorrenciaService>(sp => new RecorrenciaService(
            sp.GetRequiredService<IDbContextFactory<AppDbContext>>(), TimeProvider.System));
        services.AddSingleton<IBackupService>(sp => new BackupService(
            sp.GetRequiredService<IDbContextFactory<AppDbContext>>(), caminhoBanco, TimeProvider.System));
        return services;
    }
}
