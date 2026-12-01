using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Notificacoes;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Lançamento automático das movimentações de bancos confiáveis, chamado pelo serviço de notificações do Android
/// assim que uma chega (com o app aberto ou não). Sem saber a conta ou o cartão, a movimentação fica para conferir.
/// </summary>
public static class LancadorNotificacoes
{
    // Duas notificações juntas não lançam em paralelo (e a mesma não lança duas vezes).
    private static readonly SemaphoreSlim Fila = new(1, 1);

    /// <summary>Lança se o app do banco for confiável e der para saber onde; devolve se lançou.</summary>
    public static async Task<bool> TentarAsync(IServiceProvider servicos, string pasta, NotificacaoBancaria notificacao)
    {
        if (!CaixaNotificacoes.Confiavel(pasta, notificacao.Pacote)) return false;

        await Fila.WaitAsync();
        try
        {
            await using var db = await servicos.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
            var cartoes = await db.Cartoes.AsNoTracking().ToListAsync();
            var contas = await db.Contas.AsNoTracking().ToListAsync();
            var categorias = await db.Categorias.AsNoTracking().Include(c => c.Subcategorias).ToListAsync();
            var lembrada = CaixaNotificacoes.Origem(pasta, notificacao.Pacote);

            var dados = new DadosNotificacao(notificacao.Valor, notificacao.Tipo, notificacao.Descricao, notificacao.App,
                notificacao.RecebidaEm, notificacao.FinalCartao, notificacao.Texto);
            if (MontadorLancamento.Montar(dados, cartoes, contas, lembrada?.ContaId, lembrada?.CartaoId, categorias) is not { } transacao)
                return false;

            await servicos.GetRequiredService<ITransacaoService>().SalvarAsync(transacao);
            CaixaNotificacoes.MarcarAutomatica(pasta, notificacao.Chave, transacao.Id);
            return true;
        }
        finally
        {
            Fila.Release();
        }
    }
}
