using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Orçamentos por categoria sobre um banco SQLite temporário (com as categorias padrão).</summary>
public sealed class OrcamentosTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-orcamento-{Guid.NewGuid():N}.db");
    private ServiceProvider _servicos = null!;
    private IReadOnlyList<Categoria> _categorias = [];
    private Conta _conta = null!;

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();
    private IOrcamentoService Orcamentos => S<IOrcamentoService>();
    private Categoria Cat(string nome) => _categorias.Single(c => c.Nome == nome);
    private Subcategoria Sub(string categoria, string nome) => Cat(categoria).Subcategorias.Single(s => s.Nome == nome);

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection().AddInfraestrutura(_banco).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(S<IDbContextFactory<AppDbContext>>());

        // Subcategoria interna dentro de uma categoria de despesa: não deve contar no orçamento da categoria.
        await S<ICategoriaService>().SalvarSubcategoriaAsync(new Subcategoria
        {
            CategoriaId = (await S<ICategoriaService>().ListarAsync()).Single(c => c.Nome == "Moradia").Id,
            Nome = "Reserva da casa", MovimentacaoInterna = true,
        });
        _categorias = await S<ICategoriaService>().ListarAsync();

        _conta = new Conta { Nome = "Corrente" };
        await S<IContaService>().SalvarAsync(_conta);
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    private Task LancarAsync(DateOnly data, decimal valor, Categoria categoria, Subcategoria? subcategoria = null,
        bool pendente = false, int? cartaoId = null, TipoTransacao tipo = TipoTransacao.Despesa) =>
        S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = data, Descricao = categoria.Nome, Valor = valor, Tipo = tipo,
            Situacao = pendente ? SituacaoTransacao.Pendente : SituacaoTransacao.Efetivada,
            CategoriaId = categoria.Id, SubcategoriaId = subcategoria?.Id,
            ContaId = cartaoId is null ? _conta.Id : null, CartaoCreditoId = cartaoId,
        });

    private Task CriarAsync(Categoria categoria, decimal limite, Subcategoria? subcategoria = null) =>
        Orcamentos.SalvarAsync(new Orcamento { CategoriaId = categoria.Id, SubcategoriaId = subcategoria?.Id, ValorMensal = limite });

    private static DateOnly D(int mes, int dia) => new(2026, mes, dia);

    [Fact]
    public async Task AcompanhaOGastoEOsPendentesDoMes()
    {
        var cartao = new CartaoCredito { Nome = "Visa", DiaFechamento = 25, DiaVencimento = 5, Limite = 5000m };
        await S<ICartaoService>().SalvarAsync(cartao);

        var moradia = Cat("Moradia");
        var energia = Sub("Moradia", "Energia");
        await CriarAsync(moradia, 1000m);
        await CriarAsync(moradia, 200m, energia);
        await CriarAsync(Cat("Mercado"), 100m);
        await CriarAsync(Cat("Lazer"), 500m);

        await LancarAsync(D(3, 5), 700m, moradia, Sub("Moradia", "Aluguel"));
        await LancarAsync(D(3, 10), 180m, moradia, energia);
        await LancarAsync(D(3, 28), 50m, moradia, energia, pendente: true);  // previsto
        await LancarAsync(D(3, 15), 100m, moradia, cartaoId: cartao.Id);     // cartão conta pela data da compra
        await LancarAsync(D(3, 16), 300m, moradia, Sub("Moradia", "Reserva da casa")); // interna: fora
        await LancarAsync(D(3, 17), 40m, moradia, tipo: TipoTransacao.Receita); // receita (estorno): fora
        await LancarAsync(D(4, 1), 999m, moradia);                            // outro mês
        await LancarAsync(D(3, 2), 150m, Cat("Mercado"));
        await LancarAsync(D(3, 3), 100m, Cat("Lazer"));

        var situacoes = await Orcamentos.AcompanharAsync(D(3, 1));
        Assert.Equal(["Lazer", "Mercado", "Moradia", "Moradia › Energia"], situacoes.Select(s => s.Nome));

        var porNome = situacoes.ToDictionary(s => s.Nome);
        var casa = porNome["Moradia"];
        Assert.Equal((980m, 50m), (casa.Gasto, casa.Previsto));
        Assert.Equal(NivelOrcamento.Atencao, casa.Nivel); // 98% do limite

        var luz = porNome["Moradia › Energia"];
        Assert.Equal((180m, 50m, 20m), (luz.Gasto, luz.Previsto, luz.Restante));
        Assert.Equal(NivelOrcamento.Atencao, luz.Nivel);

        var mercado = porNome["Mercado"];
        Assert.Equal(NivelOrcamento.Estourado, mercado.Nivel);
        Assert.Equal(50m, mercado.Excedente);

        Assert.Equal(NivelOrcamento.Ok, porNome["Lazer"].Nivel);
        Assert.Equal(0.2, porNome["Lazer"].Percentual, 3);
    }

    [Fact]
    public async Task PendentesQuePassamDoLimitePedemAtencao()
    {
        await CriarAsync(Cat("Saúde"), 300m);
        await LancarAsync(D(3, 1), 100m, Cat("Saúde"));
        await LancarAsync(D(3, 20), 250m, Cat("Saúde"), pendente: true);

        var saude = Assert.Single(await Orcamentos.AcompanharAsync(D(3, 1)));
        Assert.Equal(NivelOrcamento.Atencao, saude.Nivel); // 33% gasto, mas 100 + 250 passa de 300
    }

    [Fact]
    public async Task ValidaOsOrcamentos()
    {
        await CriarAsync(Cat("Mercado"), 800m);

        async Task Recusa(Orcamento o) => await Assert.ThrowsAsync<RegraNegocioException>(() => Orcamentos.SalvarAsync(o));

        await Recusa(new Orcamento { CategoriaId = Cat("Mercado").Id, ValorMensal = 500m });          // duplicado
        await Recusa(new Orcamento { CategoriaId = Cat("Lazer").Id, ValorMensal = 0m });              // sem valor
        await Recusa(new Orcamento { CategoriaId = Cat("Salário").Id, ValorMensal = 100m });          // receita
        await Recusa(new Orcamento { CategoriaId = Cat("Pagamento de Fatura").Id, ValorMensal = 100m }); // sistema
        await Recusa(new Orcamento { CategoriaId = Cat(InicializadorBanco.NomeAplicacoes).Id, ValorMensal = 100m }); // interna
        await Recusa(new Orcamento { CategoriaId = Cat("Lazer").Id, SubcategoriaId = Sub("Moradia", "Energia").Id, ValorMensal = 100m });
        await Recusa(new Orcamento { CategoriaId = Cat("Moradia").Id, SubcategoriaId = Sub("Moradia", "Reserva da casa").Id, ValorMensal = 100m });

        // Editar o existente (mesma categoria) é permitido; excluir remove só o orçamento.
        var mercado = (await Orcamentos.AcompanharAsync(D(3, 1))).Single().Orcamento;
        mercado.ValorMensal = 900m;
        await Orcamentos.SalvarAsync(mercado);
        Assert.Equal(900m, (await Orcamentos.AcompanharAsync(D(3, 1))).Single().Limite);

        await Orcamentos.ExcluirAsync(mercado.Id);
        Assert.Empty(await Orcamentos.AcompanharAsync(D(3, 1)));
    }

    [Fact]
    public async Task MediaDosTresMesesAnteriores()
    {
        var mercado = Cat("Mercado");
        await LancarAsync(D(1, 10), 300m, mercado);
        await LancarAsync(D(2, 10), 150m, mercado, Sub("Mercado", "Padaria"));
        await LancarAsync(D(3, 10), 60m, mercado, pendente: true); // pendente não entra
        await LancarAsync(D(4, 2), 500m, mercado);                 // o próprio mês não entra

        Assert.Equal(150m, await Orcamentos.MediaMensalAsync(mercado.Id, null, D(4, 1)));
        Assert.Equal(50m, await Orcamentos.MediaMensalAsync(mercado.Id, Sub("Mercado", "Padaria").Id, D(4, 1)));
    }
}
