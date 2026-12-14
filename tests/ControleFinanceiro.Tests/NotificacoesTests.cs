using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Notificacoes;

namespace ControleFinanceiro.Tests;

/// <summary>Notificações de bancos no formato em que costumam chegar (textos de exemplo, não de um banco específico).</summary>
public sealed class NotificacoesTests
{
    [Theory]
    // Cartão de crédito
    [InlineData("Compra aprovada", "Compra de R$ 25,90 APROVADA em PADARIA SAO JOSE para o cartão com final 1234.",
        "25.90", "Despesa", "PADARIA SAO JOSE", "1234")]
    [InlineData("Itaú", "Compra aprovada no cartão final 5678 de R$ 89,90 em 30/11 às 12:34 no estabelecimento SUPERMERCADO BOM PRECO. Limite disponível R$ 2.345,00",
        "89.90", "Despesa", "SUPERMERCADO BOM PRECO", "5678")]
    [InlineData("Compra no crédito", "Você fez uma compra de R$ 1.299,00 em MAGAZINE ONLINE no cartão final 4321 💳",
        "1299.00", "Despesa", "MAGAZINE ONLINE", "4321")]
    // Débito
    [InlineData("Compra no débito aprovada", "R$ 15,00 - MERCADINHO DO ZE", "15.00", "Despesa", "MERCADINHO DO ZE", null)]
    [InlineData(null, "Compra no débito de R$ 7,50 realizada em CAFE CENTRAL.", "7.50", "Despesa", "CAFE CENTRAL", null)]
    // Pix e transferências
    [InlineData("Pix recebido", "Você recebeu um Pix de R$ 150,00 de MARIA SILVA.", "150.00", "Receita", "MARIA SILVA", null)]
    [InlineData("Pix enviado", "Pix de R$ 1.234,56 enviado para JOAO PEREIRA", "1234.56", "Despesa", "JOAO PEREIRA", null)]
    [InlineData("Transferência recebida", "Você recebeu uma transferência de R$ 300,00 de EMPRESA XYZ LTDA", "300.00", "Receita", "EMPRESA XYZ LTDA", null)]
    [InlineData("Pagamento realizado", "Pagamento de boleto de R$ 230,45 para ENERGIA ELETRICA SA foi realizado.", "230.45", "Despesa", "ENERGIA ELETRICA SA", null)]
    // Estorno
    [InlineData("Estorno", "Estorno de R$ 50,00 da compra em LOJA ABC no cartão final 1234", "50.00", "Receita", "LOJA ABC", "1234")]
    // Next ("Você fez uma compra de R$ ... no ...")
    [InlineData(null, "Você fez uma compra de R$ 25,90 no débito em PADARIA SAO JOSE.", "25.90", "Despesa", "PADARIA SAO JOSE", null)]
    [InlineData("next", "Você fez uma compra de R$ 25,90 no crédito em PADARIA SAO JOSE.", "25.90", "Despesa", "PADARIA SAO JOSE", null)]
    [InlineData(null, "Você fez uma compra de R$ 25,90 no Débito Next em MERCADO X", "25.90", "Despesa", "MERCADO X", null)]
    [InlineData(null, "Você fez uma compra de R$ 25,90 no PADARIA SAO JOSE com seu cartão de débito.", "25.90", "Despesa", "PADARIA SAO JOSE", null)]
    // Next: Pix recebido sem o nome de quem mandou (a descrição fica para o resumo)
    [InlineData("next", "Você recebeu uma transação Pix de R$ 150,00.", "150.00", "Receita", "", null)]
    // Next: Pix e transferência feitos pela pessoa, sem dizer para quem
    [InlineData("Next", "Você fez uma transação Pix de R$ 25,00.", "25.00", "Despesa", "", null)]
    [InlineData("Next", "Você fez uma transferência de R$ 25,00 para JOAO PEREIRA.", "25.00", "Despesa", "JOAO PEREIRA", null)]
    [InlineData("Banco", "Você realizou um Pix de R$ 25,00 para JOAO PEREIRA.", "25.00", "Despesa", "JOAO PEREIRA", null)]
    public void EntendeMovimentacoes(string? titulo, string texto, string valor, string tipo, string descricao, string? final)
    {
        var lida = LeitorNotificacaoBancaria.Ler(titulo, texto);
        Assert.NotNull(lida);
        Assert.Equal(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture), lida.Valor);
        Assert.Equal(Enum.Parse<TipoTransacao>(tipo), lida.Tipo);
        Assert.Equal(descricao, lida.Descricao);
        Assert.Equal(final, lida.FinalCartao);
    }

    [Theory]
    [InlineData("Código de segurança", "Seu código de verificação é 123456. Não compartilhe.")]
    [InlineData("Fatura", "Sua fatura fechou no valor de R$ 1.500,00. Vencimento em 10/12.")]
    [InlineData("Oferta", "Você tem um empréstimo pré-aprovado de R$ 10.000,00. Simule agora!")]
    [InlineData("Limite", "Seu limite disponível é de R$ 2.000,00")]
    [InlineData("Mensagem", "Oi! Tudo certo para amanhã?")]
    [InlineData("Compra não autorizada", "Compra de R$ 99,00 em LOJA X foi recusada por saldo insuficiente.")]
    [InlineData("Pix agendado", "Pix de R$ 80,00 agendado para 05/12 para ANA.")]
    public void IgnoraOQueNaoEMovimentacao(string titulo, string texto) => Assert.Null(LeitorNotificacaoBancaria.Ler(titulo, texto));

    [Theory]
    [InlineData("next — Você recebeu uma transação Pix de R$ 150,00.", "Receita", "Pix recebido")]
    [InlineData("Pix de R$ 50,00 enviado", "Despesa", "Pix enviado")]
    [InlineData("Next — Você fez uma transação Pix de R$ 25,00.", "Despesa", "Pix enviado")]
    [InlineData("Você fez uma compra de R$ 25,90 no crédito.", "Despesa", "Compra no cartão")]
    [InlineData("Compra aprovada no débito de R$ 10,00", "Despesa", "Compra no débito")]
    [InlineData("Estorno de R$ 50,00", "Receita", "Estorno")]
    [InlineData("Você recebeu uma TED de R$ 300,00", "Receita", "Transferência recebida")]
    [InlineData("Saque de R$ 100,00 realizado", "Despesa", "Saque")]
    [InlineData("Pagamento de R$ 80,00 realizado", "Despesa", "Pagamento")]
    public void ResumoQuandoNaoHaNome(string texto, string tipo, string esperado) =>
        Assert.Equal(esperado, LeitorNotificacaoBancaria.Resumo(texto, Enum.Parse<TipoTransacao>(tipo)));

    [Theory]
    [InlineData("br.com.bradesco.next", "br.com.bradesco.next", "Next")]
    [InlineData("br.com.bradesco.next", null, "Next")]
    [InlineData("com.nu.production", "Nubank", "Nubank")]
    [InlineData("com.exemplo.meubanco", "com.exemplo.meubanco", "Meubanco")]
    [InlineData("com.exemplo.android", "", "Exemplo")]
    public void NomeDoBancoNoLugarDoPacote(string pacote, string? nome, string esperado) =>
        Assert.Equal(esperado, NomesBancos.Amigavel(pacote, nome));

    [Fact]
    public void NormalizarMantemAsPosicoes()
    {
        const string texto = "Ação às 12h 💳 Pix";
        var normal = LeitorNotificacaoBancaria.Normalizar(texto);
        Assert.Equal(texto.Length, normal.Length);
        Assert.Equal("acao as 12h 💳 pix", normal);
    }
}
