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

    [Theory]
    [InlineData("Você enviou um Pix de R$ 50,00 para JOAO SILVA.", null, NaturezaMovimentacao.Conta)]
    [InlineData("Compra no débito de R$ 12,00 no cartão final 1234", "1234", NaturezaMovimentacao.Conta)]
    [InlineData("Boleto de R$ 99,90 pago", null, NaturezaMovimentacao.Conta)]
    [InlineData("Transferência recebida de R$ 300,00", null, NaturezaMovimentacao.Conta)]
    [InlineData("Compra aprovada de R$ 25,90 em PADARIA", null, NaturezaMovimentacao.Cartao)]
    [InlineData("Compra no crédito de R$ 80,00", null, NaturezaMovimentacao.Cartao)]
    [InlineData("R$ 40,00 em LOJA X", "1234", NaturezaMovimentacao.Cartao)]
    [InlineData("Pagamento de R$ 40,00 realizado", null, NaturezaMovimentacao.Indefinida)]
    public void ClassificaContaOuCartaoPeloTexto(string texto, string? final, NaturezaMovimentacao esperada) =>
        Assert.Equal(esperada, MontadorLancamento.Natureza(texto, final));

    [Fact]
    public void PixVaiParaAContaMesmoComCartaoLembrado()
    {
        var pix = new DadosNotificacao(50m, TipoTransacao.Despesa, "JOAO SILVA", "Banco Exemplo", Recebida, null,
            "Pix enviado — Você enviou um Pix de R$ 50,00 para JOAO SILVA.");
        var t = MontadorLancamento.Montar(pix, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: 1, Categorias);
        Assert.Equal(10, t?.ContaId);
        Assert.Null(t?.CartaoCreditoId);

        // Sem conta lembrada, o Pix não vai para o cartão: fica para conferir.
        Assert.Null(MontadorLancamento.Montar(pix, Cartoes, Contas, contaLembrada: null, cartaoLembrado: 1, Categorias));
    }

    [Fact]
    public void CompraSemFinalVaiParaOCartaoMesmoComContaLembrada()
    {
        var compra = new DadosNotificacao(80m, TipoTransacao.Despesa, "LOJA X", "Banco Exemplo", Recebida, null, "Compra aprovada de R$ 80,00 em LOJA X");
        var t = MontadorLancamento.Montar(compra, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: 1, Categorias);
        Assert.Equal(1, t?.CartaoCreditoId);
        Assert.Null(t?.ContaId);
    }

    [Fact]
    public void CompraSemFinalDeBancoSoComContaVaiParaAConta()
    {
        var compra = new DadosNotificacao(42m, TipoTransacao.Despesa, "MERCADO", "Banco Exemplo", Recebida, null, "Compra aprovada de R$ 42,00 em MERCADO");
        Assert.Equal(10, MontadorLancamento.Montar(compra, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: null, Categorias)?.ContaId);

        // Com final de um cartão que não está cadastrado: fica para conferir (não cai na conta).
        var comFinal = compra with { FinalCartao = "5555" };
        Assert.Null(MontadorLancamento.Montar(comFinal, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: null, Categorias));
    }

    [Fact]
    public void SemDarParaSaberComContaECartaoFicaParaConferir()
    {
        var pagamento = new DadosNotificacao(40m, TipoTransacao.Despesa, "", "Banco Exemplo", Recebida, null, "Pagamento de R$ 40,00 realizado");
        Assert.Null(MontadorLancamento.Montar(pagamento, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: 1, Categorias));
        Assert.Equal(10, MontadorLancamento.Montar(pagamento, Cartoes, Contas, contaLembrada: 10, cartaoLembrado: null, Categorias)?.ContaId);
    }

    [Fact]
    public void SemDescricaoUsaOTipoEONomeDoBanco()
    {
        var compra = new DadosNotificacao(10m, TipoTransacao.Despesa, "  ", "Banco Exemplo", Recebida, "1234", "Compra de R$ 10,00 no crédito");
        Assert.Equal("Compra no cartão - Banco Exemplo", MontadorLancamento.Montar(compra, Cartoes, Contas, null, null, Categorias)?.Descricao);

        var pix = new DadosNotificacao(150m, TipoTransacao.Receita, "", "Next", Recebida, null, "next — Você recebeu uma transação Pix de R$ 150,00.");
        Assert.Equal("Pix recebido - Next", MontadorLancamento.Descricao(pix));
    }
}
