using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Transferências entre contas e com o cartão (pagamento antecipado, aumento e resgate de limite).</summary>
public sealed class TransferenciasTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-teste-{Guid.NewGuid():N}.db");
    private ServiceProvider _servicos = null!;
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);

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

    private async Task<Conta> ContaAsync(string nome, decimal saldoInicial)
    {
        var conta = new Conta { Nome = nome, SaldoInicial = saldoInicial };
        await S<IContaService>().SalvarAsync(conta);
        return conta;
    }

    private async Task<CartaoCredito> CartaoAsync(decimal limite)
    {
        var cartao = new CartaoCredito { Nome = "Cartão Exemplo", Limite = limite, DiaFechamento = 8, DiaVencimento = 15 };
        await S<ICartaoService>().SalvarAsync(cartao);
        return cartao;
    }

    private async Task<decimal> SaldoAsync(int contaId) =>
        (await S<IContaService>().ListarComSaldoAsync()).Single(c => c.Conta.Id == contaId).Saldo;

    private async Task<decimal> LimiteAsync(int cartaoId) =>
        (await S<ICartaoService>().ListarAsync(somenteAtivos: false)).Single(c => c.Id == cartaoId).Limite;

    private async Task<List<Transacao>> PontasAsync(int transferenciaId)
    {
        await using var db = await S<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking().Include(t => t.Categoria)
            .Where(t => t.TransferenciaId == transferenciaId).OrderBy(t => t.Tipo).ToListAsync();
    }

    [Fact]
    public async Task EntreContasSaiDeUmaEntraNaOutraSemContarComoReceitaOuDespesa()
    {
        var origem = await ContaAsync("Conta corrente", 1000m);
        var destino = await ContaAsync("Reserva", 0m);
        var servico = S<ITransferenciaService>();

        var transferencia = new Transferencia { Tipo = TipoTransferencia.EntreContas, Data = Hoje, Valor = 250m, ContaOrigemId = origem.Id, ContaDestinoId = destino.Id };
        await servico.SalvarAsync(transferencia);

        Assert.Equal(750m, await SaldoAsync(origem.Id));
        Assert.Equal(250m, await SaldoAsync(destino.Id));

        var pontas = await PontasAsync(transferencia.Id);
        Assert.Equal(2, pontas.Count);
        Assert.All(pontas, p => Assert.True(p.EhMovimentacaoInterna));
        Assert.Equal("Transferência para Reserva", pontas.Single(p => p.Tipo == TipoTransacao.Despesa).Descricao);
        Assert.Equal("Transferência de Conta corrente", pontas.Single(p => p.Tipo == TipoTransacao.Receita).Descricao);

        var resumo = await S<IRelatorioService>().ResumoDoMesAsync(new DateOnly(Hoje.Year, Hoje.Month, 1));
        Assert.Equal((0m, 0m), (resumo.Receitas, resumo.Despesas));

        // Alterar o valor atualiza as mesmas transações (sem recriar).
        var alterada = (await servico.ObterAsync(transferencia.Id))!;
        alterada.Valor = 300m;
        await servico.SalvarAsync(alterada);
        var depois = await PontasAsync(transferencia.Id);
        Assert.Equal(pontas.Select(p => p.Id), depois.Select(p => p.Id));
        Assert.Equal(700m, await SaldoAsync(origem.Id));

        // Agendada: as duas pontas ficam pendentes e não mexem no saldo; alternar a situação de uma muda as duas.
        alterada.Situacao = SituacaoTransacao.Pendente;
        await servico.SalvarAsync(alterada);
        Assert.Equal(1000m, await SaldoAsync(origem.Id));
        await S<ITransacaoService>().AlterarSituacaoAsync(depois[0].Id, SituacaoTransacao.Efetivada);
        Assert.All(await PontasAsync(transferencia.Id), p => Assert.Equal(SituacaoTransacao.Efetivada, p.Situacao));

        // A ponta não é editada nem dividida sozinha; excluir uma ponta exclui a transferência inteira.
        var saida = depois.Single(p => p.Tipo == TipoTransacao.Despesa);
        saida.Valor = 1m;
        await Assert.ThrowsAsync<RegraNegocioException>(() => S<ITransacaoService>().SalvarAsync(saida));
        await Assert.ThrowsAsync<RegraNegocioException>(() => S<ITransacaoService>().DividirAsync(saida.Id,
            [new ParteDivisao(null, null, 150m), new ParteDivisao(null, null, 150m)]));

        await S<ITransacaoService>().ExcluirAsync(saida.Id);
        Assert.Null(await servico.ObterAsync(transferencia.Id));
        Assert.Empty(await PontasAsync(transferencia.Id));
        Assert.Equal(1000m, await SaldoAsync(origem.Id));
        Assert.Equal(0m, await SaldoAsync(destino.Id));
    }

    [Fact]
    public async Task BancoSemACategoriaDeTransferenciaGanhaElaEmVezDeUsarOutraInterna()
    {
        // Bancos antigos não têm "Transferência entre Contas", só as internas de investimento.
        await using (var db = await S<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
            await db.Categorias.Where(c => c.Nome == InicializadorBanco.NomeTransferenciaEntreContas).ExecuteDeleteAsync();

        var origem = await ContaAsync("A", 100m);
        var destino = await ContaAsync("B", 0m);
        var transferencia = new Transferencia { Tipo = TipoTransferencia.EntreContas, Data = Hoje, Valor = 10m, ContaOrigemId = origem.Id, ContaDestinoId = destino.Id };
        await S<ITransferenciaService>().SalvarAsync(transferencia);

        Assert.All(await PontasAsync(transferencia.Id), p =>
        {
            Assert.Equal(InicializadorBanco.NomeTransferenciaEntreContas, p.Categoria!.Nome);
            Assert.True(p.Categoria.MovimentacaoInterna);
        });
    }

    [Fact]
    public async Task TransferenciaEntreContasValidaOrigemEDestino()
    {
        var conta = await ContaAsync("Conta", 100m);
        var servico = S<ITransferenciaService>();

        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(new Transferencia
            { Tipo = TipoTransferencia.EntreContas, Data = Hoje, Valor = 10m, ContaOrigemId = conta.Id, ContaDestinoId = conta.Id }));
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(new Transferencia
            { Tipo = TipoTransferencia.EntreContas, Data = Hoje, Valor = 0m, ContaOrigemId = conta.Id }));
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(new Transferencia
            { Tipo = TipoTransferencia.PagamentoAntecipado, Data = Hoje, Valor = 10m, ContaOrigemId = conta.Id }));
    }

    [Fact]
    public async Task PagamentoAntecipadoAbateAFaturaELiberaLimite()
    {
        var conta = await ContaAsync("Conta", 1000m);
        var cartao = await CartaoAsync(500m);
        var mes = cartao.CalcularMesFatura(Hoje);
        await S<ITransacaoService>().SalvarAsync(new Transacao
            { Data = Hoje, Descricao = "Mercado", Valor = 300m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id });

        var transferencia = new Transferencia
            { Tipo = TipoTransferencia.PagamentoAntecipado, Data = Hoje, Valor = 120m, ContaOrigemId = conta.Id, CartaoCreditoId = cartao.Id, MesFatura = mes };
        await S<ITransferenciaService>().SalvarAsync(transferencia);

        Assert.Equal(880m, await SaldoAsync(conta.Id));
        var fatura = (await S<ICartaoService>().ListarFaturasAsync(cartao.Id)).Single(f => f.MesReferencia == mes);
        Assert.Equal((180m, 300m, 120m, true), (fatura.Total, fatura.Compras, fatura.Creditos, fatura.TemCreditos));
        var resumo = (await S<ICartaoService>().ListarComResumoAsync()).Single(c => c.Cartao.Id == cartao.Id);
        Assert.Equal(180m, resumo.LimiteUtilizado);
        Assert.Equal(500m, await LimiteAsync(cartao.Id)); // o limite total não muda

        var credito = (await PontasAsync(transferencia.Id)).Single(p => p.CartaoCreditoId == cartao.Id);
        Assert.Equal((TipoTransacao.Receita, mes), (credito.Tipo, credito.MesFatura!.Value));
        Assert.True(credito.EhMovimentacaoInterna);

        // Com o cartão o efeito é imediato: não dá para deixar pendente.
        await Assert.ThrowsAsync<RegraNegocioException>(() => S<ITransacaoService>().AlterarSituacaoAsync(credito.Id, SituacaoTransacao.Pendente));
    }

    [Fact]
    public async Task AumentoEResgateDeLimiteAjustamOLimiteEContinuamNoPatrimonio()
    {
        var conta = await ContaAsync("Conta", 1000m);
        var cartao = await CartaoAsync(345m);
        var servico = S<ITransferenciaService>();
        var mesAtual = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var patrimonioAntes = (await S<IRelatorioService>().EvolucaoPatrimonioAsync(mesAtual, 1)).Single().Patrimonio;

        var aumento = new Transferencia { Tipo = TipoTransferencia.AumentoDeLimite, Data = Hoje, Valor = 200m, ContaOrigemId = conta.Id, CartaoCreditoId = cartao.Id };
        await servico.SalvarAsync(aumento);
        Assert.Equal(545m, await LimiteAsync(cartao.Id));
        Assert.Equal(800m, await SaldoAsync(conta.Id));
        Assert.Single(await PontasAsync(aumento.Id)); // só a saída da conta; a fatura não muda

        // O dinheiro em garantia continua sendo patrimônio.
        Assert.Equal(patrimonioAntes, (await S<IRelatorioService>().EvolucaoPatrimonioAsync(mesAtual, 1)).Single().Patrimonio);
        Assert.Equal(200m, (await servico.LimiteGarantidoAsync())[cartao.Id]);
        var resumo = (await S<ICartaoService>().ListarComResumoAsync()).Single(c => c.Cartao.Id == cartao.Id);
        Assert.Equal((200m, true), (resumo.LimiteGarantido, resumo.TemLimiteGarantido));

        // Alterar o valor desfaz o efeito anterior antes de aplicar o novo.
        aumento = (await servico.ObterAsync(aumento.Id))!;
        aumento.Valor = 300m;
        await servico.SalvarAsync(aumento);
        Assert.Equal(645m, await LimiteAsync(cartao.Id));

        // Resgate: maior que o limite não pode; o válido devolve o dinheiro e reduz o limite.
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(new Transferencia
            { Tipo = TipoTransferencia.ResgateDeLimite, Data = Hoje, Valor = 1000m, ContaDestinoId = conta.Id, CartaoCreditoId = cartao.Id }));
        Assert.Equal(645m, await LimiteAsync(cartao.Id));

        var resgate = new Transferencia { Tipo = TipoTransferencia.ResgateDeLimite, Data = Hoje, Valor = 100m, ContaDestinoId = conta.Id, CartaoCreditoId = cartao.Id };
        await servico.SalvarAsync(resgate);
        Assert.Equal(545m, await LimiteAsync(cartao.Id));
        Assert.Equal(800m, await SaldoAsync(conta.Id));
        Assert.Equal(200m, (await servico.LimiteGarantidoAsync())[cartao.Id]);

        // Excluir devolve o limite ao que era; o cartão com transferências não pode ser excluído.
        await Assert.ThrowsAsync<RegraNegocioException>(() => S<ICartaoService>().ExcluirAsync(cartao.Id));
        await servico.ExcluirAsync(resgate.Id);
        await servico.ExcluirAsync(aumento.Id);
        Assert.Equal(345m, await LimiteAsync(cartao.Id));
        Assert.Equal(1000m, await SaldoAsync(conta.Id));
    }

    [Fact]
    public async Task TransferenciaEfetivadaEhConciliadaPeloExtratoEmVezDeDuplicar()
    {
        var conta = await ContaAsync("Conta", 1000m);
        var reserva = await ContaAsync("Reserva", 0m);
        var data = new DateOnly(2026, 3, 10);
        var transferencia = new Transferencia { Tipo = TipoTransferencia.EntreContas, Data = data, Valor = 200m, ContaOrigemId = conta.Id, ContaDestinoId = reserva.Id };
        await S<ITransferenciaService>().SalvarAsync(transferencia);
        var saida = (await PontasAsync(transferencia.Id)).Single(p => p.Tipo == TipoTransacao.Despesa);

        var extrato = new ExtratoImportado { PeriodoInicio = new DateOnly(2026, 3, 1), PeriodoFim = new DateOnly(2026, 3, 31) };
        extrato.Lancamentos.Add(new LancamentoExtrato
            { Data = data.AddDays(1), Historico = "PIX ENVIADO", Complemento = "Reserva", Valor = -200m, TextoOriginal = "PIX ENVIADO / Reserva" });
        var importacoes = S<IImportacaoService>();
        var id = await importacoes.CriarImportacaoAsync(new ArquivoLido(extrato, FormatoImportacao.Ofx, "teste", []), "extrato.ofx", conta.Id);

        var item = Assert.Single((await importacoes.ObterAsync(id))!.Itens);
        Assert.Equal(saida.Id, item.TransacaoCorrespondenteId);

        var resultado = await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Aprovar, item.CategoriaId, item.Descricao)]);
        Assert.Equal((0, 1), (resultado.Criadas, resultado.Conciliadas));
        Assert.Equal(SituacaoTransacao.Conciliada, (await PontasAsync(transferencia.Id)).Single(p => p.Id == saida.Id).Situacao);
        Assert.Equal(800m, await SaldoAsync(conta.Id)); // não duplicou

        // Desfazer a aprovação devolve a ponta como estava: efetivada, na data original.
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Reabrir, item.CategoriaId, item.Descricao)]);
        var restaurada = (await PontasAsync(transferencia.Id)).Single(p => p.Id == saida.Id);
        Assert.Equal((SituacaoTransacao.Efetivada, data, (string?)null), (restaurada.Situacao, restaurada.Data, restaurada.ChaveImportacao));
    }
}
