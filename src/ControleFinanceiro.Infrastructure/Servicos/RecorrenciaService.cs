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

    /// <summary>Meses de histórico analisados nas sugestões, além do mês atual.</summary>
    private const int MesesAnalisados = 6;

    public async Task<IReadOnlyList<SugestaoRecorrencia>> SugerirAsync()
    {
        var hoje = Hoje;
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-MesesAnalisados);

        await using var db = await fabrica.CreateDbContextAsync();
        var existentes = (await db.Recorrencias.AsNoTracking().Select(r => r.Descricao).ToListAsync())
            .Select(ChaveDescricao)
            .ToHashSet();

        var historico = await db.Transacoes.AsNoTracking()
            .Include(t => t.Conta)
            .Include(t => t.CartaoCredito)
            .Where(t => t.Data >= inicio && t.Data <= hoje && t.Situacao != SituacaoTransacao.Pendente)
            .Where(t => t.RecorrenciaId == null && t.PagamentoFaturaCartaoId == null && t.Parcela == null && t.TransacaoPrincipalId == null)
            .Where(t => (t.Categoria == null || !t.Categoria.MovimentacaoInterna) && (t.Subcategoria == null || !t.Subcategoria.MovimentacaoInterna))
            .ToListAsync();

        var sugestoes = new List<SugestaoRecorrencia>();
        foreach (var grupo in historico.GroupBy(t => (Chave: ChaveDescricao(t.Descricao), t.Tipo, t.ContaId, t.CartaoCreditoId)))
        {
            if (grupo.Key.Chave.Length < 3 || existentes.Contains(grupo.Key.Chave)) continue;

            var porMes = grupo.GroupBy(t => (t.Data.Year, t.Data.Month)).ToList();
            // Uma vez por mês, em pelo menos 3 meses, e ainda ativa (visto nos últimos 40 dias).
            if (porMes.Count(m => m.Count() == 1) < 3 || grupo.Count() > porMes.Count + 1) continue;
            var ultima = grupo.MaxBy(t => t.Data)!;
            if (ultima.Data < hoje.AddDays(-40)) continue;

            var valores = grupo.Select(t => t.Valor).ToList();
            var (menor, maior) = (valores.Min(), valores.Max());
            if (menor <= 0) continue;
            var variacao = maior / menor;
            if (variacao > 1.6m) continue; // valores muito diferentes: não parece uma cobrança fixa

            var variavel = variacao > 1.05m;
            var valor = variavel ? Math.Round(valores.Average(), 2) : ultima.Valor;

            var dias = grupo.Select(t => t.Data.Day).OrderBy(d => d).ToList();
            var dia = dias[dias.Count / 2];
            var proxima = ProximaNoDia(ultima.Data, dia);
            while (proxima < hoje) proxima = ProximaNoDia(proxima, dia);

            var categoria = grupo.Where(t => t.CategoriaId != null)
                .GroupBy(t => (t.CategoriaId, t.SubcategoriaId))
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault();

            sugestoes.Add(new SugestaoRecorrencia(
                ultima.Descricao, valor, variavel, grupo.Key.Tipo, grupo.Key.ContaId, grupo.Key.CartaoCreditoId,
                categoria.CategoriaId, categoria.SubcategoriaId, proxima, porMes.Count,
                ultima.Conta?.Nome ?? (ultima.CartaoCredito is { } cartao ? $"💳 {cartao.Nome}" : string.Empty)));
        }

        return sugestoes.OrderByDescending(s => s.Meses).ThenByDescending(s => s.Valor).ToList();
    }

    /// <summary>Descrição sem números (datas, parcelas, códigos) para agrupar cobranças do mesmo estabelecimento.</summary>
    private static string ChaveDescricao(string descricao) =>
        System.Text.RegularExpressions.Regex.Replace(Core.Util.Texto.Normalizar(descricao), @"[\d\W_]+", " ").Trim();

    /// <summary>Mesmo dia no mês seguinte (ajustado ao fim de meses curtos).</summary>
    private static DateOnly ProximaNoDia(DateOnly data, int dia)
    {
        var mes = new DateOnly(data.Year, data.Month, 1).AddMonths(1);
        return new DateOnly(mes.Year, mes.Month, Math.Min(dia, DateTime.DaysInMonth(mes.Year, mes.Month)));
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
                    // Dois aparelhos sincronizados geram a mesma ocorrência: com o mesmo Uid, ela não se duplica.
                    Uid = Entidade.UidDerivado($"recorrencia:{recorrencia.Uid}:{numero}"),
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
