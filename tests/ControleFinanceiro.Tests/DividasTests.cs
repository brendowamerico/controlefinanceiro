using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Empréstimos e dívidas: parcelas, juros separados, pagamentos, patrimônio, edição, exclusão e cobrança.</summary>
public sealed class DividasTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-dividas-{Guid.NewGuid():N}.db");
    private ServiceProvider _servicos = null!;
    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(S<IDbContextFactory<AppDbContext>>());
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    private async Task<Conta> ContaAsync(decimal saldo)
    {
        var conta = new Conta { Nome = "Conta", SaldoInicial = saldo };
        await S<IContaService>().SalvarAsync(conta);
        return conta;
    }

    private async Task<decimal> SaldoAsync(int contaId) =>
        (await S<IContaService>().ListarComSaldoAsync()).Single(c => c.Conta.Id == contaId).Saldo;

    private async Task<List<Transacao>> LancamentosAsync(int? dividaId = null)
    {
        await using var db = await S<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking().Include(t => t.Categoria)
            .Where(t => dividaId == null || t.DividaId == dividaId || db.Transacoes.Any(p => p.Id == t.TransacaoPrincipalId && p.DividaId == dividaId))
            .OrderBy(t => t.Data).ThenBy(t => t.Id).ToListAsync();
    }

    [Theory]
    [InlineData(1000, 120, 10, 0.0346)]
    [InlineData(1000, 1100, 1, 0.10)]
    public void TaxaMensalImplicita(decimal valor, decimal parcela, int parcelas, double esperada) =>
        Assert.Equal(esperada, CalculoEmprestimo.TaxaMensal(valor, parcela, parcelas)!.Value, 3);

    [Fact]
    public void SemJurosNaoHaTaxa() => Assert.Null(CalculoEmprestimo.TaxaMensal(300, 100, 3));

    [Fact]
    public async Task EmprestimoQueEuDevoSeparaJurosPagaParcelasEReduzOPatrimonio()
    {
        var conta = await ContaAsync(1000m);
        var servico = S<IDividaService>();
        var divida = new Divida
        {
            Sentido = SentidoDivida.EuDevo, Descricao = "Empréstimo do banco", Pessoa = "Banco Exemplo", ContaId = conta.Id,
            ValorEmprestado = 1000m, Data = D(2026, 1, 10), Parcelas = 10, ValorParcela = 120m, PrimeiroVencimento = D(2026, 2, 10),
        };
        await servico.SalvarAsync(divida);

        // Entrada do empréstimo na conta (movimentação interna) e 10 parcelas pendentes: 100 de devolução + 20 de juros.
        Assert.Equal(2000m, await SaldoAsync(conta.Id));
        var lancamentos = await LancamentosAsync(divida.Id);
        var entrada = Assert.Single(lancamentos, t => t.DividaId == divida.Id && t.Parcela == null);
        Assert.Equal((TipoTransacao.Receita, 1000m, true), (entrada.Tipo, entrada.Valor, entrada.EhMovimentacaoInterna));

        var parcelas = lancamentos.Where(t => t.Parcela != null).ToList();
        Assert.Equal(10, parcelas.Count);
        Assert.All(parcelas, p => Assert.Equal((100m, SituacaoTransacao.Pendente, true), (p.Valor, p.Situacao, p.EhMovimentacaoInterna)));
        var juros = lancamentos.Where(t => t.TransacaoPrincipalId != null).ToList();
        Assert.Equal(10, juros.Count);
        Assert.All(juros, j => Assert.Equal(("Juros de Empréstimos", 20m, false), (j.Categoria!.Nome, j.Valor, j.EhMovimentacaoInterna)));
        Assert.Equal(D(2026, 11, 10), parcelas[9].Data);

        var situacao = Assert.Single(await servico.ListarAsync());
        Assert.Equal((0, 0m, 1200m, 120m), (situacao.ParcelasPagas, situacao.ValorPago, situacao.SaldoRestante, situacao.Proxima!.Valor));
        Assert.InRange(situacao.TaxaMensal!.Value, 0.034, 0.035);

        // Pagar a primeira: sai 120 da conta e só os 20 de juros contam como despesa do mês.
        await servico.PagarProximaAsync(divida.Id, D(2026, 2, 10));
        Assert.Equal(1880m, await SaldoAsync(conta.Id));
        var fevereiro = await S<IRelatorioService>().ResumoDoMesAsync(D(2026, 2, 1));
        Assert.Equal((0m, 20m), (fevereiro.Receitas, fevereiro.Despesas));
        situacao = Assert.Single(await servico.ListarAsync());
        Assert.Equal((1, 120m, 1080m, 2), (situacao.ParcelasPagas, situacao.ValorPago, situacao.SaldoRestante, situacao.Proxima!.Parcela!.Value));

        // Patrimônio no fim de fevereiro: os 900 que faltam devolver são dívida.
        Assert.Equal(900m, (await S<IRelatorioService>().EvolucaoPatrimonioAsync(D(2026, 2, 1), 1)).Single().Dividas);

        // Renegociou a parcela: só as pendentes mudam; a paga continua de 120.
        divida = (await servico.ObterAsync(divida.Id))!;
        divida.ValorParcela = 110m;
        await servico.SalvarAsync(divida);
        situacao = Assert.Single(await servico.ListarAsync());
        Assert.Equal((1, 120m, 990m), (situacao.ParcelasPagas, situacao.ValorPago, situacao.SaldoRestante));
        Assert.Single(await LancamentosAsync(divida.Id), t => t.DividaId == divida.Id && t.Parcela == null); // a entrada não duplicou

        // A parcela não é dividida pela tela de Transações (os juros já estão separados).
        await Assert.ThrowsAsync<RegraNegocioException>(() => S<ITransacaoService>().DividirAsync(situacao.Proxima!.Id,
            [new ParteDivisao(null, null, 50m), new ParteDivisao(null, null, 60m)]));

        // Excluir: as pendentes saem; a parcela paga e a entrada ficam no histórico.
        await servico.ExcluirAsync(divida.Id);
        Assert.Empty(await servico.ListarAsync());
        var restantes = await LancamentosAsync();
        Assert.Equal(3, restantes.Count); // entrada + parcela 1 + juros da parcela 1
        Assert.All(restantes, t => Assert.Null(t.DividaId));
        Assert.Equal(1880m, await SaldoAsync(conta.Id));
    }

    [Fact]
    public async Task EmprestimoQueFizEhCobradoQuandoVence()
    {
        var conta = await ContaAsync(1000m);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var divida = new Divida
        {
            Sentido = SentidoDivida.MeDevem, Descricao = "Empréstimo para amigo", Pessoa = "Amigo Exemplo", ContaId = conta.Id,
            ValorEmprestado = 300m, Data = hoje.AddMonths(-2), Parcelas = 3, ValorParcela = 100m, PrimeiroVencimento = hoje.AddMonths(-1),
        };
        await S<IDividaService>().SalvarAsync(divida);

        // Saída do dinheiro emprestado, parcelas a receber sem juros, e nada disso é receita ou despesa.
        Assert.Equal(700m, await SaldoAsync(conta.Id));
        var lancamentos = await LancamentosAsync(divida.Id);
        Assert.Equal(TipoTransacao.Despesa, lancamentos.Single(t => t.Parcela == null).Tipo);
        Assert.All(lancamentos.Where(t => t.Parcela != null), p => Assert.Equal(TipoTransacao.Receita, p.Tipo));
        Assert.DoesNotContain(lancamentos, t => t.TransacaoPrincipalId != null);
        var mes = new DateOnly(hoje.Year, hoje.Month, 1);
        Assert.Equal(0m, (await S<IRelatorioService>().ResumoDoMesAsync(mes)).Receitas);

        // O que falta receber é patrimônio.
        Assert.True((await S<IRelatorioService>().EvolucaoPatrimonioAsync(mes, 1)).Single().Contas >= 700m + 300m);

        // Contas a vencer: a parcela com juros aparece como uma conta só, com o valor total.
        var devo = new Divida
        {
            Sentido = SentidoDivida.EuDevo, Descricao = "Financiamento", ContaId = conta.Id, ValorEmprestado = 200m, Data = hoje.AddDays(-5),
            Parcelas = 2, ValorParcela = 110m, PrimeiroVencimento = hoje.AddDays(1), RegistrarMovimentoInicial = false,
        };
        await S<IDividaService>().SalvarAsync(devo);
        var aVencer = Assert.Single(await S<IRelatorioService>().ContasAVencerAsync(3), c => c.Descricao.Contains("Financiamento"));
        Assert.Equal(-110m, aVencer.Valor);

        // Parcela vencida há um mês e a de hoje: lembretes de cobrança (a atrasada é urgente).
        var cobrancas = (await S<ILembreteService>().CalcularAsync(new OpcoesLembretes()))
            .Where(l => l.Tipo == TipoLembrete.Cobranca).ToList();
        Assert.Equal(2, cobrancas.Count);
        Assert.All(cobrancas, c => Assert.Equal("Receber de Amigo Exemplo", c.Titulo));
        Assert.Contains(cobrancas, c => c.Urgente && c.Mensagem.Contains("Parcela 1/3"));
        Assert.Contains(cobrancas, c => !c.Urgente && c.Mensagem.Contains("vence hoje"));
    }

    [Fact]
    public async Task DividaEmAndamentoValidacoesESemMovimentoInicial()
    {
        var conta = await ContaAsync(500m);
        var servico = S<IDividaService>();
        Divida Nova() => new()
        {
            Descricao = "Financiamento", ContaId = conta.Id, ValorEmprestado = 1200m, Data = D(2026, 1, 5),
            Parcelas = 12, ValorParcela = 100m, PrimeiroVencimento = D(2026, 2, 5),
        };

        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(Nova().Ajustar(d => d.ValorParcela = 90m)));
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(Nova().Ajustar(d => d.PrimeiroVencimento = D(2025, 12, 1))));
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(Nova().Ajustar(d => d.ParcelasPagasAntes = 12)));

        // Já tinha pago 4 antes de usar o aplicativo e o dinheiro entrou antes: só as 8 restantes, sem entrada na conta.
        var divida = Nova().Ajustar(d => { d.ParcelasPagasAntes = 4; d.RegistrarMovimentoInicial = false; });
        await servico.SalvarAsync(divida);

        var lancamentos = await LancamentosAsync(divida.Id);
        Assert.Equal(8, lancamentos.Count);
        Assert.Equal(5, lancamentos.Min(t => t.Parcela));
        Assert.Equal(500m, await SaldoAsync(conta.Id));
        var situacao = Assert.Single(await servico.ListarAsync());
        Assert.Equal((4, 400m, 800m), (situacao.ParcelasPagas, situacao.ValorPago, situacao.SaldoRestante));
    }
}

internal static class DividaTesteExtensoes
{
    public static Divida Ajustar(this Divida divida, Action<Divida> ajuste)
    {
        ajuste(divida);
        return divida;
    }
}
