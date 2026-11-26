using System.Text;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos.Ofx;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Core.Servicos;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Tests;

public class ValorMonetarioTests
{
    [Theory]
    [InlineData("R$ 1.256,50", 1256.50)]
    [InlineData("R$ -16,00", -16.00)]
    [InlineData("R$ 2744,94", 2744.94)]
    [InlineData("-143.95", -143.95)]
    [InlineData("R$ -5.420,45", -5420.45)]
    public void LeValoresNoFormatoBrasileiro(string texto, decimal esperado)
    {
        Assert.True(ValorMonetario.TryParse(texto, out var valor));
        Assert.Equal(esperado, valor);
    }

    [Theory]
    [InlineData("Página 2 de 6")]
    [InlineData("Data: 01/02/2026 - 10h43")]
    [InlineData("")]
    public void IgnoraTextosSemValor(string texto) => Assert.False(ValorMonetario.TryParse(texto, out _));
}

public class LayoutBradescoNextPdfTests
{
    // Colunas do layout real (em pontos): Data 36 | Histórico 106 | Docto. 294 | Crédito 366 | Débito 434 | Saldo 504
    private static readonly List<PalavraPdf> Cabecalho =
    [
        P("Data", 36, 210), P("Histórico", 106, 210), P("Docto.", 294, 210),
        P("Crédito", 366, 210), P("(R$)", 395, 210), P("Débito", 434, 210), P("(R$)", 460, 210),
        P("Saldo", 504, 210), P("(R$)", 528, 210),
    ];

    private static PalavraPdf P(string texto, double x, double y) => new(texto, x, y, texto.Length * 4);

    private static IEnumerable<PalavraPdf> Linha(double y, double x, string texto)
    {
        foreach (var parte in texto.Split(' '))
        {
            yield return P(parte, x, y);
            x += parte.Length * 5 + 3;
        }
    }

    private static DocumentoPdf Documento()
    {
        var pagina1 = new List<PalavraPdf>();
        pagina1.AddRange(Linha(60, 400, "Extrato de Conta Corrente"));
        pagina1.AddRange(Linha(130, 240, "Banco de origem: next (237 - Banco Bradesco S.A.)"));
        pagina1.AddRange(Linha(145, 240, "Extrato de: Agência: 1234 | Conta: 123456-7 | Tipo: Conta Corrente"));
        pagina1.AddRange(Linha(175, 240, "Movimentação entre: 01/01/2026 e 31/01/2026"));
        pagina1.AddRange(Cabecalho);
        pagina1.AddRange(Linha(225, 36, "31/12/2025"));
        pagina1.AddRange(Linha(225, 106, "Saldo Anterior"));
        pagina1.AddRange(Linha(225, 504, "R$ 472,38"));
        // Lançamento em duas linhas: valores centralizados entre as linhas de histórico
        pagina1.AddRange(Linha(240, 106, "3212-PIX RECEBIDO"));
        pagina1.AddRange(Linha(247.5, 36, "02/01/2026"));
        pagina1.AddRange(Linha(247.5, 294, "706129"));
        pagina1.AddRange(Linha(247.5, 366, "R$ 150,00"));
        pagina1.AddRange(Linha(247.5, 504, "R$ 622,38"));
        pagina1.AddRange(Linha(255, 106, "REM: MARIA EXEMPLO 02/01"));
        // Lançamento quebrado pela página: só a primeira linha fica na página 1
        pagina1.AddRange(Linha(780, 106, "901-COMPRA CARTAO VISA"));

        var pagina2 = new List<PalavraPdf>();
        pagina2.AddRange(Linha(48, 448, "Extrato de Conta Corrente"));
        pagina2.AddRange(Linha(72, 520, "Página 2 de 2"));
        pagina2.AddRange(Linha(123.5, 106, "MP*DIEYME"));
        pagina2.AddRange(Linha(123.5, 294, "25836"));
        pagina2.AddRange(Linha(123.5, 434, "R$ -30,05"));
        pagina2.AddRange(Linha(123.5, 504, "R$ 592,33"));
        // Primeira linha de página com valores na mesma altura e complemento abaixo
        pagina2.AddRange(Linha(139, 106, "901-COMPRA CARTAO VISA"));
        pagina2.AddRange(Linha(139, 294, "531733"));
        pagina2.AddRange(Linha(139, 434, "R$ -58,23"));
        pagina2.AddRange(Linha(139, 504, "R$ 534,10"));
        pagina2.AddRange(Linha(154, 106, "COMERCIAL VITORIA"));
        pagina2.AddRange(Linha(170, 106, "Saldo do Dia"));
        pagina2.AddRange(Linha(170, 504, "R$ 534,10"));
        pagina2.AddRange(Linha(200, 106, "Total"));
        pagina2.AddRange(Linha(200, 366, "R$ 150,00"));
        pagina2.AddRange(Linha(200, 434, "R$ -88,28"));
        pagina2.AddRange(Linha(200, 504, "R$ 534,10"));
        pagina2.AddRange(Linha(230, 200, "Os dados acima têm como base 01/02/2026"));

        return new DocumentoPdf([new PaginaPdf(1, 595, 842, pagina1), new PaginaPdf(2, 595, 842, pagina2)]);
    }

    [Fact]
    public void ReconheceEInterpretaOExtrato()
    {
        var layout = new LayoutBradescoNextPdf();
        var documento = Documento();

        Assert.True(layout.Reconhece(documento));
        var extrato = layout.Interpretar(documento);

        Assert.Equal("1234", extrato.Agencia);
        Assert.Equal("123456-7", extrato.NumeroConta);
        Assert.Equal(new DateOnly(2026, 1, 1), extrato.PeriodoInicio);
        Assert.Equal(new DateOnly(2026, 1, 31), extrato.PeriodoFim);
        Assert.Equal(472.38m, extrato.SaldoAnterior);
        Assert.Equal(534.10m, extrato.SaldoFinal);
        Assert.Empty(extrato.Validar());

        Assert.Collection(extrato.Lancamentos,
            l =>
            {
                Assert.Equal(new DateOnly(2026, 1, 2), l.Data);
                Assert.Equal("MARIA EXEMPLO", l.Descricao);
                Assert.Equal("PIX RECEBIDO", l.Historico);
                Assert.Equal("706129", l.Documento);
                Assert.Equal(150m, l.Valor);
            },
            l =>
            {
                Assert.Equal("MP*DIEYME", l.Descricao);
                Assert.Contains("COMPRA CARTAO VISA", l.TextoCategorizacao);
                Assert.Equal(-30.05m, l.Valor);
            },
            l =>
            {
                Assert.Equal("COMERCIAL VITORIA", l.Descricao);
                Assert.Equal(-58.23m, l.Valor);
            });
    }

    [Fact]
    public void NaoReconheceOutrosDocumentos()
    {
        var documento = new DocumentoPdf([new PaginaPdf(1, 595, 842, Linha(100, 50, "Fatura do cartão de crédito").ToList())]);
        Assert.False(new LayoutBradescoNextPdf().Reconhece(documento));
    }
}

public class OfxParserTests
{
    private const string OfxSgml = """
        OFXHEADER:100
        DATA:OFXSGML
        CHARSET:1252

        <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS>
        <BANKACCTFROM><BANKID>0260<BRANCHID>0001<ACCTID>12345-6</BANKACCTFROM>
        <BANKTRANLIST><DTSTART>20260101<DTEND>20260131
        <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20260105120000[-3:BRT]<TRNAMT>1500.00<FITID>A1<MEMO>Salário empresa</STMTTRN>
        <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260110<TRNAMT>-89,90<FITID>A2<NAME>NETFLIX<MEMO>Compra no débito</STMTTRN>
        </BANKTRANLIST>
        <LEDGERBAL><BALAMT>2410.10<DTASOF>20260131</LEDGERBAL>
        </STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    [Fact]
    public void LeArquivoSgmlComValoresESaldo()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var extrato = OfxParser.Ler(Encoding.GetEncoding(1252).GetBytes(OfxSgml));

        Assert.Equal("0001", extrato.Agencia);
        Assert.Equal("12345-6", extrato.NumeroConta);
        Assert.Equal(2, extrato.Lancamentos.Count);
        Assert.Equal("Salário empresa", extrato.Lancamentos[0].Historico);
        Assert.Equal(1500m, extrato.Lancamentos[0].Valor);
        Assert.Equal(-89.90m, extrato.Lancamentos[1].Valor);
        Assert.Equal("NETFLIX", extrato.Lancamentos[1].Complemento);
        Assert.Equal(2410.10m, extrato.SaldoFinal);
        Assert.Equal(1000m, extrato.SaldoAnterior);
        Assert.Empty(extrato.Validar());
    }

    [Fact]
    public void ChavesDiferemPorIdentificadorDeOrigem()
    {
        var extrato = OfxParser.Ler(OfxSgml);
        Assert.NotEqual(extrato.Lancamentos[0].GerarChave(), extrato.Lancamentos[1].GerarChave());
    }
}

public class CategorizadorTests
{
    private static readonly Categoria[] Categorias =
    [
        new()
        {
            Id = 1, Nome = "Mercado", Tipo = TipoTransacao.Despesa, PalavrasChave = "SUPERMERCADO; MERCADO",
            Subcategorias =
            [
                new Subcategoria { Id = 10, CategoriaId = 1, Nome = "Padaria", PalavrasChave = "PANIFICADORA" },
                new Subcategoria { Id = 11, CategoriaId = 1, Nome = "Supermercado", PalavrasChave = "SUPERMERCADO" },
            ],
        },
        new() { Id = 2, Nome = "Transferências", Tipo = TipoTransacao.Despesa, PalavrasChave = "PIX ENVIADO" },
        new() { Id = 3, Nome = "Aluguel", Tipo = TipoTransacao.Despesa, PalavrasChave = "PIX ENVIADO - FULANA" },
        new() { Id = 4, Nome = "Transf. recebidas", Tipo = TipoTransacao.Receita, PalavrasChave = "PIX RECEBIDO" },
    ];

    [Theory]
    [InlineData("COMPRA CARTAO VISA - OFERTAO SUPERMERCADO", TipoTransacao.Despesa, 1)]
    [InlineData("PIX ENVIADO - Beltrana", TipoTransacao.Despesa, 2)]
    [InlineData("PIX ENVIADO - FULANA DE TAL", TipoTransacao.Despesa, 3)] // termo mais específico vence
    [InlineData("PIX RECEBIDO - Empresa", TipoTransacao.Receita, 4)]
    [InlineData("PIX RECEBIDO - Empresa", TipoTransacao.Despesa, null)] // respeita o tipo
    [InlineData("Supermercádo acentuado", TipoTransacao.Despesa, 1)]
    public void SugereCategoria(string descricao, TipoTransacao tipo, int? esperado) =>
        Assert.Equal(esperado, new Categorizador(Categorias).Sugerir(descricao, tipo)?.CategoriaId);

    [Theory]
    [InlineData("COMPRA CARTAO VISA - PANIFICADORA FARTURA", 1, 10)]  // só a subcategoria tem o termo
    [InlineData("COMPRA CARTAO VISA - OFERTAO SUPERMERCADO", 1, 11)] // empate de tamanho: subcategoria vence
    [InlineData("COMPRA CARTAO VISA - MERCADO JOSIAS", 1, null)]      // só a categoria tem o termo
    public void SugereSubcategoria(string descricao, int categoria, int? subcategoria)
    {
        var sugestao = new Categorizador(Categorias).Sugerir(descricao, TipoTransacao.Despesa);
        Assert.Equal(new SugestaoCategoria(categoria, subcategoria), sugestao);
    }

    [Fact]
    public void AdicionarTermoNaoDuplica()
    {
        var resultado = Categorizador.AdicionarTermo("SUPERMERCADO; MERCADO", "mercado");
        Assert.Equal("SUPERMERCADO; MERCADO", resultado);
        Assert.Equal("SUPERMERCADO; MERCADO; PADARIA CENTRAL", Categorizador.AdicionarTermo(resultado, "Padaria Central"));
    }
}

public class CartaoCreditoTests
{
    [Theory]
    [InlineData(5, 2026, 1, 10, 2026, 1)]  // antes do fechamento: fatura do mês
    [InlineData(10, 2026, 1, 10, 2026, 2)] // no dia do fechamento: próxima fatura
    [InlineData(25, 2026, 12, 10, 2027, 1)] // virada de ano
    public void CalculaMesDaFatura(int dia, int ano, int mes, int fechamento, int anoFatura, int mesFatura)
    {
        var cartao = new CartaoCredito { DiaFechamento = fechamento };
        Assert.Equal(new DateOnly(anoFatura, mesFatura, 1), cartao.CalcularMesFatura(new DateOnly(ano, mes, dia)));
    }

    [Fact]
    public void VencimentoRespeitaFimDoMes()
    {
        var cartao = new CartaoCredito { DiaVencimento = 31 };
        Assert.Equal(new DateOnly(2026, 2, 28), cartao.CalcularVencimento(new DateOnly(2026, 2, 1)));
    }
}
