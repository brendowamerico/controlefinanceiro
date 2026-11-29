using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Servicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Cálculo dos lembretes do dia (contas, faturas, orçamentos e importações), com relógio fixo em 10/03/2026.</summary>
public sealed class LembretesTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-lembretes-{Guid.NewGuid():N}.db");
    private readonly Relogio _relogio = new(new DateTime(2026, 3, 10));
    private ServiceProvider _servicos = null!;

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();
    private IDbContextFactory<AppDbContext> Fabrica => S<IDbContextFactory<AppDbContext>>();
    private static DateOnly D(int mes, int dia) => new(2026, mes, dia);

    private LembreteService Lembretes => new(Fabrica,
        new RelatorioService(Fabrica, S<IContaService>(), S<ICartaoService>(), _relogio),
        S<IOrcamentoService>(), S<ICartaoService>(), _relogio);

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(Fabrica);
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    private async Task<Conta> ContaAsync()
    {
        var conta = new Conta { Nome = "Conta", SaldoInicial = 1000m };
        await S<IContaService>().SalvarAsync(conta);
        return conta;
    }

    private Task LancarAsync(Conta conta, DateOnly data, string descricao, decimal valor, TipoTransacao tipo = TipoTransacao.Despesa,
        SituacaoTransacao situacao = SituacaoTransacao.Pendente) =>
        S<ITransacaoService>().SalvarAsync(new Transacao
            { Data = data, Descricao = descricao, Valor = valor, Tipo = tipo, Situacao = situacao, ContaId = conta.Id });

    [Fact]
    public async Task ContasAVencerAtrasadasEHojeSaoAvisadasComChavesPorEtapa()
    {
        var conta = await ContaAsync();
        await LancarAsync(conta, D(3, 12), "Aluguel", 900m);
        await LancarAsync(conta, D(3, 10), "Internet", 100m);
        await LancarAsync(conta, D(3, 8), "Energia", 150m);
        await LancarAsync(conta, D(3, 20), "Escola", 300m);           // fora da janela de 3 dias
        await LancarAsync(conta, D(3, 11), "Salário", 3000m, TipoTransacao.Receita); // receita não é lembrete

        var lembretes = await Lembretes.CalcularAsync(new OpcoesLembretes(DiasAntesDoVencimento: 3));

        var aluguel = Assert.Single(lembretes, l => l.Titulo.Contains("Aluguel"));
        Assert.Equal((TipoLembrete.ContaAVencer, false), (aluguel.Tipo, aluguel.Urgente));
        Assert.Contains("vence em 2 dias", aluguel.Mensagem);
        Assert.EndsWith(":antes", aluguel.Chave);

        var internet = Assert.Single(lembretes, l => l.Titulo.Contains("Internet"));
        Assert.True(internet.Urgente);
        Assert.Contains("vence hoje", internet.Mensagem);

        var energia = Assert.Single(lembretes, l => l.Titulo.Contains("Energia"));
        Assert.Equal(TipoLembrete.ContaAtrasada, energia.Tipo);
        Assert.EndsWith(":atrasada:20260310", energia.Chave); // repete uma vez por dia
        Assert.Contains("venceu há 2 dia(s)", energia.Mensagem);

        Assert.DoesNotContain(lembretes, l => l.Titulo.Contains("Escola") || l.Titulo.Contains("Salário"));
        Assert.True(lembretes[0].Urgente); // urgentes primeiro
    }

    [Fact]
    public async Task FaturaFechandoOrcamentoEstouradoEImportacoesAtrasadas()
    {
        var conta = await ContaAsync();
        var cartao = new CartaoCredito { Nome = "Cartão", DiaFechamento = 11, DiaVencimento = 18, Limite = 1000m };
        await S<ICartaoService>().SalvarAsync(cartao);
        await S<ITransacaoService>().SalvarAsync(new Transacao
            { Data = D(3, 5), Descricao = "Mercado", Valor = 100m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id });

        var mercado = (await S<ICategoriaService>().ListarAsync(TipoTransacao.Despesa)).First(c => c.Nome == "Mercado");
        await S<IOrcamentoService>().SalvarAsync(new Orcamento { CategoriaId = mercado.Id, ValorMensal = 50m });
        await S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(3, 2), Descricao = "Supermercado", Valor = 80m, Tipo = TipoTransacao.Despesa, CategoriaId = mercado.Id,
            ContaId = conta.Id, Situacao = SituacaoTransacao.Efetivada,
        });

        // Extrato importado só até janeiro; fatura importada só a de janeiro.
        await using (var db = await Fabrica.CreateDbContextAsync())
        {
            db.Importacoes.Add(new Importacao { NomeArquivo = "jan.pdf", ContaId = conta.Id, PeriodoInicio = D(1, 1), PeriodoFim = D(1, 31), Status = StatusImportacao.Concluida });
            db.Importacoes.Add(new Importacao { NomeArquivo = "fat.pdf", CartaoCreditoId = cartao.Id, MesFatura = D(1, 1), Status = StatusImportacao.Concluida });
            await db.SaveChangesAsync();
        }

        var lembretes = await Lembretes.CalcularAsync(new OpcoesLembretes());

        var fechando = Assert.Single(lembretes, l => l.Tipo == TipoLembrete.FaturaFechando);
        Assert.Equal("Fatura Cartão fecha amanhã", fechando.Titulo);
        Assert.Contains("R$ 100,00", fechando.Mensagem);

        var orcamento = Assert.Single(lembretes, l => l.Tipo == TipoLembrete.Orcamento);
        Assert.True(orcamento.Urgente);
        Assert.Contains("Mercado", orcamento.Titulo);
        Assert.EndsWith(":Estourado", orcamento.Chave);

        Assert.Contains(lembretes, l => l is { Tipo: TipoLembrete.ImportarExtrato } && l.Chave == $"importar:conta:{conta.Id}:202602");
        Assert.Contains(lembretes, l => l is { Tipo: TipoLembrete.ImportarExtrato } && l.Chave == $"importar:cartao:{cartao.Id}:202602");

        // Desligados nas opções, ou antes do dia combinado para importar, não aparecem.
        var poucos = await Lembretes.CalcularAsync(new OpcoesLembretes(FaturaFechando: false, Orcamentos: false, DiaParaImportar: 15));
        Assert.DoesNotContain(poucos, l => l.Tipo is TipoLembrete.FaturaFechando or TipoLembrete.Orcamento or TipoLembrete.ImportarExtrato);
    }

    /// <summary>Relógio fixo, no fuso UTC (as datas de hoje vêm de GetLocalNow).</summary>
    private sealed class Relogio(DateTime inicio) : TimeProvider
    {
        private readonly DateTimeOffset _agora = new(DateTime.SpecifyKind(inicio, DateTimeKind.Utc));
        public override DateTimeOffset GetUtcNow() => _agora;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
