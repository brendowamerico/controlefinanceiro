using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Util;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Servicos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>
/// Previsão de saldo, contas a vencer, patrimônio, metas, regras, sugestões de recorrentes, divisão, etiquetas,
/// exportação e a reabertura completa de itens da conferência — sobre um banco SQLite temporário com relógio fixo.
/// </summary>
public sealed class PlanejamentoTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-planejamento-{Guid.NewGuid():N}.db");
    private readonly Relogio _relogio = new(new DateTime(2026, 3, 10));
    private ServiceProvider _servicos = null!;

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();
    private IDbContextFactory<AppDbContext> Fabrica => S<IDbContextFactory<AppDbContext>>();
    private RelatorioService Relatorios => new(Fabrica, S<IContaService>(), S<ICartaoService>(), _relogio);
    private RecorrenciaService Recorrencias => new(Fabrica, _relogio);
    private static DateOnly D(int mes, int dia) => new(2026, mes, dia);

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(Fabrica);
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    private async Task<Conta> ContaAsync(decimal saldoInicial = 1000m, string nome = "Corrente")
    {
        var conta = new Conta { Nome = nome, SaldoInicial = saldoInicial };
        await S<IContaService>().SalvarAsync(conta);
        return conta;
    }

    private async Task<CartaoCredito> CartaoAsync(int fechamento, int vencimento, int? contaPagamento = null)
    {
        var cartao = new CartaoCredito { Nome = "Visa", DiaFechamento = fechamento, DiaVencimento = vencimento, Limite = 5000m, ContaPagamentoId = contaPagamento };
        await S<ICartaoService>().SalvarAsync(cartao);
        return cartao;
    }

    private async Task<Transacao> LancarAsync(DateOnly data, decimal valor, string descricao = "Teste", int? contaId = null, int? cartaoId = null,
        bool pendente = false, TipoTransacao tipo = TipoTransacao.Despesa, string? categoria = null, string? etiquetas = null)
    {
        var t = new Transacao
        {
            Data = data, Descricao = descricao, Valor = valor, Tipo = tipo, ContaId = contaId, CartaoCreditoId = cartaoId,
            Situacao = pendente ? SituacaoTransacao.Pendente : SituacaoTransacao.Efetivada, Etiquetas = etiquetas,
            CategoriaId = categoria is null ? null : (await S<ICategoriaService>().ListarAsync()).First(c => c.Nome == categoria).Id,
        };
        await S<ITransacaoService>().SalvarAsync(t);
        return t;
    }

    private async Task<List<Transacao>> TodasAsync()
    {
        await using var db = await Fabrica.CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
    }

    // ---------------- Previsão, contas a vencer e patrimônio ----------------

    [Fact]
    public async Task PrevisaoSomaPendentesRecorrentesEFaturas()
    {
        var conta = await ContaAsync(1000m);
        var cartao = await CartaoAsync(fechamento: 1, vencimento: 10, contaPagamento: conta.Id);

        await LancarAsync(D(4, 5), 2000m, "Reforma", conta.Id, pendente: true);
        await LancarAsync(D(3, 15), 200m, "Loja", cartaoId: cartao.Id);          // fatura de abril, vence 10/04
        await Recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Salário", Valor = 800m, Tipo = TipoTransacao.Receita, ContaId = conta.Id, DataInicio = D(3, 20),
        }); // gera 20/03 e 20/04 pendentes; 20/05 entra só na previsão

        var previsao = await Relatorios.PrevisaoSaldoAsync(3);

        Assert.Equal(1000m, previsao.SaldoAtual);
        Assert.Equal([1800m, 400m, 1200m], previsao.Meses.Select(m => m.Saldo));
        Assert.Equal((800m, 2200m), (previsao.Meses[1].Entradas, previsao.Meses[1].Saidas));
        Assert.Equal(D(4, 5), previsao.PrimeiroNegativo);
        Assert.Equal((D(4, 10), -400m), (previsao.MenorSaldoData, previsao.MenorSaldo));
        Assert.Contains(previsao.Eventos, e => e.Descricao.StartsWith("Fatura Visa") && e.Valor == -200m && e.Data == D(4, 10));
    }

    [Fact]
    public async Task ContasAVencerTrazAtrasadasEFaturas()
    {
        var conta = await ContaAsync();
        var cartao = await CartaoAsync(fechamento: 1, vencimento: 12);
        await LancarAsync(D(3, 1), 50m, "Água", conta.Id, pendente: true);        // atrasada
        await LancarAsync(D(3, 15), 100m, "Internet", conta.Id, pendente: true);
        await LancarAsync(D(3, 30), 70m, "Fora do prazo", conta.Id, pendente: true);
        await LancarAsync(D(2, 20), 300m, "Compra", cartaoId: cartao.Id);        // fatura de março, vence 12/03

        var contas = await Relatorios.ContasAVencerAsync(7);

        Assert.Equal(["Água", "Fatura Visa (03/2026)", "Internet"], contas.Select(c => c.Descricao));
        Assert.Equal(-9, contas[0].DiasParaVencer(D(3, 10)));
        Assert.True(contas[1].EhFatura);
        Assert.Equal(-300m, contas[1].Valor);
    }

    [Fact]
    public async Task PatrimonioDescontaADividaDoCartao()
    {
        var conta = await ContaAsync(1000m);
        var cartao = await CartaoAsync(fechamento: 25, vencimento: 5);
        await LancarAsync(D(2, 10), 200m, "Compra", cartaoId: cartao.Id);        // fatura de fevereiro
        await S<ICartaoService>().PagarFaturaAsync(cartao.Id, D(2, 1), conta.Id, D(3, 5));

        var patrimonio = await Relatorios.EvolucaoPatrimonioAsync(D(3, 1), 2);

        Assert.Equal((1000m, 200m, 800m), (patrimonio[0].Contas, patrimonio[0].Dividas, patrimonio[0].Patrimonio)); // fim de fevereiro
        Assert.Equal((800m, 0m, 800m), (patrimonio[1].Contas, patrimonio[1].Dividas, patrimonio[1].Patrimonio));   // fim de março
    }

    // ---------------- Metas ----------------

    [Fact]
    public async Task MetasAcompanhamContaOuValorInformado()
    {
        var poupanca = await ContaAsync(3000m, "Poupança");
        var metas = new MetaService(Fabrica, S<IContaService>(), _relogio);
        await metas.SalvarAsync(new Meta { Nome = "Reserva", ValorAlvo = 12000m, ContaId = poupanca.Id, DataAlvo = D(12, 31) });
        await metas.SalvarAsync(new Meta { Nome = "Viagem", ValorAlvo = 1000m, ValorGuardado = 1000m });

        var lista = await metas.ListarAsync();
        var reserva = lista.Single(m => m.Meta.Nome == "Reserva");
        Assert.Equal(3000m, reserva.ValorAtual);
        Assert.Equal(10, reserva.MesesRestantes);   // março a dezembro
        Assert.Equal(900m, reserva.PorMes);         // faltam 9.000 em 10 meses
        Assert.True(lista.Single(m => m.Meta.Nome == "Viagem").Concluida);
        Assert.Equal("Reserva", lista[0].Meta.Nome); // não concluídas primeiro

        await Assert.ThrowsAsync<RegraNegocioException>(() => metas.SalvarAsync(new Meta { Nome = "Sem valor" }));
    }

    // ---------------- Regras automáticas ----------------

    [Fact]
    public async Task RegrasValemNaImportacaoENasTransacoesExistentes()
    {
        var regras = S<IRegraService>();
        var saude = (await S<ICategoriaService>().ListarAsync()).Single(c => c.Nome == "Saúde");
        await Assert.ThrowsAsync<RegraNegocioException>(() => regras.SalvarAsync(new Regra { Texto = "SMARTFIT" })); // não muda nada

        await regras.SalvarAsync(new Regra { Texto = "smartfit", CategoriaId = saude.Id, NovaDescricao = "Academia" });
        var regra = Assert.Single(await regras.ListarAsync());
        Assert.Equal(TipoTransacao.Despesa, regra.Tipo); // vem da categoria

        // Transação já lançada
        var conta = await ContaAsync();
        await LancarAsync(D(2, 5), 99.9m, "PAG*SmartFit Centro", conta.Id);
        await LancarAsync(D(2, 6), 10m, "Outra coisa", conta.Id);
        Assert.Equal(1, await regras.ContarCorrespondentesAsync(regra.Id));
        Assert.Equal(1, await regras.AplicarAsync(regra.Id));
        var alterada = (await TodasAsync()).First();
        Assert.Equal(("Academia", saude.Id), (alterada.Descricao, alterada.CategoriaId));
        Assert.Equal(0, await regras.ContarCorrespondentesAsync(regra.Id));

        // Importação
        var importacoes = S<IImportacaoService>();
        var arquivo = Extrato(D(3, 1), (4, "COMPRA CARTAO", "PAG*SMARTFIT 123", -99.9m));
        var outraConta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        var item = Assert.Single((await importacoes.ObterAsync(await importacoes.CriarImportacaoAsync(arquivo, "a.pdf", outraConta.Id)))!.Itens);
        Assert.Equal(("Academia", saude.Id), (item.Descricao, item.CategoriaId));
    }

    // ---------------- Sugestões de recorrentes ----------------

    [Fact]
    public async Task SugereCobrancasMensaisDoHistorico()
    {
        _relogio.Definir(new DateTime(2026, 3, 15));
        var conta = await ContaAsync();
        foreach (var (mes, dia) in new[] { (12, 10), (1, 10), (2, 11), (3, 10) })
        {
            var ano = mes == 12 ? 2025 : 2026;
            await S<ITransacaoService>().SalvarAsync(new Transacao
            {
                Data = new DateOnly(ano, mes, dia), Descricao = $"NETFLIX.COM {mes:00}/{ano}", Valor = 39.9m, Tipo = TipoTransacao.Despesa, ContaId = conta.Id,
            });
            await S<ITransacaoService>().SalvarAsync(new Transacao
            {
                Data = new DateOnly(ano, mes, 20), Descricao = "EQUATORIAL ENERGIA", Valor = 150m + mes, Tipo = TipoTransacao.Despesa, ContaId = conta.Id,
            });
            for (var i = 0; i < 3; i++) // várias por mês: não é cobrança fixa
                await LancarAsync(new DateOnly(ano, mes, 5 + i), 80m, "SUPERMERCADO", conta.Id);
        }
        // Só aparece em dezembro: não está mais ativa.
        await LancarAsync(new DateOnly(2025, 12, 1), 10m, "ANTIGA", conta.Id);

        var sugestoes = await Recorrencias.SugerirAsync();
        Assert.Equal(["NETFLIX.COM 03/2026", "EQUATORIAL ENERGIA"], sugestoes.Select(s => s.Descricao).OrderByDescending(d => d.StartsWith("NET")));

        var netflix = sugestoes.Single(s => s.Descricao.StartsWith("NETFLIX"));
        Assert.Equal((39.9m, false, D(4, 10), 4), (netflix.Valor, netflix.ValorVariavel, netflix.ProximaData, netflix.Meses));
        var energia = sugestoes.Single(s => s.Descricao.StartsWith("EQUATORIAL"));
        Assert.True(energia.ValorVariavel);
        Assert.Equal(D(3, 20), energia.ProximaData);

        await Recorrencias.SalvarAsync(new Recorrencia { Descricao = "Netflix.com", Valor = 39.9m, ContaId = conta.Id, DataInicio = D(4, 10) });
        Assert.DoesNotContain(await Recorrencias.SugerirAsync(), s => s.Descricao.StartsWith("NETFLIX"));
    }

    // ---------------- Divisão e etiquetas ----------------

    [Fact]
    public async Task DividirJuntarEExcluirPartesMantemOTotal()
    {
        var conta = await ContaAsync(1000m);
        var categorias = await S<ICategoriaService>().ListarAsync();
        int Cat(string nome) => categorias.Single(c => c.Nome == nome).Id;
        var compra = await LancarAsync(D(3, 2), 300m, "Supermercado", conta.Id, categoria: "Mercado", pendente: true);
        var servico = S<ITransacaoService>();

        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.DividirAsync(compra.Id,
            [new(Cat("Mercado"), null, 200m), new(Cat("Moradia"), null, 50m)])); // não soma 300

        await servico.DividirAsync(compra.Id, [new(Cat("Mercado"), null, 200m), new(Cat("Moradia"), null, 100m, "Material de limpeza")]);
        var grupo = await servico.ListarDivisaoAsync(compra.Id);
        Assert.Equal([200m, 100m], grupo.Select(t => t.Valor));
        Assert.Equal("Material de limpeza", grupo[1].Descricao);
        Assert.Equal(compra.Id, grupo[1].TransacaoPrincipalId);

        // A situação vale para o grupo inteiro; o saldo segue o total do banco.
        await servico.AlterarSituacaoAsync(grupo[1].Id, SituacaoTransacao.Efetivada);
        Assert.All(await TodasAsync(), t => Assert.Equal(SituacaoTransacao.Efetivada, t.Situacao));
        Assert.Equal(700m, (await S<IContaService>().ListarComSaldoAsync()).Single().Saldo);

        // Relatórios enxergam as categorias das partes.
        var despesas = await Relatorios.DespesasPorCategoriaAsync(D(3, 1), D(3, 31));
        Assert.Equal(100m, despesas.Single(d => d.Categoria == "Moradia").Total);

        // Valor de uma parte só muda pela divisão; a parte segue a data da principal.
        var parte = grupo[1];
        parte.Valor = 120m;
        await Assert.ThrowsAsync<RegraNegocioException>(() => servico.SalvarAsync(parte));

        // Excluir uma parte devolve o valor à principal.
        await servico.ExcluirAsync(grupo[1].Id);
        Assert.Equal(300m, Assert.Single(await TodasAsync()).Valor);

        await servico.DividirAsync(compra.Id, [new(Cat("Mercado"), null, 250m), new(Cat("Lazer"), null, 50m)]);
        var listados = await servico.ListarAsync(new FiltroTransacoes(D(3, 1), D(3, 31)));
        Assert.All(listados, t => Assert.True(t.EhDividida));
        await servico.JuntarAsync(compra.Id);
        Assert.Equal(300m, Assert.Single(await TodasAsync()).Valor);
    }

    [Fact]
    public async Task EtiquetasNormalizamFiltramESomam()
    {
        var conta = await ContaAsync();
        await LancarAsync(D(3, 2), 300m, "Hotel", conta.Id, etiquetas: "viagem, Viagem;  praia ");
        await LancarAsync(D(3, 3), 100m, "Restaurante", conta.Id, etiquetas: "VIAGEM");
        await LancarAsync(D(3, 4), 50m, "Mercado", conta.Id);

        Assert.Equal("viagem; praia", (await TodasAsync())[0].Etiquetas);

        var porEtiqueta = await Relatorios.DespesasPorEtiquetaAsync(D(3, 1), D(3, 31));
        Assert.Equal((400m, 2), porEtiqueta.Where(e => e.Etiqueta.Equals("viagem", StringComparison.OrdinalIgnoreCase)).Select(e => (e.Total, e.Quantidade)).Single());
        Assert.Equal(300m, porEtiqueta.Single(e => e.Etiqueta == "praia").Total);

        var filtradas = await S<ITransacaoService>().ListarAsync(new FiltroTransacoes(D(3, 1), D(3, 31), Texto: "praia"));
        Assert.Equal("Hotel", Assert.Single(filtradas).Descricao);
    }

    [Fact]
    public async Task ExportacaoCsvParaExcel()
    {
        var conta = await ContaAsync();
        await LancarAsync(D(3, 2), 1234.5m, "Loja; \"Centro\"", conta.Id, categoria: "Lazer", etiquetas: "presentes");
        var lista = await S<ITransacaoService>().ListarAsync(new FiltroTransacoes(D(3, 1), D(3, 31)));

        var csv = ExportadorCsv.Transacoes(lista).Split(Environment.NewLine);
        Assert.Equal("Data;Descrição;Tipo;Valor;Categoria;Subcategoria;Conta/Cartão;Situação;Etiquetas;Observação", csv[0]);
        Assert.Equal("02/03/2026;\"Loja; \"\"Centro\"\"\";Despesa;-1234,50;Lazer;;Corrente;Efetivada;presentes;", csv[1]);

        var relatorio = await Relatorios.RelatorioPorCategoriaAsync(D(3, 1), D(3, 31));
        Assert.Equal("03/2026;Despesa;Lazer;;1234,50;1", ExportadorCsv.Relatorio(relatorio).Split(Environment.NewLine)[1]);
    }

    // ---------------- Reabertura completa na conferência ----------------

    [Fact]
    public async Task ReabrirRestauraDataValorETermoAprendido()
    {
        var importacoes = S<IImportacaoService>();
        var arquivo = Extrato(D(3, 1),
            (8, "PAGTO COBRANCA", "EQUATORIAL ENERGIA", -187.45m),
            (9, "COMPRA CARTAO", "ATELIE DESCONHECIDO XYZ", -30m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");
        var categorias = await S<ICategoriaService>().ListarAsync();
        var lazer = categorias.Single(c => c.Nome == "Lazer");

        // Conta de luz prevista como recorrente de valor variável (R$ 200 no dia 5).
        await Recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Luz", Valor = 200m, ContaId = conta.Id, DataInicio = D(3, 5), ValorVariavel = true,
            CategoriaId = categorias.Single(c => c.Nome == "Moradia").Id,
        });

        var id = await importacoes.CriarImportacaoAsync(arquivo, "mar.pdf", conta.Id);
        var itens = (await importacoes.ObterAsync(id))!.Itens.OrderBy(i => i.Ordem).ToList();
        var luzPrevista = (await TodasAsync()).First(t => t.Data == D(3, 5));
        Assert.Equal(luzPrevista.Id, itens[0].TransacaoCorrespondenteId);

        // Aprova: a luz é conciliada (data e valor do extrato) e o ateliê ensina "Lazer".
        await importacoes.AplicarDecisoesAsync(id, [
            new DecisaoItem(itens[0].Id, AcaoItem.Aprovar, itens[0].CategoriaId, itens[0].Descricao, itens[0].SubcategoriaId),
            new DecisaoItem(itens[1].Id, AcaoItem.Aprovar, lazer.Id, itens[1].Descricao)]);
        var conciliada = (await TodasAsync()).Single(t => t.Id == luzPrevista.Id);
        Assert.Equal((D(3, 8), 187.45m), (conciliada.Data, conciliada.Valor));
        Assert.Contains("ATELIE DESCONHECIDO XYZ", (await S<ICategoriaService>().ListarAsync()).Single(c => c.Id == lazer.Id).PalavrasChave);

        // Reabre os dois: a luz volta como estava e o termo aprendido sai da categoria.
        await importacoes.AplicarDecisoesAsync(id, [
            new DecisaoItem(itens[0].Id, AcaoItem.Reabrir, itens[0].CategoriaId, itens[0].Descricao, itens[0].SubcategoriaId),
            new DecisaoItem(itens[1].Id, AcaoItem.Reabrir, lazer.Id, itens[1].Descricao)]);
        var reaberta = (await TodasAsync()).Single(t => t.Id == luzPrevista.Id);
        Assert.Equal((D(3, 5), 200m, SituacaoTransacao.Pendente), (reaberta.Data, reaberta.Valor, reaberta.Situacao));
        Assert.DoesNotContain("ATELIE DESCONHECIDO XYZ", (await S<ICategoriaService>().ListarAsync()).Single(c => c.Id == lazer.Id).PalavrasChave);
    }

    private static ArquivoLido Extrato(DateOnly inicio, params (int Dia, string Historico, string Complemento, decimal Valor)[] itens)
    {
        var extrato = new ExtratoImportado
        {
            Banco = "next (237 - Banco Bradesco S.A.)", Agencia = "1234", NumeroConta = "123456-7",
            PeriodoInicio = inicio, PeriodoFim = inicio.AddMonths(1).AddDays(-1), SaldoAnterior = 5000m,
        };

        var saldo = 5000m;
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

    /// <summary>Relógio fixo, no fuso UTC (as datas de hoje vêm de GetLocalNow).</summary>
    private sealed class Relogio(DateTime inicio) : TimeProvider
    {
        private DateTimeOffset _agora = new(DateTime.SpecifyKind(inicio, DateTimeKind.Utc));
        public override DateTimeOffset GetUtcNow() => _agora;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Definir(DateTime data) => _agora = new DateTimeOffset(DateTime.SpecifyKind(data, DateTimeKind.Utc));
    }
}
