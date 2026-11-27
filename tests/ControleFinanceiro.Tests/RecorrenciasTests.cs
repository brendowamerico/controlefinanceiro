using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Servicos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Lançamentos recorrentes sobre um banco SQLite temporário, com relógio controlado pelo teste.</summary>
public sealed class RecorrenciasTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-recorrencia-{Guid.NewGuid():N}.db");
    private readonly RelogioDeTeste _relogio = new(new DateTime(2026, 3, 10, 9, 0, 0));
    private ServiceProvider _servicos = null!;
    private RecorrenciaService _recorrencias = null!;

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(S<IDbContextFactory<AppDbContext>>());
        _recorrencias = new RecorrenciaService(S<IDbContextFactory<AppDbContext>>(), _relogio);
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    private async Task<Conta> NovaContaAsync()
    {
        var conta = new Conta { Nome = "Corrente" };
        await S<IContaService>().SalvarAsync(conta);
        return conta;
    }

    private async Task<List<Transacao>> LancamentosAsync()
    {
        await using var db = await S<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking().OrderBy(t => t.Data).ToListAsync();
    }

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    [Fact]
    public async Task GeraPendentesAteOFimDoMesSeguinteSemRecriarExcluidos()
    {
        var conta = await NovaContaAsync();
        await _recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Aluguel", Valor = 1500m, ContaId = conta.Id, DataInicio = D(2026, 1, 31),
        });

        // Hoje é 10/03: do primeiro lançamento até o fim de abril, mantendo o dia 31 (ajustado nos meses curtos).
        var lancamentos = await LancamentosAsync();
        Assert.Equal([D(2026, 1, 31), D(2026, 2, 28), D(2026, 3, 31), D(2026, 4, 30)], lancamentos.Select(t => t.Data));
        Assert.All(lancamentos, t =>
        {
            Assert.Equal(SituacaoTransacao.Pendente, t.Situacao);
            Assert.Equal(1500m, t.Valor);
            Assert.True(t.EhRecorrente);
        });
        Assert.Equal(0, await _recorrencias.GerarAsync()); // nada novo no mesmo dia

        // O usuário exclui a ocorrência de abril (ex.: mês sem aluguel): ela não volta.
        await S<ITransacaoService>().ExcluirAsync(lancamentos[^1].Id);
        _relogio.Avancar(TimeSpan.FromDays(23)); // 02/04 → horizonte vai até 31/05
        Assert.Equal(1, await _recorrencias.GerarAsync());

        Assert.Equal([D(2026, 1, 31), D(2026, 2, 28), D(2026, 3, 31), D(2026, 5, 31)], (await LancamentosAsync()).Select(t => t.Data));

        // Lançamentos previstos entram no saldo previsto, não no atual.
        var resumo = Assert.Single(await S<IContaService>().ListarComSaldoAsync());
        Assert.Equal(0m, resumo.Saldo);
        Assert.Equal(-6000m, resumo.SaldoPrevisto);
    }

    [Fact]
    public async Task NoCartaoLancaEfetivadaSoNoDiaDaCobranca()
    {
        var cartao = new CartaoCredito { Nome = "Visa", DiaFechamento = 5, DiaVencimento = 12, Limite = 1000m };
        await S<ICartaoService>().SalvarAsync(cartao);

        await _recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Streaming", Valor = 39.90m, CartaoCreditoId = cartao.Id, DataInicio = D(2026, 2, 15),
        });

        var fevereiro = Assert.Single(await LancamentosAsync());
        Assert.Equal(D(2026, 2, 15), fevereiro.Data);
        Assert.Equal(SituacaoTransacao.Efetivada, fevereiro.Situacao);
        Assert.Equal(D(2026, 3, 1), fevereiro.MesFatura); // depois do fechamento (dia 5): fatura do mês seguinte
        Assert.Null(fevereiro.ContaId);

        _relogio.Avancar(TimeSpan.FromDays(5)); // 15/03
        Assert.Equal(1, await _recorrencias.GerarAsync());

        await Assert.ThrowsAsync<RegraNegocioException>(() => _recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Estorno", Valor = 10m, Tipo = TipoTransacao.Receita, CartaoCreditoId = cartao.Id, DataInicio = D(2026, 3, 1),
        }));
    }

    [Fact]
    public async Task EditarRefazOsPendentesFuturosEPreservaOsConfirmados()
    {
        var conta = await NovaContaAsync();
        var recorrencia = new Recorrencia { Descricao = "Internet", Valor = 100m, ContaId = conta.Id, DataInicio = D(2026, 3, 5) };
        await _recorrencias.SalvarAsync(recorrencia);
        var gerados = await LancamentosAsync();
        Assert.Equal([D(2026, 3, 5), D(2026, 4, 5)], gerados.Select(t => t.Data));

        // Abril foi pago adiantado.
        await S<ITransacaoService>().AlterarSituacaoAsync(gerados[1].Id, SituacaoTransacao.Efetivada);

        var editada = (await _recorrencias.ListarAsync()).Single();
        editada.Valor = 120m;
        editada.Descricao = "Internet fibra";
        await _recorrencias.SalvarAsync(editada);

        var depois = await LancamentosAsync();
        Assert.Equal(2, depois.Count); // abril confirmado não é duplicado
        Assert.Equal((100m, "Internet", SituacaoTransacao.Pendente), (depois[0].Valor, depois[0].Descricao, depois[0].Situacao)); // anterior a hoje
        Assert.Equal((100m, SituacaoTransacao.Efetivada), (depois[1].Valor, depois[1].Situacao));

        _relogio.Avancar(TimeSpan.FromDays(31)); // 10/04
        await _recorrencias.GerarAsync();
        var maio = (await LancamentosAsync()).Last();
        Assert.Equal((D(2026, 5, 5), 120m, "Internet fibra"), (maio.Data, maio.Valor, maio.Descricao));
    }

    [Fact]
    public async Task PausarRetomarEExcluir()
    {
        var conta = await NovaContaAsync();
        await _recorrencias.SalvarAsync(new Recorrencia { Descricao = "Academia", Valor = 90m, ContaId = conta.Id, DataInicio = D(2026, 3, 1) });
        Assert.Equal(2, (await LancamentosAsync()).Count); // 01/03 (atrasado) e 01/04

        var recorrencia = (await _recorrencias.ListarAsync()).Single();
        recorrencia.Ativa = false;
        await _recorrencias.SalvarAsync(recorrencia);
        Assert.Equal([D(2026, 3, 1)], (await LancamentosAsync()).Select(t => t.Data)); // pendente futuro removido
        _relogio.Avancar(TimeSpan.FromDays(40));
        Assert.Equal(0, await _recorrencias.GerarAsync());

        // Retomada em 19/04: não preenche o que ficou para trás, segue de hoje em diante.
        recorrencia = (await _recorrencias.ListarAsync()).Single();
        recorrencia.Ativa = true;
        await _recorrencias.SalvarAsync(recorrencia);
        Assert.Equal([D(2026, 3, 1), D(2026, 5, 1)], (await LancamentosAsync()).Select(t => t.Data));

        await _recorrencias.ExcluirAsync(recorrencia.Id);
        var restante = Assert.Single(await LancamentosAsync());
        Assert.Equal(D(2026, 3, 1), restante.Data); // histórico mantido, sem vínculo
        Assert.Null(restante.RecorrenciaId);
        Assert.Empty(await _recorrencias.ListarAsync());
    }

    [Fact]
    public async Task SemanalRespeitaADataFinal()
    {
        var conta = await NovaContaAsync();
        await _recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Feira", Valor = 50m, ContaId = conta.Id, Frequencia = FrequenciaRecorrencia.Semanal,
            DataInicio = D(2026, 3, 2), DataFim = D(2026, 3, 20),
        });

        Assert.Equal([D(2026, 3, 2), D(2026, 3, 9), D(2026, 3, 16)], (await LancamentosAsync()).Select(t => t.Data));
        var linha = (await _recorrencias.ListarAsync()).Single();
        Assert.Null(linha.ProximaData);
        Assert.Equal(216.67m, linha.ValorMensal); // 50 × 52 / 12

        await Assert.ThrowsAsync<RegraNegocioException>(() => _recorrencias.SalvarAsync(new Recorrencia
        {
            Descricao = "Errada", Valor = 1m, ContaId = conta.Id, DataInicio = D(2026, 3, 2), DataFim = D(2026, 3, 1),
        }));
    }

    [Fact]
    public async Task ImportacaoConciliaOsLancamentosPrevistos()
    {
        _relogio.Definir(new DateTime(2026, 1, 2, 9, 0, 0));
        var importacoes = S<IImportacaoService>();
        var arquivo = Extrato(D(2026, 1, 1),
            (6, "PAGTO ALUGUEL", "IMOBILIARIA CENTRO", -1500m),
            (9, "PAGTO COBRANCA", "EQUATORIAL ENERGIA", -187.45m),
            (10, "PAGTO COBRANCA", "CONDOMINIO RESIDENCIAL", -310m));
        var conta = await importacoes.CriarContaDoExtratoAsync(arquivo.Extrato, "next");

        var categorias = await S<ICategoriaService>().ListarAsync(TipoTransacao.Despesa);
        var moradia = categorias.Single(c => c.Nome == "Moradia");
        var energia = moradia.Subcategorias.Single(s => s.Nome == "Energia");

        Recorrencia Nova(string descricao, decimal valor, int dia, bool variavel = false) => new()
        {
            Descricao = descricao, Valor = valor, ContaId = conta.Id, DataInicio = D(2026, 1, dia),
            CategoriaId = moradia.Id, ValorVariavel = variavel,
        };

        await _recorrencias.SalvarAsync(Nova("Aluguel", 1500m, 5));
        var luz = Nova("Energia", 200m, 10, variavel: true);
        luz.SubcategoriaId = energia.Id;
        await _recorrencias.SalvarAsync(luz);
        await _recorrencias.SalvarAsync(Nova("Condomínio", 300m, 10)); // valor fixo diferente do extrato: não concilia

        var previstos = (await LancamentosAsync()).Where(t => t.Data.Month == 1).ToDictionary(t => t.Descricao);

        var id = await importacoes.CriarImportacaoAsync(arquivo, "jan.pdf", conta.Id);
        var itens = (await importacoes.ObterAsync(id))!.Itens.OrderBy(i => i.Ordem).ToList();
        Assert.Equal(previstos["Aluguel"].Id, itens[0].TransacaoCorrespondenteId);
        Assert.Equal(previstos["Energia"].Id, itens[1].TransacaoCorrespondenteId);
        Assert.Null(itens[2].TransacaoCorrespondenteId);

        var resultado = await importacoes.AplicarDecisoesAsync(id,
            itens.Select(i => new DecisaoItem(i.Id, AcaoItem.Aprovar, i.CategoriaId, i.Descricao, i.SubcategoriaId)).ToList());
        Assert.Equal((2, 1), (resultado.Conciliadas, resultado.Criadas));

        var depois = await LancamentosAsync();
        var luzConciliada = depois.Single(t => t.Id == previstos["Energia"].Id);
        Assert.Equal((SituacaoTransacao.Conciliada, 187.45m, D(2026, 1, 9)), (luzConciliada.Situacao, luzConciliada.Valor, luzConciliada.Data));
        Assert.Equal(SituacaoTransacao.Pendente, depois.Single(t => t.Id == previstos["Condomínio"].Id).Situacao);
        Assert.Equal(3, depois.Count(t => t.Data.Month == 2 && t.Situacao == SituacaoTransacao.Pendente)); // fevereiro segue previsto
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

    /// <summary>Relógio no fuso local do teste (as datas de hoje são calculadas em horário local).</summary>
    private sealed class RelogioDeTeste(DateTime inicio) : TimeProvider
    {
        private DateTimeOffset _agora = new(DateTime.SpecifyKind(inicio, DateTimeKind.Utc));
        public override DateTimeOffset GetUtcNow() => _agora;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Avancar(TimeSpan tempo) => _agora += tempo;
        public void Definir(DateTime data) => _agora = new DateTimeOffset(DateTime.SpecifyKind(data, DateTimeKind.Utc));
    }
}
