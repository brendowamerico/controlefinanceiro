using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Gera as transações dos lançamentos recorrentes. Em conta, entram como pendentes até o fim do mês seguinte
/// (aparecem no saldo previsto e são conciliadas pela importação do extrato); no cartão, entram efetivadas
/// no dia da cobrança. Cada ocorrência é gerada uma única vez: se o usuário excluir uma, ela não volta.
/// </summary>
public sealed class RecorrenciaService(IDbContextFactory<AppDbContext> fabrica, TimeProvider relogio) : IRecorrenciaService
{
    /// <summary>Evita que uma recorrência com início muito antigo gere milhares de lançamentos de uma vez.</summary>
    private const int LimitePorRecorrencia = 500;

    private DateOnly Hoje => DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);

    public async Task<IReadOnlyList<Recorrencia>> ListarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var lista = await db.Recorrencias.AsNoTracking()
            .Include(r => r.Categoria)
            .Include(r => r.Subcategoria)
            .Include(r => r.Conta)
            .Include(r => r.CartaoCredito)
            .ToListAsync();

        return lista
            .OrderByDescending(r => r.Ativa && r.ProximaData is not null)
            .ThenBy(r => r.ProximaData)
            .ThenBy(r => r.Descricao)
            .ToList();
    }

    public async Task SalvarAsync(Recorrencia recorrencia)
    {
        Validar(recorrencia);

        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        recorrencia.Descricao = recorrencia.Descricao.Trim();
        recorrencia.Categoria = null;
        recorrencia.Subcategoria = null;
        recorrencia.Conta = null;
        recorrencia.CartaoCredito = null;
        if (recorrencia.CartaoCreditoId is not null) recorrencia.ContaId = null;

        if (recorrencia.SubcategoriaId is { } subcategoriaId &&
            !await db.Subcategorias.AnyAsync(s => s.Id == subcategoriaId && s.CategoriaId == recorrencia.CategoriaId))
            recorrencia.SubcategoriaId = null;

        if (recorrencia.Id == 0)
        {
            recorrencia.ProximaOcorrencia = 0;
            db.Recorrencias.Add(recorrencia);
        }
        else
        {
            // Os pendentes futuros são refeitos com os dados novos; o que já foi confirmado ou ficou para trás não muda.
            await RemoverPendentesFuturosAsync(db, recorrencia.Id);
            recorrencia.ProximaOcorrencia = PrimeiraOcorrenciaAPartirDe(recorrencia, Hoje);
            db.Entry(recorrencia).State = EntityState.Modified;
        }

        await db.SaveChangesAsync();
        await GerarAsync(db, recorrencia);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        await RemoverPendentesFuturosAsync(db, id);
        await db.Transacoes.Where(t => t.RecorrenciaId == id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.RecorrenciaId, (int?)null)
            .SetProperty(t => t.RecorrenciaNumero, (int?)null));
        await db.Recorrencias.Where(r => r.Id == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task<int> GerarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var total = 0;
        foreach (var recorrencia in await db.Recorrencias.Where(r => r.Ativa).ToListAsync())
            total += await GerarAsync(db, recorrencia);

        await db.SaveChangesAsync();
        return total;
    }

    private async Task<int> GerarAsync(AppDbContext db, Recorrencia recorrencia)
    {
        if (!recorrencia.Ativa) return 0;

        var cartao = recorrencia.CartaoCreditoId is { } cartaoId
            ? await db.Cartoes.AsNoTracking().FirstAsync(c => c.Id == cartaoId)
            : null;

        // Em conta, o lançamento previsto aparece com antecedência; no cartão, só quando a cobrança acontece.
        var hoje = Hoje;
        var horizonte = cartao is null ? new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(2).AddDays(-1) : hoje;

        var existentes = (await db.Transacoes
                .Where(t => t.RecorrenciaId == recorrencia.Id && t.RecorrenciaNumero != null)
                .Select(t => t.RecorrenciaNumero!.Value)
                .ToListAsync())
            .ToHashSet();

        var criadas = 0;
        while (criadas < LimitePorRecorrencia)
        {
            var numero = recorrencia.ProximaOcorrencia;
            var data = recorrencia.DataDaOcorrencia(numero);
            if (data > horizonte || (recorrencia.DataFim is { } fim && data > fim)) break;

            if (!existentes.Contains(numero))
            {
                db.Transacoes.Add(new Transacao
                {
                    Data = data,
                    Descricao = recorrencia.Descricao,
                    Valor = recorrencia.Valor,
                    Tipo = recorrencia.Tipo,
                    Situacao = cartao is null ? SituacaoTransacao.Pendente : SituacaoTransacao.Efetivada,
                    CategoriaId = recorrencia.CategoriaId,
                    SubcategoriaId = recorrencia.SubcategoriaId,
                    ContaId = recorrencia.ContaId,
                    CartaoCreditoId = recorrencia.CartaoCreditoId,
                    MesFatura = cartao?.CalcularMesFatura(data),
                    Observacao = recorrencia.Observacao,
                    RecorrenciaId = recorrencia.Id,
                    RecorrenciaNumero = numero,
                });
                criadas++;
            }

            recorrencia.ProximaOcorrencia++;
        }

        return criadas;
    }

    private Task RemoverPendentesFuturosAsync(AppDbContext db, int recorrenciaId)
    {
        var hoje = Hoje;
        return db.Transacoes
            .Where(t => t.RecorrenciaId == recorrenciaId && t.Situacao == SituacaoTransacao.Pendente && t.Data >= hoje)
            .ExecuteDeleteAsync();
    }

    private static int PrimeiraOcorrenciaAPartirDe(Recorrencia recorrencia, DateOnly data)
    {
        var numero = 0;
        while (recorrencia.DataDaOcorrencia(numero) < data) numero++;
        return numero;
    }

    private static void Validar(Recorrencia r)
    {
        if (string.IsNullOrWhiteSpace(r.Descricao)) throw new RegraNegocioException("Informe a descrição.");
        if (r.Valor <= 0) throw new RegraNegocioException("O valor deve ser maior que zero.");
        if (r.ContaId is null && r.CartaoCreditoId is null) throw new RegraNegocioException("Selecione uma conta ou um cartão de crédito.");
        if (r.CartaoCreditoId is not null && r.Tipo == TipoTransacao.Receita)
            throw new RegraNegocioException("No cartão de crédito só há despesas recorrentes. Para uma receita, escolha uma conta.");
        if (r.DataFim is { } fim && fim < r.DataInicio)
            throw new RegraNegocioException("A data final deve ser igual ou posterior à do primeiro lançamento.");
    }
}
