using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>Olhar para frente: previsão de saldo, contas a vencer e patrimônio; e os relatórios por etiqueta e exportáveis.</summary>
public sealed partial class RelatorioService
{
    /// <summary>
    /// Faturas vencidas há mais tempo que isso são consideradas pagas por fora do aplicativo (ex.: pagamento importado
    /// do extrato sem vínculo com o cartão) e não entram na previsão nem nos alertas.
    /// </summary>
    private const int DiasMaximosFaturaVencida = 45;

    private DateOnly Hoje => DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);

    public async Task<PrevisaoSaldo> PrevisaoSaldoAsync(int meses)
    {
        meses = Math.Clamp(meses, 1, 24);
        var hoje = Hoje;
        var primeiroMes = PrimeiroDia(hoje);
        var fimHorizonte = Intervalo(primeiroMes.AddMonths(meses - 1)).Fim;

        var saldoAtual = (await contas.ListarComSaldoAsync()).Where(c => c.Conta.Ativa).Sum(c => c.Saldo);

        await using var db = await fabrica.CreateDbContextAsync();
        var eventos = new List<EventoPrevisto>();

        // Pendentes em conta (os atrasados contam como se fossem pagos hoje).
        var pendentes = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId != null && t.Conta!.Ativa && t.Situacao == SituacaoTransacao.Pendente && t.Data <= fimHorizonte)
            .Select(t => new { t.Data, t.Descricao, t.Valor, t.Tipo })
            .ToListAsync();
        eventos.AddRange(pendentes.Select(p => new EventoPrevisto(Max(p.Data, hoje), p.Descricao, Sinal(p.Tipo, p.Valor))));

        // Próximas ocorrências dos recorrentes que ainda não viraram lançamento.
        var comprasFuturas = new List<(int CartaoId, DateOnly Mes, decimal Valor)>();
        var recorrencias = await db.Recorrencias.AsNoTracking().Include(r => r.Conta).Include(r => r.CartaoCredito)
            .Where(r => r.Ativa).ToListAsync();
        foreach (var r in recorrencias)
        {
            for (var n = r.ProximaOcorrencia; n < r.ProximaOcorrencia + 500; n++)
            {
                var data = r.DataDaOcorrencia(n);
                if (data > fimHorizonte || (r.DataFim is { } fim && data > fim)) break;
                if (data < hoje) continue;

                if (r.CartaoCredito is { } cartao)
                    comprasFuturas.Add((cartao.Id, cartao.CalcularMesFatura(data), Sinal(r.Tipo, r.Valor) * -1));
                else if (r.Conta?.Ativa == true)
                    eventos.Add(new EventoPrevisto(data, r.Descricao, Sinal(r.Tipo, r.Valor)));
            }
        }

        // Faturas em aberto (inclusive parcelas futuras e assinaturas previstas) saem da conta no vencimento.
        foreach (var fatura in await FaturasEmAbertoAsync(db, comprasFuturas))
        {
            if (fatura.Vencimento > fimHorizonte || fatura.Vencimento < hoje.AddDays(-DiasMaximosFaturaVencida)) continue;
            eventos.Add(new EventoPrevisto(Max(fatura.Vencimento, hoje), $"Fatura {fatura.Cartao.Nome} ({fatura.Mes:MM/yyyy})", -fatura.Total));
        }

        eventos = eventos.OrderBy(e => e.Data).ThenBy(e => e.Valor).ToList();

        var pontos = new List<PontoPrevisao>();
        var saldo = saldoAtual;
        for (var i = 0; i < meses; i++)
        {
            var (inicio, fim) = Intervalo(primeiroMes.AddMonths(i));
            var doMes = eventos.Where(e => e.Data >= inicio && e.Data <= fim).ToList();
            var entradas = doMes.Where(e => e.Valor > 0).Sum(e => e.Valor);
            var saidas = -doMes.Where(e => e.Valor < 0).Sum(e => e.Valor);
            saldo += entradas - saidas;
            pontos.Add(new PontoPrevisao(inicio, saldo, entradas, saidas));
        }

        // Menor saldo ao longo do caminho (não só no fim de cada mês) e o primeiro dia negativo.
        var corrente = saldoAtual;
        var (menorData, menor) = (hoje, saldoAtual);
        DateOnly? primeiroNegativo = saldoAtual < 0 ? hoje : null;
        foreach (var grupo in eventos.GroupBy(e => e.Data))
        {
            corrente += grupo.Sum(e => e.Valor);
            if (corrente < menor) (menorData, menor) = (grupo.Key, corrente);
            if (corrente < 0 && primeiroNegativo is null) primeiroNegativo = grupo.Key;
        }

        return new PrevisaoSaldo(saldoAtual, pontos, eventos, menorData, menor) { PrimeiroNegativo = primeiroNegativo };
    }

    public async Task<IReadOnlyList<ContaAVencer>> ContasAVencerAsync(int dias = 7)
    {
        var hoje = Hoje;
        var limite = hoje.AddDays(dias);
        await using var db = await fabrica.CreateDbContextAsync();

        var pendentes = await db.Transacoes.AsNoTracking()
            .Include(t => t.Conta)
            .Where(t => t.ContaId != null && t.Conta!.Ativa && t.Situacao == SituacaoTransacao.Pendente && t.Data <= limite)
            .ToListAsync();

        // Transação dividida (ex.: parcela de empréstimo com os juros à parte) é uma conta só, com o valor total.
        var partes = pendentes.Where(t => t.TransacaoPrincipalId is not null)
            .GroupBy(t => t.TransacaoPrincipalId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.ValorComSinal));
        var lista = pendentes
            .Where(t => t.TransacaoPrincipalId is null)
            .Select(t => new ContaAVencer(t.Descricao, t.Data, t.ValorComSinal + partes.GetValueOrDefault(t.Id), t.Conta!.Nome, TransacaoId: t.Id))
            .ToList();

        foreach (var fatura in await FaturasEmAbertoAsync(db, []))
        {
            if (fatura.Vencimento > limite || fatura.Vencimento < hoje.AddDays(-DiasMaximosFaturaVencida)) continue;
            lista.Add(new ContaAVencer($"Fatura {fatura.Cartao.Nome} ({fatura.Mes:MM/yyyy})", fatura.Vencimento, -fatura.Total,
                fatura.Cartao.Nome, CartaoId: fatura.Cartao.Id, MesFatura: fatura.Mes));
        }

        return lista.OrderBy(c => c.Vencimento).ThenBy(c => c.Valor).ToList();
    }

    public async Task<IReadOnlyList<PatrimonioNaData>> EvolucaoPatrimonioAsync(DateOnly mesFinal, int meses)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var saldoInicial = (await db.Contas.AsNoTracking().Where(c => c.Ativa).Select(c => c.SaldoInicial).ToListAsync()).Sum();

        var movimentosConta = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId != null && t.Conta!.Ativa && t.Situacao != SituacaoTransacao.Pendente)
            .Select(t => new { t.Data, t.Valor, t.Tipo })
            .ToListAsync();

        // Dívida no cartão: compras (menos estornos) até a data, menos os pagamentos de fatura feitos até a data.
        var comprasCartao = await db.Transacoes.AsNoTracking()
            .Where(t => t.CartaoCreditoId != null)
            .Select(t => new { t.Data, t.Valor, t.Tipo })
            .ToListAsync();
        var pagamentosFatura = await db.Transacoes.AsNoTracking()
            .Where(t => t.PagamentoFaturaCartaoId != null && t.Situacao != SituacaoTransacao.Pendente)
            .Select(t => new { t.Data, t.Valor })
            .ToListAsync();

        // Dinheiro guardado como garantia do cartão (limite garantido) continua sendo patrimônio.
        var garantias = await db.Transferencias.AsNoTracking()
            .Where(t => t.Tipo == TipoTransferencia.AumentoDeLimite || t.Tipo == TipoTransferencia.ResgateDeLimite)
            .Select(t => new { t.Data, Valor = t.Tipo == TipoTransferencia.AumentoDeLimite ? t.Valor : -t.Valor })
            .ToListAsync();

        // Empréstimos: o que falta pagar do valor emprestado é dívida; o que falta receber é patrimônio.
        var emprestimos = await DividaService.ParcelasEmAbertoAsync(db);

        var primeiroMes = PrimeiroDia(mesFinal).AddMonths(-(meses - 1));
        return Enumerable.Range(0, meses)
            .Select(i => Intervalo(primeiroMes.AddMonths(i)).Fim)
            .Select(fim =>
            {
                var emContas = saldoInicial + movimentosConta.Where(m => m.Data <= fim).Sum(m => Sinal(m.Tipo, m.Valor))
                               + garantias.Where(g => g.Data <= fim).Sum(g => g.Valor);
                var divida = comprasCartao.Where(c => c.Data <= fim).Sum(c => -Sinal(c.Tipo, c.Valor))
                             - pagamentosFatura.Where(p => p.Data <= fim).Sum(p => p.Valor);

                var emAberto = emprestimos.Where(e => e.Inicio <= fim && (e.PagaEm is null || e.PagaEm > fim)).ToList();
                var devoEmprestimos = emAberto.Where(e => e.Sentido == SentidoDivida.EuDevo).Sum(e => e.Amortizacao);
                var aReceber = emAberto.Where(e => e.Sentido == SentidoDivida.MeDevem).Sum(e => e.Amortizacao);

                // Pago a mais no cartão (pagamento antecipado maior que a dívida) é crédito a favor: conta como patrimônio.
                return new PatrimonioNaData(fim, emContas + Math.Max(0, -divida) + aReceber, Math.Max(0, divida) + devoEmprestimos);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<TotalEtiqueta>> DespesasPorEtiquetaAsync(DateOnly inicio, DateOnly fim)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var comEtiqueta = await ConsultaRelatorio(db, inicio, fim)
            .Where(t => t.Tipo == TipoTransacao.Despesa && t.Etiquetas != null)
            .Select(t => new { t.Etiquetas, t.Valor })
            .ToListAsync();

        return comEtiqueta
            .SelectMany(t => Transacao.SepararEtiquetas(t.Etiquetas).Select(e => (Etiqueta: e, t.Valor)))
            .GroupBy(e => e.Etiqueta, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TotalEtiqueta(g.First().Etiqueta, g.Sum(e => e.Valor), g.Count()))
            .OrderByDescending(t => t.Total)
            .ToList();
    }

    public async Task<IReadOnlyList<LinhaRelatorio>> RelatorioPorCategoriaAsync(DateOnly inicio, DateOnly fim)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var linhas = await ConsultaRelatorio(db, inicio, fim)
            .Select(t => new
            {
                t.Data, t.Tipo, t.Valor,
                Categoria = t.Categoria != null ? t.Categoria.Nome : null,
                Subcategoria = t.Subcategoria != null ? t.Subcategoria.Nome : null,
            })
            .ToListAsync();

        return linhas
            .GroupBy(l => (Mes: PrimeiroDia(l.Data), l.Tipo, Categoria: l.Categoria ?? SemCategoria, l.Subcategoria))
            .Select(g => new LinhaRelatorio(g.Key.Mes, g.Key.Tipo, g.Key.Categoria, g.Key.Subcategoria, g.Sum(l => l.Valor), g.Count()))
            .OrderBy(l => l.Mes).ThenBy(l => l.Tipo).ThenByDescending(l => l.Total)
            .ToList();
    }

    /// <summary>Receitas e despesas realizadas do período, com as mesmas exclusões dos gráficos.</summary>
    private static IQueryable<Transacao> ConsultaRelatorio(AppDbContext db, DateOnly inicio, DateOnly fim) =>
        db.Transacoes.AsNoTracking()
            .Where(t => t.Data >= inicio && t.Data <= fim && t.PagamentoFaturaCartaoId == null && t.Situacao != SituacaoTransacao.Pendente)
            .Where(t => t.CartaoCreditoId != null || t.Conta!.Ativa)
            .Where(t => (t.Categoria == null || !t.Categoria.MovimentacaoInterna) &&
                        (t.Subcategoria == null || !t.Subcategoria.MovimentacaoInterna));

    private sealed record FaturaEmAberto(CartaoCredito Cartao, DateOnly Mes, DateOnly Vencimento, decimal Total);

    /// <summary>Faturas sem pagamento registrado e com valor a pagar, somando compras futuras previstas.</summary>
    private static async Task<List<FaturaEmAberto>> FaturasEmAbertoAsync(AppDbContext db, IEnumerable<(int CartaoId, DateOnly Mes, decimal Valor)> comprasPrevistas)
    {
        var cartoes = await db.Cartoes.AsNoTracking().ToDictionaryAsync(c => c.Id);
        var compras = (await db.Transacoes.AsNoTracking()
                .Where(t => t.CartaoCreditoId != null && t.MesFatura != null)
                .Select(t => new { CartaoId = t.CartaoCreditoId!.Value, Mes = t.MesFatura!.Value, t.Valor, t.Tipo })
                .ToListAsync())
            .Select(c => (c.CartaoId, c.Mes, Valor: -Sinal(c.Tipo, c.Valor)))
            .Concat(comprasPrevistas);

        var pagas = (await db.Transacoes.AsNoTracking()
                .Where(t => t.PagamentoFaturaCartaoId != null && t.PagamentoFaturaMes != null)
                .Select(t => new { CartaoId = t.PagamentoFaturaCartaoId!.Value, Mes = t.PagamentoFaturaMes!.Value })
                .ToListAsync())
            .Select(p => (p.CartaoId, p.Mes))
            .ToHashSet();

        return compras
            .GroupBy(c => (c.CartaoId, c.Mes))
            .Where(g => !pagas.Contains(g.Key) && cartoes.ContainsKey(g.Key.CartaoId))
            .Select(g => (Cartao: cartoes[g.Key.CartaoId], g.Key.Mes, Total: g.Sum(c => c.Valor)))
            .Where(f => f.Total > 0)
            .Select(f => new FaturaEmAberto(f.Cartao, f.Mes, f.Cartao.CalcularVencimento(f.Mes), f.Total))
            .ToList();
    }

    private static decimal Sinal(TipoTransacao tipo, decimal valor) => tipo == TipoTransacao.Receita ? valor : -valor;
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
