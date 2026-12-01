using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Notificacoes;

namespace ControleFinanceiro.Tests;

public sealed class MontadorLancamentoTests
{
    private static readonly DateTime Recebida = new(2026, 12, 1, 14, 30, 0);

    private static readonly IReadOnlyList<CartaoCredito> Cartoes =
    [
        new CartaoCredito { Id = 1, Nome = "Visa", Final = "1234", Ativo = true },
        new CartaoCredito { Id = 2, Nome = "Antigo", Final = "9999", Ativo = false },
    ];

    private static readonly IReadOnlyList<Conta> Contas =
    [
        new Conta { Id = 10, Nome = "Corrente", Ativa = true },
        new Conta { Id = 11, Nome = "Encerrada", Ativa = false },
    ];

    private static readonly IReadOnlyList<Categoria> Categorias =
    [
        new Categoria { Id = 100, Nome = "Alimentação", Tipo = TipoTransacao.Despesa, PalavrasChave = "padaria; mercado" },
        new Categoria { Id = 200, Nome = "Salário", Tipo = TipoTransacao.Receita, PalavrasChave = "salario" },
    ];

    private static DadosNotificacao Compra(string? final = "1234") =>
        new(25.90m, TipoTransacao.Despesa, "PADARIA SAO JOSE", "Banco Exemplo", Recebida, final);

    [Fact]
    public void CompraComFinalVaiParaOCartaoComCategoria()
    {
        var t = MontadorLancamento.Montar(Compra(), Cartoes, Contas, contaLembrada: 10, cartaoLembrado: null, Categorias);

        Assert.NotNull(t);
        Assert.Equal(1, t.CartaoCreditoId);
        Assert.Null(t.ContaId);
        Assert.Equal(25.90m, t.Valor);
        Assert.Equal(TipoTransacao.Despesa, t.Tipo);
        Assert.Equal(new DateOnly(2026, 12, 1), t.Data);
        Assert.Equal(100, t.CategoriaId);
        Assert.Equal(SituacaoTransacao.Efetivada, t.Situacao);
        Assert.Contains("automaticamente", t.Observacao);
    }

    [Fact]
    public void SemFinalUsaAContaLembradaDoBanco()
    {
        var pix = new DadosNotificacao(150m, TipoTransacao.Receita, "Pix de MARIA", "Banco Exemplo", Recebida, null);
        var t = MontadorLancamento.Montar(pix, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: null, Categorias);

        Assert.NotNull(t);
        Assert.Equal(10, t.ContaId);
        Assert.Null(t.CartaoCreditoId);
        Assert.Null(t.CategoriaId); // nenhuma palavra-chave de receita combina
    }

    [Fact]
    public void FinalDesconhecidoUsaOCartaoLembrado()
    {
        var t = MontadorLancamento.Montar(Compra(final: "5555"), Cartoes, Contas, contaLembrada: null, cartaoLembrado: 1, Categorias);
        Assert.Equal(1, t?.CartaoCreditoId);
    }

    [Theory]
    [InlineData(null, null)]  // nunca lançado deste banco
    [InlineData(11, null)]    // conta lembrada foi desativada
    [InlineData(null, 2)]     // cartão lembrado foi desativado
    public void SemSaberOndeLancarFicaParaConferir(int? conta, int? cartao)
    {
        Assert.Null(MontadorLancamento.Montar(Compra(final: "9999"), Cartoes, Contas, conta, cartao, Categorias));
    }

    [Fact]
    public void SemDescricaoUsaONomeDoApp()
    {
        var dados = new DadosNotificacao(10m, TipoTransacao.Despesa, "  ", "Banco Exemplo", Recebida, "1234");
        Assert.Equal("Banco Exemplo", MontadorLancamento.Montar(dados, Cartoes, Contas, null, null, Categorias)?.Descricao);
    }
}
