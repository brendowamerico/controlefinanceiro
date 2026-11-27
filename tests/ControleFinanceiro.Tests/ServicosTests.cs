using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Testes de integração dos serviços sobre um banco SQLite temporário (com migrations reais).</summary>
public sealed class ServicosTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-teste-{Guid.NewGuid():N}.db");
    private ServiceProvider _servicos = null!;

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

    private static ArquivoLido Extrato(DateOnly inicio, params (int Dia, string Historico, string Complemento, decimal Valor)[] itens)
    {
        var extrato = new ExtratoImportado
        {
            Banco = "next (237 - Banco Bradesco S.A.)",
            Agencia = "1234",
            NumeroConta = "123456-7",
            PeriodoInicio = inicio,
            PeriodoFim = inicio.AddMonths(1).AddDays(-1),
            SaldoAnterior = 100m,
        };

        var saldo = 100m;
        foreach (var (dia, historico, complemento, valor) in itens)
        {
            saldo += valor;
            extrato.Lancamentos.Add(new LancamentoExtrato
            {
                Data = inicio.AddDays(dia - 1), Historico = historico, Complemento = complemento, Valor = valor, Saldo = saldo,
                Documento = $"{dia}{Math.Abs(valor)}", TextoOriginal = $"{historico} / {complemento}",
            });
        }

        extrato.SaldoFinal = saldo;
        return new ArquivoLido(extrato, FormatoImportacao.Pdf, "teste", extrato.Validar());
    }

    [Fact]
    public async Task FluxoCompletoDeImportacaoConferenciaEAprovacao()
    {
        var importacoes = S<IImportacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro,
            (2, "PIX RECEBIDO", "Empresa Exemplo", 500m),
            (3, "COMPRA CARTAO VISA", "OFERTAO SUPERMERCADO", -50m),
            (4, "COMPRA CARTAO VISA", "ATELIE DESCONHECIDO XYZ", -30m));

        // Conta criada a partir do extrato, com saldo inicial = saldo anterior
        Assert.Null(await importacoes.LocalizarContaAsync(arquivo.Extrato));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        Assert.Equal(100m, conta.SaldoInicial);
        Assert.Equal(conta.Id, (await importacoes.LocalizarContaAsync(arquivo.Extrato))?.Id);

        var id = await importacoes.CriarImportacaoAsync(arquivo, "extrato.pdf", conta.Id);
        var importacao = (await importacoes.ObterAsync(id))!;
        var categorias = await S<ICategoriaService>().ListarAsync();
        var mercado = categorias.Single(c => c.Nome == "Mercado");
        var lazer = categorias.Single(c => c.Nome == "Lazer");

        // Sugestão automática por palavra-chave
        Assert.Equal(mercado.Id, importacao.Itens.ElementAt(1).CategoriaId);
        Assert.All(importacao.Itens, i => Assert.Equal(StatusItemImportacao.Pendente, i.Status));

        // O usuário categoriza manualmente o terceiro item e aprova tudo
        var decisoes = importacao.Itens.Select(i => new DecisaoItem(i.Id, AcaoItem.Aprovar,
            i.Ordem == 3 ? lazer.Id : i.CategoriaId, i.Descricao)).ToList();
        var resultado = await importacoes.AplicarDecisoesAsync(id, decisoes);

        Assert.Equal(3, resultado.Criadas);
        Assert.True(resultado.ImportacaoConcluida);
        Assert.True((await importacoes.ConferirSaldoAsync(id)).Confere); // 100 + 500 - 50 - 30 = 520

        // A categoria escolhida é aprendida
        var lazerAtualizada = (await S<ICategoriaService>().ListarAsync()).Single(c => c.Id == lazer.Id);
        Assert.Contains("ATELIE DESCONHECIDO XYZ", lazerAtualizada.PalavrasChave);

        // Reimportar o mesmo período é bloqueado
        await Assert.ThrowsAsync<RegraNegocioException>(() => importacoes.CriarImportacaoAsync(arquivo, "extrato.pdf", conta.Id));
    }

    [Fact]
    public async Task SubcategoriaESugeridaAprendidaESeguidaNaTransacao()
    {
        var importacoes = S<IImportacaoService>();
        var categoriasService = S<ICategoriaService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro,
            (2, "COMPRA CARTAO VISA", "PANIFICADORA FARTURA", -20m),
            (3, "COMPRA CARTAO VISA", "ATACADO DO ZE", -80m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");

        var mercado = (await categoriasService.ListarAsync()).Single(c => c.Nome == "Mercado");
        var padaria = mercado.Subcategorias.Single(s => s.Nome == "Padaria");
        var acougue = mercado.Subcategorias.Single(s => s.Nome == "Açougue");

        var id = await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", conta.Id);
        var itens = (await importacoes.ObterAsync(id))!.Itens.OrderBy(i => i.Ordem).ToList();
        Assert.Equal((mercado.Id, padaria.Id), (itens[0].CategoriaId!.Value, itens[0].SubcategoriaId!.Value));
        Assert.Null(itens[1].CategoriaId);

        // O usuário classifica o segundo item como Mercado › Açougue e aprova tudo.
        await importacoes.AplicarDecisoesAsync(id,
        [
            new DecisaoItem(itens[0].Id, AcaoItem.Aprovar, mercado.Id, itens[0].Descricao, padaria.Id),
            new DecisaoItem(itens[1].Id, AcaoItem.Aprovar, mercado.Id, itens[1].Descricao, acougue.Id),
        ]);

        var transacoes = await S<ITransacaoService>().ListarAsync(new FiltroTransacoes(janeiro, janeiro.AddMonths(1)));
        Assert.Equal(acougue.Id, transacoes.Single(t => t.Valor == 80m).SubcategoriaId);
        Assert.Equal("Açougue", transacoes.Single(t => t.Valor == 80m).Subcategoria?.Nome);

        // O estabelecimento foi aprendido na subcategoria, não na categoria.
        var mercadoDepois = (await categoriasService.ListarAsync()).Single(c => c.Id == mercado.Id);
        Assert.Contains("ATACADO DO ZE", mercadoDepois.Subcategorias.Single(s => s.Id == acougue.Id).PalavrasChave);
        Assert.DoesNotContain("ATACADO DO ZE", mercadoDepois.PalavrasChave);

        // Excluir a subcategoria mantém a categoria na transação.
        await categoriasService.ExcluirSubcategoriaAsync(acougue.Id);
        var depois = (await S<ITransacaoService>().ListarAsync(new FiltroTransacoes(janeiro, janeiro.AddMonths(1)))).Single(t => t.Valor == 80m);
        Assert.Equal(mercado.Id, depois.CategoriaId);
        Assert.Null(depois.SubcategoriaId);

        // Nome repetido na mesma categoria é bloqueado.
        await Assert.ThrowsAsync<RegraNegocioException>(() =>
            categoriasService.SalvarSubcategoriaAsync(new Subcategoria { CategoriaId = mercado.Id, Nome = "Padaria" }));
    }

    [Fact]
    public async Task LancamentosJaImportadosVemMarcadosComoDuplicados()
    {
        var importacoes = S<IImportacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var original = Extrato(janeiro, (10, "PIX ENVIADO", "Fulano", -20m));
        var conta = await importacoes.CriarContaDoExtratoAsync(original.Extrato, "next");

        var id = await importacoes.CriarImportacaoAsync(original, "a.pdf", conta.Id);
        var item = (await importacoes.ObterAsync(id))!.Itens.Single();
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Aprovar, null, item.Descricao)]);

        // Um extrato de período diferente que contém o mesmo lançamento
        var sobreposto = Extrato(janeiro, (10, "PIX ENVIADO", "Fulano", -20m));
        sobreposto.Extrato.PeriodoFim = janeiro.AddDays(40);
        var id2 = await importacoes.CriarImportacaoAsync(sobreposto, "b.pdf", conta.Id);
        var duplicado = (await importacoes.ObterAsync(id2))!.Itens.Single();

        Assert.True(duplicado.Duplicado);
        Assert.Equal(StatusItemImportacao.Ignorado, duplicado.Status);
    }

    [Fact]
    public async Task ItemAprovadoVoltaParaPendenteEDesfazATransacao()
    {
        var importacoes = S<IImportacaoService>();
        var transacoes = S<ITransacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro,
            (5, "PIX RECEBIDO", "Fulano", 80m),
            (6, "COMPRA CARTAO VISA", "OFERTAO SUPERMERCADO", -30m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        var id = await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", conta.Id);
        var itens = (await importacoes.ObterAsync(id))!.Itens.OrderBy(i => i.Ordem).ToList();

        await importacoes.AplicarDecisoesAsync(id, itens.Select(i => new DecisaoItem(i.Id, AcaoItem.Aprovar, i.CategoriaId, i.Descricao)).ToList());
        var periodo = new FiltroTransacoes(janeiro, janeiro.AddMonths(1));
        Assert.Equal(2, (await transacoes.ListarAsync(periodo)).Count);

        // "Manter" (salvar a conferência) não mexe em itens aprovados.
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(itens[0].Id, AcaoItem.Manter, null, "Outro nome")]);
        Assert.Equal(StatusItemImportacao.Aprovado, (await importacoes.ObterAsync(id))!.Itens.Single(i => i.Id == itens[0].Id).Status);

        // Reabrir o primeiro: volta a pendente, a transação some e a importação deixa de estar concluída.
        var resultado = await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(itens[0].Id, AcaoItem.Reabrir, null, itens[0].Descricao)]);
        Assert.Equal(1, resultado.Reabertas);
        Assert.False(resultado.ImportacaoConcluida);

        var importacao = (await importacoes.ObterAsync(id))!;
        var reaberto = importacao.Itens.Single(i => i.Id == itens[0].Id);
        Assert.Equal(StatusItemImportacao.Pendente, reaberto.Status);
        Assert.Null(reaberto.TransacaoId);
        Assert.Equal(StatusImportacao.EmConferencia, importacao.Status);
        Assert.Equal(30m, Assert.Single(await transacoes.ListarAsync(periodo)).Valor);

        // Corrigido e aprovado de novo: gera uma nova transação, sem duplicar.
        var lazer = (await S<ICategoriaService>().ListarAsync()).Single(c => c.Nome == "Lazer");
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(itens[0].Id, AcaoItem.Aprovar, lazer.Id, "Fulano corrigido")]);
        var lista = await transacoes.ListarAsync(periodo);
        Assert.Equal(2, lista.Count);
        Assert.Equal(lazer.Id, lista.Single(t => t.Valor == 80m).CategoriaId);

        // Ignorar um item aprovado também desfaz a transação.
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(itens[1].Id, AcaoItem.Ignorar, itens[1].CategoriaId, itens[1].Descricao)]);
        Assert.Equal(80m, Assert.Single(await transacoes.ListarAsync(periodo)).Valor);
        Assert.Equal(StatusItemImportacao.Ignorado, (await importacoes.ObterAsync(id))!.Itens.Single(i => i.Id == itens[1].Id).Status);
    }

    [Fact]
    public async Task ReabrirItemConciliadoDevolveOLancamentoManualParaPendente()
    {
        var importacoes = S<IImportacaoService>();
        var transacoes = S<ITransacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro, (12, "PIX QR CODE DINAMICO", "SIMPLES INTERNET", -149.90m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        var manual = new Transacao
        {
            Data = janeiro.AddDays(11), Descricao = "Internet", Valor = 149.90m, Tipo = TipoTransacao.Despesa,
            Situacao = SituacaoTransacao.Pendente, ContaId = conta.Id,
        };
        await transacoes.SalvarAsync(manual);

        var id = await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", conta.Id);
        var item = (await importacoes.ObterAsync(id))!.Itens.Single();
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Aprovar, null, item.Descricao)]);
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Reabrir, null, item.Descricao)]);

        // O lançamento manual não é excluído: volta a ficar pendente, desvinculado da importação.
        var periodo = new FiltroTransacoes(janeiro, janeiro.AddMonths(1));
        var depois = Assert.Single(await transacoes.ListarAsync(periodo));
        Assert.Equal(manual.Id, depois.Id);
        Assert.Equal(SituacaoTransacao.Pendente, depois.Situacao);
        Assert.Null(depois.ImportacaoId);

        // Aprovado de novo, concilia com o mesmo lançamento manual.
        var resultado = await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Aprovar, null, item.Descricao)]);
        Assert.Equal(1, resultado.Conciliadas);
        Assert.Equal(SituacaoTransacao.Conciliada, Assert.Single(await transacoes.ListarAsync(periodo)).Situacao);
    }

    [Fact]
    public async Task AprovacaoConciliaComLancamentoManualPendente()
    {
        var importacoes = S<IImportacaoService>();
        var transacoes = S<ITransacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro, (12, "PIX QR CODE DINAMICO", "SIMPLES INTERNET", -149.90m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");

        // Conta de internet lançada antes, como pendente, com data prevista 2 dias antes
        var manual = new Transacao
        {
            Data = janeiro.AddDays(9), Descricao = "Internet", Valor = 149.90m, Tipo = TipoTransacao.Despesa,
            Situacao = SituacaoTransacao.Pendente, ContaId = conta.Id,
        };
        await transacoes.SalvarAsync(manual);

        var id = await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", conta.Id);
        var item = (await importacoes.ObterAsync(id))!.Itens.Single();
        Assert.Equal(manual.Id, item.TransacaoCorrespondenteId);

        var resultado = await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(item.Id, AcaoItem.Aprovar, null, item.Descricao)]);
        Assert.Equal(1, resultado.Conciliadas);
        Assert.Equal(0, resultado.Criadas);

        var lista = await transacoes.ListarAsync(new FiltroTransacoes(janeiro, janeiro.AddMonths(1)));
        var conciliada = Assert.Single(lista);
        Assert.Equal(SituacaoTransacao.Conciliada, conciliada.Situacao);
        Assert.Equal("Internet", conciliada.Descricao);
        Assert.Equal(janeiro.AddDays(11), conciliada.Data);

        // Excluir a importação desfazendo: a transação manual volta a ficar pendente
        await importacoes.ExcluirAsync(id, desfazerTransacoes: true);
        var depois = Assert.Single(await transacoes.ListarAsync(new FiltroTransacoes(janeiro, janeiro.AddMonths(1))));
        Assert.Equal(SituacaoTransacao.Pendente, depois.Situacao);
    }

    [Fact]
    public async Task CompraParceladaGeraFaturasEPagamentoQuitaAFatura()
    {
        var contas = S<IContaService>();
        var cartoes = S<ICartaoService>();
        var transacoes = S<ITransacaoService>();

        var conta = new Conta { Nome = "Corrente", SaldoInicial = 1000m };
        await contas.SalvarAsync(conta);
        var cartao = new CartaoCredito { Nome = "Visa", Limite = 2000m, DiaFechamento = 10, DiaVencimento = 20, ContaPagamentoId = conta.Id };
        await cartoes.SalvarAsync(cartao);

        await transacoes.SalvarAsync(new Transacao
        {
            Data = new DateOnly(2026, 1, 15), Descricao = "Notebook", Valor = 1000m, Tipo = TipoTransacao.Despesa,
            CartaoCreditoId = cartao.Id,
        }, parcelas: 3);

        var faturas = await cartoes.ListarFaturasAsync(cartao.Id);
        var fevereiro = faturas.Single(f => f.MesReferencia == new DateOnly(2026, 2, 1));
        Assert.Equal(333.34m, fevereiro.Total); // arredondamento na primeira parcela
        Assert.Equal(333.33m, faturas.Single(f => f.MesReferencia == new DateOnly(2026, 4, 1)).Total);

        var resumo = Assert.Single(await cartoes.ListarComResumoAsync());
        Assert.Equal(1000m, resumo.LimiteUtilizado);

        await cartoes.PagarFaturaAsync(cartao.Id, fevereiro.MesReferencia, conta.Id, new DateOnly(2026, 2, 20));
        resumo = Assert.Single(await cartoes.ListarComResumoAsync());
        Assert.Equal(666.66m, resumo.LimiteUtilizado);
        Assert.Equal(666.66m, Assert.Single(await contas.ListarComSaldoAsync()).Saldo);

        // Em fevereiro conta só a 2ª parcela: o pagamento da fatura não é despesa (as compras já contam)
        var resumoMes = await S<IRelatorioService>().ResumoDoMesAsync(new DateOnly(2026, 2, 1));
        Assert.Equal(333.33m, resumoMes.Despesas);
        await Assert.ThrowsAsync<RegraNegocioException>(() =>
            cartoes.PagarFaturaAsync(cartao.Id, fevereiro.MesReferencia, conta.Id, new DateOnly(2026, 2, 20)));
    }

    [Fact]
    public async Task MovimentacoesInternasMexemNoSaldoMasFicamForaDasReceitasEDespesas()
    {
        var contas = S<IContaService>();
        var transacoes = S<ITransacaoService>();
        var relatorios = S<IRelatorioService>();
        var categoriasService = S<ICategoriaService>();

        var conta = new Conta { Nome = "Corrente", SaldoInicial = 1000m };
        await contas.SalvarAsync(conta);

        var categorias = await categoriasService.ListarAsync();
        Categoria Cat(string nome, TipoTransacao tipo) => categorias.Single(c => c.Nome == nome && c.Tipo == tipo);
        var salario = Cat("Salário", TipoTransacao.Receita);
        var mercado = Cat("Mercado", TipoTransacao.Despesa);
        var aplicacoes = Cat(InicializadorBanco.NomeAplicacoes, TipoTransacao.Despesa);
        var resgates = Cat(InicializadorBanco.NomeResgates, TipoTransacao.Receita);
        var enviadas = Cat("Transferências Enviadas", TipoTransacao.Despesa);
        Assert.True(aplicacoes.MovimentacaoInterna && resgates.MovimentacaoInterna);

        // Só a subcategoria "Entre contas" é interna; o restante da categoria continua sendo despesa.
        var entreContas = new Subcategoria { CategoriaId = enviadas.Id, Nome = "Entre contas", MovimentacaoInterna = true };
        await categoriasService.SalvarSubcategoriaAsync(entreContas);

        var janeiro = new DateOnly(2026, 1, 1);
        async Task Lancar(string descricao, decimal valor, TipoTransacao tipo, Categoria categoria, Subcategoria? sub = null) =>
            await transacoes.SalvarAsync(new Transacao
            {
                Data = janeiro.AddDays(9), Descricao = descricao, Valor = valor, Tipo = tipo,
                ContaId = conta.Id, CategoriaId = categoria.Id, SubcategoriaId = sub?.Id,
            });

        await Lancar("Salário", 3000m, TipoTransacao.Receita, salario);
        await Lancar("Supermercado", 200m, TipoTransacao.Despesa, mercado);
        await Lancar("APLIC.INVEST FACIL", 1000m, TipoTransacao.Despesa, aplicacoes);
        await Lancar("RESGATE INVEST FACIL", 300m, TipoTransacao.Receita, resgates);
        await Lancar("PIX p/ minha outra conta", 150m, TipoTransacao.Despesa, enviadas, entreContas);
        await Lancar("PIX p/ Fulano", 50m, TipoTransacao.Despesa, enviadas);

        // Receitas/despesas sem as internas...
        var resumo = await relatorios.ResumoDoMesAsync(janeiro);
        Assert.Equal(3000m, resumo.Receitas);
        Assert.Equal(250m, resumo.Despesas);
        var mes = Assert.Single(await relatorios.EvolucaoMensalAsync(janeiro, 1));
        Assert.Equal((3000m, 250m), (mes.Receitas, mes.Despesas));

        var fim = janeiro.AddMonths(1).AddDays(-1);
        var porCategoria = await relatorios.DespesasPorCategoriaAsync(janeiro, fim);
        Assert.DoesNotContain(porCategoria, c => c.Categoria == InicializadorBanco.NomeAplicacoes);
        Assert.Equal(50m, porCategoria.Single(c => c.Categoria == "Transferências Enviadas").Total);
        Assert.DoesNotContain(await relatorios.ReceitasPorCategoriaAsync(janeiro, fim), c => c.Categoria == InicializadorBanco.NomeResgates);

        // ...mas o saldo considera tudo: 1000 + 3000 - 200 - 1000 + 300 - 150 - 50.
        Assert.Equal(2900m, Assert.Single(await contas.ListarComSaldoAsync()).Saldo);
        Assert.Equal(2900m, Assert.Single(await relatorios.EvolucaoSaldoAsync(janeiro, 1)).Saldo);

        // Total informativo das internas.
        Assert.Equal(new TotalInterno(300m, 1150m), await relatorios.MovimentacoesInternasAsync(janeiro, fim));

        var lista = await transacoes.ListarAsync(new FiltroTransacoes(janeiro, fim));
        Assert.Equal(3, lista.Count(t => t.EhMovimentacaoInterna));
        Assert.Equal(250m, lista.Where(t => t.Tipo == TipoTransacao.Despesa && t.ContaComoReceitaOuDespesa).Sum(t => t.Valor));
    }

    [Fact]
    public async Task ImportacaoSugereAsCategoriasDeInvestimento()
    {
        var importacoes = S<IImportacaoService>();
        var janeiro = new DateOnly(2026, 1, 1);
        var arquivo = Extrato(janeiro,
            (3, "APLIC.INVEST FACIL", "", -100m),
            (4, "RESGATE INVEST FACIL", "", 60m),
            (5, "RESG.AUTOM.INVEST FACIL*", "", 30m),
            (6, "RENTAB.INVEST FACILCRED*", "", 0.05m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        var id = await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", conta.Id);

        var categorias = (await S<ICategoriaService>().ListarAsync()).ToDictionary(c => c.Id, c => c.Nome);
        var sugeridas = (await importacoes.ObterAsync(id))!.Itens.OrderBy(i => i.Ordem)
            .Select(i => i.CategoriaId is { } c ? categorias[c] : null)
            .ToList();

        Assert.Equal(
            [InicializadorBanco.NomeAplicacoes, InicializadorBanco.NomeResgates, InicializadorBanco.NomeResgates, "Rendimentos"],
            sugeridas);
    }
}

/// <summary>A migração MovimentacoesInternas sobre um banco que já tinha dados (antes da migração).</summary>
public sealed class MigracaoMovimentacoesInternasTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-migracao-{Guid.NewGuid():N}.db");
    private ServiceProvider _servicos = null!;

    public Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    [Fact]
    public async Task ReclassificaAplicacoesEResgatesExistentes()
    {
        var fabrica = _servicos.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var db = await fabrica.CreateDbContextAsync())
        {
            await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("20261126175823_DescricaoEstabelecimento");

            // Categorias personalizadas, como num banco em uso, e lançamentos de investimento classificados "como dava".
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "Categorias" ("Id", "Nome", "Tipo", "Cor", "PalavrasChave", "Sistema", "CriadoEm") VALUES
                  (1, 'Pagamentos', 1, '#000000', '', 0, '2026-01-01'),
                  (2, 'Transferências Recebidas', 0, '#000000', '', 0, '2026-01-01'),
                  (3, 'Rendimentos', 0, '#000000', 'RENDIMENTO; RESGATE; INVEST FACIL; RESG.AUTOM', 0, '2026-01-01');
                INSERT INTO "Transacoes" ("Data", "Descricao", "Valor", "Tipo", "Situacao", "CategoriaId", "CriadoEm") VALUES
                  ('2026-01-05', 'APLIC.INVEST FACIL', '500.00', 1, 2, 1, '2026-01-05'),
                  ('2026-01-06', 'RESGATE INVEST FACIL', '200.00', 0, 2, 2, '2026-01-06'),
                  ('2026-01-07', 'RESG.AUTOM.INVEST FACIL*', '35.00', 0, 2, NULL, '2026-01-07'),
                  ('2026-01-08', 'RENTAB.INVEST FACILCRED*', '0.05', 0, 2, 2, '2026-01-08'),
                  ('2026-01-09', 'Conta de luz', '90.00', 1, 2, 1, '2026-01-09');
                """);
        }

        await InicializadorBanco.InicializarAsync(fabrica);

        await using var depois = await fabrica.CreateDbContextAsync();
        var categorias = await depois.Categorias.AsNoTracking().ToListAsync();
        var aplicacoes = categorias.Single(c => c.Nome == InicializadorBanco.NomeAplicacoes);
        var resgates = categorias.Single(c => c.Nome == InicializadorBanco.NomeResgates);
        Assert.True(aplicacoes.MovimentacaoInterna && resgates.MovimentacaoInterna);
        Assert.Equal(5, categorias.Count); // não recria as categorias padrão num banco que já tinha as suas
        Assert.Equal("RENDIMENTO; RENTAB", categorias.Single(c => c.Nome == "Rendimentos").PalavrasChave);

        var porDescricao = (await depois.Transacoes.AsNoTracking().ToListAsync()).ToDictionary(t => t.Descricao, t => t.CategoriaId);
        Assert.Equal(aplicacoes.Id, porDescricao["APLIC.INVEST FACIL"]);
        Assert.Equal(resgates.Id, porDescricao["RESGATE INVEST FACIL"]);
        Assert.Equal(resgates.Id, porDescricao["RESG.AUTOM.INVEST FACIL*"]);
        Assert.Equal(2, porDescricao["RENTAB.INVEST FACILCRED*"]); // rentabilidade é receita de verdade: não muda
        Assert.Equal(1, porDescricao["Conta de luz"]);
    }
}
