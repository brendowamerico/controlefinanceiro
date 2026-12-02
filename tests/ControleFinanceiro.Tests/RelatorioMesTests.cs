using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Resumos;

namespace ControleFinanceiro.Tests;

public sealed class RelatorioMesTests
{
    private static readonly DateOnly Dezembro = new(2026, 12, 1);

    private static RelatorioMes Montar(decimal despesas, decimal despesasAnteriores, IEnumerable<Transacao>? transacoes = null) =>
        RelatorioMes.Montar(Dezembro,
            new ResumoMensal(1000m, 3000m, despesas, 0, 0),
            new ResumoMensal(0, 2800m, despesasAnteriores, 0, 0),
            [new TotalCategoria("Alimentação", "#16A34A", 600m), new TotalCategoria("Transporte", "#2563EB", 300m), new TotalCategoria("Lazer", "#9333EA", 100m)],
            [new TotalCategoria("Alimentação", "#16A34A", 500m), new TotalCategoria("Transporte", "#2563EB", 300m)],
            transacoes ?? []);

    [Fact]
    public void ComparaComOMesAnterior()
    {
        var r = Montar(despesas: 1100m, despesasAnteriores: 1000m);
        Assert.Equal("dezembro de 2026", r.Titulo);
        Assert.Equal("Você gastou 10% a mais que em novembro.", r.ComparacaoDespesas);
        Assert.Equal("Sobrou R$ 1.900,00", r.ResultadoTexto);

        Assert.Equal("Alimentação", r.Categorias[0].Categoria);
        Assert.Equal("+20%", r.Categorias[0].Variacao);
        Assert.True(r.Categorias[0].Subiu);
        Assert.Equal("=", r.Categorias[1].Variacao);
        Assert.Equal("nova", r.Categorias[2].Variacao);
        Assert.Equal(1.0, r.Categorias[0].Fracao);
        Assert.Equal(0.5, r.Categorias[1].Fracao);
    }

    [Fact]
    public void GastouMenosOuSemComparacao()
    {
        Assert.Equal("Você gastou 20% a menos que em novembro.", Montar(800m, 1000m).ComparacaoDespesas);
        Assert.Equal("Sem gastos em novembro para comparar.", Montar(800m, 0m).ComparacaoDespesas);
        Assert.Equal("Faltou R$ 500,00", Montar(3500m, 0m).ResultadoTexto);
    }

    [Fact]
    public void MaioresGastosSemTransferenciasPendentesNemInternas()
    {
        var interna = new Categoria { Nome = "Investimento", MovimentacaoInterna = true };
        var transacoes = new List<Transacao>
        {
            new() { Descricao = "Aluguel", Valor = 1500m, Tipo = TipoTransacao.Despesa, Data = Dezembro.AddDays(4) },
            new() { Descricao = "Mercado", Valor = 400m, Tipo = TipoTransacao.Despesa, Data = Dezembro.AddDays(9) },
            new() { Descricao = "Transferência", Valor = 5000m, Tipo = TipoTransacao.Despesa, TransferenciaId = 7 },
            new() { Descricao = "Futuro", Valor = 3000m, Tipo = TipoTransacao.Despesa, Situacao = SituacaoTransacao.Pendente },
            new() { Descricao = "Aplicação", Valor = 2000m, Tipo = TipoTransacao.Despesa, Categoria = interna },
            new() { Descricao = "Salário", Valor = 9000m, Tipo = TipoTransacao.Receita },
        };

        var gastos = Montar(1900m, 1000m, transacoes).MaioresGastos;
        Assert.Equal(["Aluguel", "Mercado"], gastos.Select(g => g.Descricao));
        Assert.Equal("Sem categoria", gastos[0].Categoria);
    }
}
