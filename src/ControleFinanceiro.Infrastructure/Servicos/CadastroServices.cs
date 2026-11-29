using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

public sealed class ContaService(IDbContextFactory<AppDbContext> fabrica) : IContaService
{
    public async Task<IReadOnlyList<Conta>> ListarAsync(bool somenteAtivas = true)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Contas.AsNoTracking()
            .Where(c => !somenteAtivas || c.Ativa)
            .OrderBy(c => c.Nome)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<ContaResumo>> ListarComSaldoAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var contas = await db.Contas.AsNoTracking().OrderByDescending(c => c.Ativa).ThenBy(c => c.Nome).ToListAsync();
        var movimentos = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId != null)
            .Select(t => new { ContaId = t.ContaId!.Value, t.Valor, t.Tipo, t.Situacao })
            .ToListAsync();

        var porConta = movimentos.ToLookup(m => m.ContaId);

        return contas.Select(c =>
        {
            var movs = porConta[c.Id].ToList();
            decimal Sinal(TipoTransacao tipo, decimal valor) => tipo == TipoTransacao.Receita ? valor : -valor;
            var realizado = movs.Where(m => m.Situacao != SituacaoTransacao.Pendente).Sum(m => Sinal(m.Tipo, m.Valor));
            var previsto = movs.Sum(m => Sinal(m.Tipo, m.Valor));
            return new ContaResumo(c, c.SaldoInicial + realizado, c.SaldoInicial + previsto);
        }).ToList();
    }

    public async Task<decimal> SaldoAteAsync(int contaId, DateOnly data)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var conta = await db.Contas.AsNoTracking().FirstAsync(c => c.Id == contaId);
        var movimentos = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId == contaId && t.Data <= data && t.Situacao != SituacaoTransacao.Pendente)
            .Select(t => new { t.Valor, t.Tipo })
            .ToListAsync();

        return conta.SaldoInicial + movimentos.Sum(m => m.Tipo == TipoTransacao.Receita ? m.Valor : -m.Valor);
    }

    public async Task SalvarAsync(Conta conta)
    {
        if (string.IsNullOrWhiteSpace(conta.Nome)) throw new RegraNegocioException("Informe o nome da conta.");

        await using var db = await fabrica.CreateDbContextAsync();
        conta.Nome = conta.Nome.Trim();
        db.Entry(conta).State = conta.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        if (await db.Transacoes.AnyAsync(t => t.ContaId == id))
            throw new RegraNegocioException("Esta conta possui transações. Desative-a em vez de excluir para manter o histórico.");

        await db.Contas.Where(c => c.Id == id).ExecuteDeleteAsync();
    }
}

public sealed class CategoriaService(IDbContextFactory<AppDbContext> fabrica) : ICategoriaService
{
    public async Task<IReadOnlyList<Categoria>> ListarAsync(TipoTransacao? tipo = null)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Categorias.AsNoTracking()
            .Include(c => c.Subcategorias.OrderBy(s => s.Nome))
            .Where(c => tipo == null || c.Tipo == tipo)
            .OrderBy(c => c.Tipo).ThenBy(c => c.Nome)
            .ToListAsync();
    }

    public async Task SalvarAsync(Categoria categoria)
    {
        if (string.IsNullOrWhiteSpace(categoria.Nome)) throw new RegraNegocioException("Informe o nome da categoria.");

        await using var db = await fabrica.CreateDbContextAsync();
        categoria.Nome = categoria.Nome.Trim();

        if (await db.Categorias.AnyAsync(c => c.Id != categoria.Id && c.Tipo == categoria.Tipo && c.Nome == categoria.Nome))
            throw new RegraNegocioException($"Já existe uma categoria \"{categoria.Nome}\" deste tipo.");

        db.Entry(categoria).State = categoria.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var categoria = await db.Categorias.FindAsync(id) ?? throw new RegraNegocioException("Categoria não encontrada.");
        if (categoria.Sistema) throw new RegraNegocioException("Categorias do sistema não podem ser excluídas.");

        // Transações e itens de importação ficam "sem categoria" (FK com SET NULL).
        db.Categorias.Remove(categoria);
        await db.SaveChangesAsync();
    }

    public async Task SalvarSubcategoriaAsync(Subcategoria subcategoria)
    {
        if (string.IsNullOrWhiteSpace(subcategoria.Nome)) throw new RegraNegocioException("Informe o nome da subcategoria.");

        await using var db = await fabrica.CreateDbContextAsync();
        var categoria = await db.Categorias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == subcategoria.CategoriaId)
                        ?? throw new RegraNegocioException("Salve a categoria antes de adicionar subcategorias.");
        if (categoria.Sistema) throw new RegraNegocioException("Categorias do sistema não possuem subcategorias.");

        subcategoria.Nome = subcategoria.Nome.Trim();
        if (await db.Subcategorias.AnyAsync(s => s.Id != subcategoria.Id && s.CategoriaId == subcategoria.CategoriaId && s.Nome == subcategoria.Nome))
            throw new RegraNegocioException($"A categoria \"{categoria.Nome}\" já possui a subcategoria \"{subcategoria.Nome}\".");

        subcategoria.Categoria = null;
        db.Entry(subcategoria).State = subcategoria.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirSubcategoriaAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();

        // Transações e itens de importação mantêm a categoria e ficam sem subcategoria (FK com SET NULL).
        await db.Subcategorias.Where(s => s.Id == id).ExecuteDeleteAsync();
    }
}

public sealed class CartaoService(IDbContextFactory<AppDbContext> fabrica) : ICartaoService
{
    public async Task<IReadOnlyList<CartaoCredito>> ListarAsync(bool somenteAtivos = true)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Cartoes.AsNoTracking()
            .Where(c => !somenteAtivos || c.Ativo)
            .OrderBy(c => c.Nome)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<CartaoResumo>> ListarComResumoAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var cartoes = await db.Cartoes.AsNoTracking().Include(c => c.ContaPagamento)
            .OrderByDescending(c => c.Ativo).ThenBy(c => c.Nome).ToListAsync();
        var faturas = await CalcularFaturasAsync(db);
        var garantias = await TransferenciaService.LimiteGarantidoAsync(db, null);
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        return cartoes.Select(c =>
        {
            var doCartao = faturas.Where(f => f.CartaoId == c.Id).ToList();
            var mesAtual = c.CalcularMesFatura(hoje);
            var atual = doCartao.FirstOrDefault(f => f.Mes == mesAtual)?.Total ?? 0m;
            var utilizado = doCartao.Where(f => !f.Paga).Sum(f => f.Total);
            return new CartaoResumo(c, atual, mesAtual, Math.Max(0, utilizado), Math.Max(0, garantias.GetValueOrDefault(c.Id)));
        }).ToList();
    }

    public async Task<IReadOnlyList<FaturaResumo>> ListarFaturasAsync(int cartaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var cartao = await db.Cartoes.AsNoTracking().FirstAsync(c => c.Id == cartaoId);
        var faturas = (await CalcularFaturasAsync(db, cartaoId)).ToDictionary(f => f.Mes);

        var mesAtual = cartao.CalcularMesFatura(DateOnly.FromDateTime(DateTime.Today));
        faturas.TryAdd(mesAtual, new FaturaCalculada(cartaoId, mesAtual, 0, false, 0, 0));

        return faturas.Values
            .OrderByDescending(f => f.Mes)
            .Select(f => new FaturaResumo(f.Mes, cartao.CalcularVencimento(f.Mes), f.Total, f.Paga, f.Compras, f.Creditos))
            .ToList();
    }

    public async Task<IReadOnlyList<Transacao>> ListarLancamentosFaturaAsync(int cartaoId, DateOnly mesReferencia)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking()
            .Include(t => t.Categoria)
            .Include(t => t.Subcategoria)
            .Where(t => t.CartaoCreditoId == cartaoId && t.MesFatura == mesReferencia)
            .OrderBy(t => t.Data).ThenBy(t => t.Id)
            .ToListAsync();
    }

    public async Task PagarFaturaAsync(int cartaoId, DateOnly mesReferencia, int contaId, DateOnly dataPagamento)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var cartao = await db.Cartoes.FirstAsync(c => c.Id == cartaoId);
        var fatura = (await CalcularFaturasAsync(db, cartaoId)).FirstOrDefault(f => f.Mes == mesReferencia);

        if (fatura is null || fatura.Total <= 0) throw new RegraNegocioException("Esta fatura não possui valor a pagar.");
        if (fatura.Paga) throw new RegraNegocioException("Esta fatura já foi paga.");

        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Sistema && c.Nome == InicializadorBanco.NomeCategoriaPagamentoFatura);

        db.Transacoes.Add(new Transacao
        {
            Data = dataPagamento,
            Descricao = $"Fatura {cartao.Nome} - {mesReferencia:MM/yyyy}",
            Valor = fatura.Total,
            Tipo = TipoTransacao.Despesa,
            Situacao = SituacaoTransacao.Efetivada,
            ContaId = contaId,
            CategoriaId = categoria?.Id,
            PagamentoFaturaCartaoId = cartaoId,
            PagamentoFaturaMes = mesReferencia,
        });

        await db.SaveChangesAsync();
    }

    public async Task SalvarAsync(CartaoCredito cartao)
    {
        if (string.IsNullOrWhiteSpace(cartao.Nome)) throw new RegraNegocioException("Informe o nome do cartão.");
        if (cartao.DiaFechamento is < 1 or > 31 || cartao.DiaVencimento is < 1 or > 31)
            throw new RegraNegocioException("Os dias de fechamento e vencimento devem estar entre 1 e 31.");

        // Final: só os últimos 4 dígitos (nunca o número completo do cartão).
        var digitos = new string((cartao.Final ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digitos.Length is > 0 and < 4) throw new RegraNegocioException("O final do cartão deve ter 4 dígitos.");
        cartao.Final = digitos.Length == 0 ? null : digitos[^4..];

        await using var db = await fabrica.CreateDbContextAsync();
        cartao.Nome = cartao.Nome.Trim();
        cartao.ContaPagamento = null;
        db.Entry(cartao).State = cartao.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();

        // Mudança no dia de fechamento recalcula o mês das faturas em aberto.
        var abertas = await db.Transacoes.Where(t => t.CartaoCreditoId == cartao.Id).ToListAsync();
        var pagas = (await CalcularFaturasAsync(db, cartao.Id)).Where(f => f.Paga).Select(f => f.Mes).ToHashSet();
        foreach (var t in abertas.Where(t => t.MesFatura is null || !pagas.Contains(t.MesFatura.Value)))
            t.MesFatura = cartao.CalcularMesFatura(t.Data);
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        if (await db.Transacoes.AnyAsync(t => t.CartaoCreditoId == id || t.PagamentoFaturaCartaoId == id) ||
            await db.Transferencias.AnyAsync(t => t.CartaoCreditoId == id))
            throw new RegraNegocioException("Este cartão possui lançamentos. Desative-o em vez de excluir.");

        await db.Cartoes.Where(c => c.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>Total = compras − créditos (estornos e pagamentos antecipados lançados na fatura).</summary>
    private sealed record FaturaCalculada(int CartaoId, DateOnly Mes, decimal Total, bool Paga, decimal Compras, decimal Creditos);

    private static async Task<List<FaturaCalculada>> CalcularFaturasAsync(AppDbContext db, int? cartaoId = null)
    {
        var compras = await db.Transacoes.AsNoTracking()
            .Where(t => t.CartaoCreditoId != null && t.MesFatura != null && (cartaoId == null || t.CartaoCreditoId == cartaoId))
            .Select(t => new { CartaoId = t.CartaoCreditoId!.Value, Mes = t.MesFatura!.Value, t.Valor, t.Tipo })
            .ToListAsync();

        var pagamentos = (await db.Transacoes.AsNoTracking()
                .Where(t => t.PagamentoFaturaCartaoId != null && (cartaoId == null || t.PagamentoFaturaCartaoId == cartaoId))
                .Select(t => new { CartaoId = t.PagamentoFaturaCartaoId!.Value, Mes = t.PagamentoFaturaMes })
                .ToListAsync())
            .Select(p => (p.CartaoId, p.Mes))
            .ToHashSet();

        return compras
            .GroupBy(c => (c.CartaoId, c.Mes))
            .Select(g => new FaturaCalculada(
                g.Key.CartaoId,
                g.Key.Mes,
                g.Sum(c => c.Tipo == TipoTransacao.Despesa ? c.Valor : -c.Valor),
                pagamentos.Contains((g.Key.CartaoId, (DateOnly?)g.Key.Mes)),
                g.Where(c => c.Tipo == TipoTransacao.Despesa).Sum(c => c.Valor),
                g.Where(c => c.Tipo == TipoTransacao.Receita).Sum(c => c.Valor)))
            .ToList();
    }
}
