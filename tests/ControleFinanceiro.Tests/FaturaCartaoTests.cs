using System.Text;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Extratos.Ofx;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Leitura de faturas de cartão (texto, OFX e PDF genérico).</summary>
public sealed class LeitorFaturaCartaoTests
{
    [Theory]
    [InlineData("LOJA EXEMPLO 03/10", "LOJA EXEMPLO", 3, 10)]
    [InlineData("LOJA EXEMPLO PARC 03/10", "LOJA EXEMPLO", 3, 10)]
    [InlineData("LOJA EXEMPLO - Parcela 3/10", "LOJA EXEMPLO", 3, 10)]
    [InlineData("LOJA EXEMPLO PARCELA 2 DE 6", "LOJA EXEMPLO", 2, 6)]
    [InlineData("LOJA EXEMPLO (1/3)", "LOJA EXEMPLO", 1, 3)]
    public void SeparaParcelaDaDescricao(string texto, string descricao, int parcela, int total)
    {
        var (limpa, p, t) = FaturaCartao.SepararParcela(texto);
        Assert.Equal(descricao, limpa);
        Assert.Equal(parcela, p);
        Assert.Equal(total, t);
    }

    [Theory]
    [InlineData("UBER 15/03")]   // parcela maior que o total: é uma data, não parcela
    [InlineData("IFOOD 1/1")]
    [InlineData("SUPERMERCADO BOM")]
    [InlineData("03/10")]        // só a parcela, sem estabelecimento
    public void NaoConfundeOutrosTextosComParcela(string texto)
    {
        var (limpa, p, t) = FaturaCartao.SepararParcela(texto);
        Assert.Equal(texto, limpa);
        Assert.Null(p);
        Assert.Null(t);
    }

    [Theory]
    [InlineData("PAGAMENTO RECEBIDO", true)]
    [InlineData("Pagto efetuado - obrigado", true)]
    [InlineData("PGTO DEBITO AUTOMATICO", true)]
    [InlineData("ESTORNO PAGAMENTO DUPLICADO", false)]
    [InlineData("SUPERMERCADO", false)]
    public void ReconhecePagamentoDaFatura(string texto, bool pagamento) => Assert.Equal(pagamento, FaturaCartao.EhPagamento(texto));

    private const string OfxCartao = """
        OFXHEADER:100
        DATA:OFXSGML
        CHARSET:1252
        <OFX>
        <CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS>
        <CURDEF>BRL
        <CCACCTFROM><ACCTID>5502********4321</CCACCTFROM>
        <BANKTRANLIST>
        <DTSTART>20260301<DTEND>20260331
        <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260305<TRNAMT>-120.00<FITID>a1<MEMO>SUPERMERCADO BOM</STMTTRN>
        <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260310<TRNAMT>-50.00<FITID>a2<MEMO>LOJA ABC - Parcela 2/5</STMTTRN>
        <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20260312<TRNAMT>10.00<FITID>a3<MEMO>Estorno LOJA XYZ</STMTTRN>
        <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20260302<TRNAMT>400.00<FITID>a4<MEMO>Pagamento recebido</STMTTRN>
        </BANKTRANLIST>
        <LEDGERBAL><BALAMT>-160.00<DTASOF>20260331</LEDGERBAL>
        </CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1>
        </OFX>
        """;

    [Fact]
    public void OfxDeCartaoViraFatura()
    {
        var fatura = OfxParser.Ler(Encoding.Latin1.GetBytes(OfxCartao));

        Assert.True(fatura.EhFaturaCartao);
        Assert.Equal("4321", fatura.FinalCartao);
        Assert.Equal(160m, fatura.TotalFatura);
        Assert.Null(fatura.SaldoFinal);
        Assert.Equal(4, fatura.Lancamentos.Count);

        var parcelada = fatura.Lancamentos.Single(l => l.Parcela is not null);
        Assert.Equal("LOJA ABC", parcelada.Descricao);
        Assert.Equal((2, 5), (parcelada.Parcela!.Value, parcelada.TotalParcelas!.Value));
        Assert.Equal(-50m, parcelada.Valor);

        var pagamento = Assert.Single(fatura.Lancamentos, l => l.EhPagamentoFatura);
        Assert.Equal(400m, pagamento.Valor);
        Assert.False(fatura.Lancamentos.Single(l => l.Descricao.StartsWith("Estorno")).EhPagamentoFatura);

        Assert.Equal(170m, fatura.TotalCompras);
        Assert.Equal(10m, fatura.TotalEstornos);
        Assert.Empty(fatura.Validar()); // 170 - 10 = 160 = total da fatura
    }

    [Fact]
    public void OfxDeCartaoComComprasPositivasTemOsSinaisInvertidos()
    {
        var invertido = OfxCartao
            .Replace("<TRNAMT>-120.00", "<TRNAMT>120.00").Replace("<TRNAMT>-50.00", "<TRNAMT>50.00")
            .Replace("<TRNAMT>10.00", "<TRNAMT>-10.00").Replace("<TRNAMT>400.00", "<TRNAMT>-400.00")
            .Replace("<BALAMT>-160.00", "<BALAMT>160.00");
        var fatura = OfxParser.Ler(Encoding.Latin1.GetBytes(invertido));

        Assert.Equal(-120m, fatura.Lancamentos.Single(l => l.Descricao == "SUPERMERCADO BOM").Valor);
        Assert.Equal(10m, fatura.Lancamentos.Single(l => l.Descricao.StartsWith("Estorno")).Valor);
        Assert.True(Assert.Single(fatura.Lancamentos, l => l.EhPagamentoFatura).Valor > 0);
        Assert.Equal(160m, fatura.TotalFatura);
        Assert.Empty(fatura.Validar());
    }

    [Fact]
    public void OfxDeContaContinuaSendoExtrato()
    {
        var conta = OfxParser.Ler(Encoding.Latin1.GetBytes("""
            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKACCTFROM><BANKID>237<BRANCHID>1234<ACCTID>99999</BANKACCTFROM>
            <BANKTRANLIST><STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260305<TRNAMT>-12.00<FITID>x<MEMO>PADARIA</STMTTRN></BANKTRANLIST>
            <LEDGERBAL><BALAMT>88.00</LEDGERBAL></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """));

        Assert.False(conta.EhFaturaCartao);
        Assert.Equal(88m, conta.SaldoFinal);
        Assert.Null(conta.TotalFatura);
    }

    /// <summary>Monta um PDF de teste: cada texto é uma linha, com as palavras em sequência.</summary>
    private static DocumentoPdf Pdf(params string[] linhas)
    {
        var palavras = new List<PalavraPdf>();
        for (var i = 0; i < linhas.Length; i++)
        {
            var x = 40.0;
            foreach (var palavra in linhas[i].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                palavras.Add(new PalavraPdf(palavra, x, 60 + i * 14, palavra.Length * 5));
                x += palavra.Length * 5 + 4;
            }
        }

        return new DocumentoPdf([new PaginaPdf(1, 595, 842, palavras)]);
    }

    private static readonly DocumentoPdf FaturaPdf = Pdf(
        "Banco Exemplo - Fatura do cartão de crédito",
        "Cartão Mastercard final 4321",
        "Vencimento: 10/04/2026",
        "Total da fatura R$ 300,00",
        "Limite disponível R$ 1.000,00",
        "Vencimento 10/04/2026 Total a pagar R$ 300,00",
        "Data Descrição Valor",
        "05/03 PAGAMENTO RECEBIDO -500,00",
        "15/03 SUPERMERCADO BOM 120,00",
        "20/03 POSTO SHELL 80,00 22/03 LOJA ABC 02/05 50,00",
        "25/03 ESTORNO LOJA XYZ - 10,00",
        "28/12 CURSO ONLINE 03/10 R$ 60,00",
        "18 MAR UBER TRIP 0,00");

    [Fact]
    public void PdfGenericoDeFaturaEhReconhecidoSemConfundirComExtrato()
    {
        var layout = new LayoutFaturaCartaoPdf();
        Assert.True(layout.Reconhece(FaturaPdf));
        Assert.False(layout.Reconhece(Pdf("Extrato de conta corrente", "Movimentação entre 01/03 e 31/03")));
        Assert.False(new LayoutBradescoNextPdf().Reconhece(FaturaPdf));
    }

    [Fact]
    public void PdfGenericoDeFaturaLeLancamentosParcelasCreditosEPagamento()
    {
        var fatura = new LayoutFaturaCartaoPdf().Interpretar(FaturaPdf, new DateOnly(2026, 11, 27));

        Assert.True(fatura.EhFaturaCartao);
        Assert.Equal(new DateOnly(2026, 4, 10), fatura.Vencimento);
        Assert.Equal(300m, fatura.TotalFatura);
        Assert.Equal("4321", fatura.FinalCartao);

        // Linhas de resumo ("Total a pagar") e valores zerados ficam de fora; as duas colunas são lidas.
        Assert.Equal(6, fatura.Lancamentos.Count);
        Assert.Equal(-120m, fatura.Lancamentos.Single(l => l.Descricao == "SUPERMERCADO BOM").Valor);
        Assert.Equal(-80m, fatura.Lancamentos.Single(l => l.Descricao == "POSTO SHELL").Valor);

        var loja = fatura.Lancamentos.Single(l => l.Descricao == "LOJA ABC");
        Assert.Equal((2, 5, -50m), (loja.Parcela!.Value, loja.TotalParcelas!.Value, loja.Valor));

        Assert.Equal(10m, fatura.Lancamentos.Single(l => l.Descricao == "ESTORNO LOJA XYZ").Valor);
        Assert.True(Assert.Single(fatura.Lancamentos, l => l.EhPagamentoFatura).Valor > 0);

        // Sem ano na fatura: dezembro é do ano anterior ao vencimento (abril de 2026).
        var curso = fatura.Lancamentos.Single(l => l.Descricao == "CURSO ONLINE");
        Assert.Equal(new DateOnly(2025, 12, 28), curso.Data);
        Assert.Equal((3, 10), (curso.Parcela!.Value, curso.TotalParcelas!.Value));

        Assert.Equal(new DateOnly(2026, 4, 1), fatura.SugerirMesFatura(new CartaoCredito { DiaFechamento = 3, DiaVencimento = 10 }));
        Assert.Empty(fatura.Validar()); // 310 - 10 = 300
    }

    [Fact]
    public void PdfGenericoLeCabecalhoEmColunasComValorAbaixoDoRotulo()
    {
        // Rótulos numa linha e valores na de baixo; número do cartão mascarado com pontos (como no PagBank).
        var fatura = new LayoutFaturaCartaoPdf().Interpretar(Pdf(
            "Fatura do cartão de crédito",
            "Cliente Exemplo",
            "5502.****.****.1234",
            "Vencimento Melhor dia para compras Limite do cartão",
            "15/11/2026",
            "Total da fatura",
            "R$216,40",
            "Taxa de Juros: 13,49% a.m.",
            "Data Transação Valor R$",
            "25/03/2026 LOJA PARCELADA - Parc.8/12 19,90",
            "17/10/2026 Pagamento de Fatura em 17/10 218,95",
            "18/10/2026 MERCADO EXEMPLO 196,50",
            "Total despesas / débitos R$ 216,40"), new DateOnly(2026, 11, 27));

        Assert.Equal(new DateOnly(2026, 11, 15), fatura.Vencimento);
        Assert.Equal(216.40m, fatura.TotalFatura);
        Assert.Equal("1234", fatura.FinalCartao);
        Assert.Equal(3, fatura.Lancamentos.Count);
        Assert.Equal((8, 12), (fatura.Lancamentos[0].Parcela!.Value, fatura.Lancamentos[0].TotalParcelas!.Value));
        Assert.Equal("LOJA PARCELADA", fatura.Lancamentos[0].Descricao);

        var pagamento = Assert.Single(fatura.Lancamentos, l => l.EhPagamentoFatura);
        Assert.Null(pagamento.Parcela); // "em 17/10" não é parcela
        Assert.Empty(fatura.Validar());
    }

    [Fact]
    public void PdfGenericoAvisaQuandoASomaNaoBateComOTotal()
    {
        var fatura = new LayoutFaturaCartaoPdf().Interpretar(Pdf(
            "Fatura do cartão", "Vencimento 10/04/2026", "Total da fatura R$ 999,00", "15/03 SUPERMERCADO BOM 120,00"), new DateOnly(2026, 11, 27));

        Assert.Contains(fatura.Validar(), p => p.Contains("diferem do total da fatura"));
    }

    [Fact]
    public void ComprasIguaisNoMesmoDiaTemChavesDiferentes()
    {
        var fatura = new LayoutFaturaCartaoPdf().Interpretar(Pdf(
            "Fatura do cartão", "Vencimento 10/04/2026", "15/03 CAFE 8,00", "15/03 CAFE 8,00"), new DateOnly(2026, 11, 27));

        Assert.Equal(2, fatura.Lancamentos.Count);
        Assert.NotEqual(fatura.Lancamentos[0].GerarChave(), fatura.Lancamentos[1].GerarChave());
    }
}

/// <summary>Importação da fatura no cartão: conciliação, parcelas futuras, conferência do total e desfazer.</summary>
public sealed class ImportacaoFaturaTests : IAsyncLifetime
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

    private static readonly DateOnly Abril = new(2026, 4, 1);
    private static readonly DateOnly Maio = new(2026, 5, 1);

    private static ArquivoLido Fatura(decimal? total, params (DateOnly Data, string Descricao, decimal Valor)[] lancamentos)
    {
        var fatura = new ExtratoImportado { EhFaturaCartao = true, Banco = "Banco Exemplo", FinalCartao = "4321", TotalFatura = total };
        foreach (var (data, texto, valor) in lancamentos)
        {
            var (descricao, parcela, totalParcelas) = FaturaCartao.SepararParcela(texto);
            fatura.Lancamentos.Add(new LancamentoExtrato
            {
                Data = data, Historico = descricao, Complemento = descricao, Valor = valor, TextoOriginal = texto,
                Parcela = parcela, TotalParcelas = totalParcelas,
                EhPagamentoFatura = valor > 0 && FaturaCartao.EhPagamento(texto),
            });
        }

        fatura.PeriodoInicio = fatura.Lancamentos.Min(l => l.Data);
        fatura.PeriodoFim = fatura.Lancamentos.Max(l => l.Data);
        return new ArquivoLido(fatura, FormatoImportacao.Pdf, "teste", fatura.Validar());
    }

    private async Task<CartaoCredito> CriarCartaoAsync()
    {
        var cartao = new CartaoCredito { Nome = "Cartão Exemplo", Final = "**** 4321", DiaFechamento = 3, DiaVencimento = 10 };
        await S<ICartaoService>().SalvarAsync(cartao);
        Assert.Equal("4321", cartao.Final);
        return cartao;
    }

    private async Task<List<Transacao>> TransacoesDoCartaoAsync(int cartaoId)
    {
        await using var db = await S<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking().Where(t => t.CartaoCreditoId == cartaoId).OrderBy(t => t.MesFatura).ThenBy(t => t.Id).ToListAsync();
    }

    private async Task<ResultadoAprovacao> AprovarAsync(int importacaoId, Func<ItemImportacao, bool> filtro)
    {
        var importacoes = S<IImportacaoService>();
        var itens = (await importacoes.ObterAsync(importacaoId))!.Itens.Where(filtro).ToList();
        return await importacoes.AplicarDecisoesAsync(importacaoId,
            itens.Select(i => new DecisaoItem(i.Id, AcaoItem.Aprovar, i.CategoriaId, i.Descricao, i.SubcategoriaId)).ToList());
    }

    [Fact]
    public async Task FaturaConciliaComprasLancadasCriaParcelasFuturasEConfereOTotal()
    {
        var importacoes = S<IImportacaoService>();
        var transacoes = S<ITransacaoService>();
        var cartao = await CriarCartaoAsync();
        Assert.Equal(cartao.Id, (await importacoes.LocalizarCartaoAsync(Fatura(null, (new DateOnly(2026, 3, 15), "X", -1m)).Extrato))?.Id);

        // Já lançados à mão: notebook em 3x (fev, mar, abr) e o mercado à vista, que cai em abril pelo fechamento (dia 3).
        await transacoes.SalvarAsync(new Transacao
        {
            Data = new DateOnly(2026, 2, 1), Descricao = "Notebook", Valor = 300m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id,
        }, parcelas: 3);
        await transacoes.SalvarAsync(new Transacao
        {
            Data = new DateOnly(2026, 3, 14), Descricao = "Mercado", Valor = 120m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id,
        });

        var arquivo = Fatura(330m,
            (new DateOnly(2026, 3, 5), "PAGAMENTO RECEBIDO", 500m),
            (new DateOnly(2026, 2, 1), "NOTEBOOK LOJA 03/03", -100m),
            (new DateOnly(2026, 3, 16), "SUPERMERCADO BOM", -120m),
            (new DateOnly(2026, 3, 20), "CURSO ONLINE 01/03", -60m),
            (new DateOnly(2026, 3, 22), "POSTO SHELL", -60m),
            (new DateOnly(2026, 3, 25), "ESTORNO LOJA XYZ", 10m));
        Assert.Empty(arquivo.Inconsistencias);

        var id = await importacoes.CriarImportacaoFaturaAsync(arquivo, "fatura.pdf", cartao.Id, Abril);
        var importacao = (await importacoes.ObterAsync(id))!;
        Assert.True(importacao.EhFaturaCartao);
        Assert.Equal($"{cartao.Nome} · fatura 04/2026", importacao.Destino);
        Assert.Equal("4321", importacao.NumeroConta);

        var pagamento = importacao.Itens.Single(i => i.PagamentoFatura);
        Assert.Equal(StatusItemImportacao.Ignorado, pagamento.Status);
        Assert.NotNull(importacao.Itens.Single(i => i.Descricao == "NOTEBOOK LOJA").TransacaoCorrespondenteId);   // pela parcela 3/3
        Assert.NotNull(importacao.Itens.Single(i => i.Descricao == "SUPERMERCADO BOM").TransacaoCorrespondenteId); // mesmo valor, 2 dias
        Assert.Null(importacao.Itens.Single(i => i.Descricao == "CURSO ONLINE").TransacaoCorrespondenteId);

        // Tenta aprovar tudo, inclusive o pagamento: ele continua ignorado.
        var resultado = await AprovarAsync(id, _ => true);
        Assert.Equal(2, resultado.Conciliadas);
        Assert.Equal(3, resultado.Criadas);
        Assert.True(resultado.ImportacaoConcluida);
        Assert.Equal(StatusItemImportacao.Ignorado, (await importacoes.ObterAsync(id))!.Itens.Single(i => i.PagamentoFatura).Status);

        var lancadas = await TransacoesDoCartaoAsync(cartao.Id);
        Assert.Equal(3 + 1 + 3 + 2, lancadas.Count); // notebook (3) + mercado + curso, posto, estorno + 2 parcelas futuras do curso
        Assert.DoesNotContain(lancadas, t => t.Descricao.Contains("PAGAMENTO"));

        var mercado = lancadas.Single(t => t.Descricao == "Mercado");
        Assert.Equal((SituacaoTransacao.Conciliada, new DateOnly(2026, 3, 16), Abril), (mercado.Situacao, mercado.Data, mercado.MesFatura!.Value));

        var curso = lancadas.Where(t => t.TotalParcelas == 3 && t.Descricao.StartsWith("CURSO ONLINE")).ToList();
        Assert.Equal(new[] { "CURSO ONLINE (1/3)", "CURSO ONLINE (2/3)", "CURSO ONLINE (3/3)" }, curso.Select(t => t.Descricao));
        Assert.Equal(new[] { Abril, Maio, Maio.AddMonths(1) }, curso.Select(t => t.MesFatura!.Value));
        Assert.All(curso.Skip(1), t => Assert.Null(t.ChaveImportacao));

        var estorno = lancadas.Single(t => t.Descricao == "ESTORNO LOJA XYZ");
        Assert.Equal(TipoTransacao.Receita, estorno.Tipo);

        // Total no sistema: 100 + 120 + 60 + 60 - 10 = 330 = total da fatura.
        var conferencia = await importacoes.ConferirSaldoAsync(id);
        Assert.Equal(330m, conferencia.SaldoSistema);
        Assert.True(conferencia.Confere);

        // A mesma fatura não pode ser importada duas vezes.
        await Assert.ThrowsAsync<RegraNegocioException>(() => importacoes.CriarImportacaoFaturaAsync(arquivo, "fatura.pdf", cartao.Id, Abril));

        // A fatura seguinte confirma a parcela 2/3 do curso lançada como futura, sem duplicar.
        var maio = Fatura(60m, (new DateOnly(2026, 3, 20), "CURSO ONLINE 02/03", -60m));
        var idMaio = await importacoes.CriarImportacaoFaturaAsync(maio, "fatura-maio.pdf", cartao.Id, Maio);
        var itemMaio = Assert.Single((await importacoes.ObterAsync(idMaio))!.Itens);
        Assert.Equal(curso[1].Id, itemMaio.TransacaoCorrespondenteId);
        Assert.Equal(1, (await AprovarAsync(idMaio, _ => true)).Conciliadas);
        Assert.Equal(lancadas.Count, (await TransacoesDoCartaoAsync(cartao.Id)).Count);
    }

    [Fact]
    public async Task DesfazerAprovacaoEExcluirAFaturaVoltamOsLancamentosComoEram()
    {
        var importacoes = S<IImportacaoService>();
        var cartao = await CriarCartaoAsync();
        await S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = new DateOnly(2026, 3, 14), Descricao = "Mercado", Valor = 120m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id,
        });
        var manual = Assert.Single(await TransacoesDoCartaoAsync(cartao.Id));
        Assert.Equal(SituacaoTransacao.Efetivada, manual.Situacao);

        var id = await importacoes.CriarImportacaoFaturaAsync(Fatura(null,
            (new DateOnly(2026, 3, 16), "SUPERMERCADO BOM", -120m),
            (new DateOnly(2026, 3, 20), "CURSO ONLINE 01/03", -60m)), "fatura.ofx", cartao.Id, Abril);
        await AprovarAsync(id, _ => true);
        Assert.Equal(4, (await TransacoesDoCartaoAsync(cartao.Id)).Count); // mercado + curso 1/3 + 2 futuras

        // Voltar o curso para pendente remove a compra e as parcelas futuras que ela lançou.
        var curso = (await importacoes.ObterAsync(id))!.Itens.Single(i => i.Parcela == 1);
        await importacoes.AplicarDecisoesAsync(id, [new DecisaoItem(curso.Id, AcaoItem.Reabrir, curso.CategoriaId, curso.Descricao)]);
        Assert.Equal("Mercado", Assert.Single(await TransacoesDoCartaoAsync(cartao.Id)).Descricao);

        // Excluir a importação desfazendo: o mercado volta efetivado, com a data e o mês da fatura de antes.
        await importacoes.ExcluirAsync(id, desfazerTransacoes: true);
        var restaurado = Assert.Single(await TransacoesDoCartaoAsync(cartao.Id));
        Assert.Equal((SituacaoTransacao.Efetivada, manual.Data, manual.MesFatura, (string?)null),
            (restaurado.Situacao, restaurado.Data, restaurado.MesFatura, restaurado.ChaveImportacao));
    }

    [Fact]
    public async Task CartaoCriadoAPartirDaFaturaUsaVencimentoEFinal()
    {
        var arquivo = Fatura(null, (new DateOnly(2026, 3, 16), "SUPERMERCADO BOM", -120m));
        arquivo.Extrato.Vencimento = new DateOnly(2026, 4, 15);

        var cartao = await S<IImportacaoService>().CriarCartaoDaFaturaAsync(arquivo.Extrato, "Novo cartão");
        Assert.Equal((15, 8, "4321"), (cartao.DiaVencimento, cartao.DiaFechamento, cartao.Final));
        Assert.Equal(cartao.Id, (await S<IImportacaoService>().LocalizarCartaoAsync(arquivo.Extrato))?.Id);
        Assert.Equal(Abril, arquivo.Extrato.SugerirMesFatura(cartao));
    }

    [Fact]
    public async Task CartaoSemFinalRecebeOFinalDaFaturaImportada()
    {
        var cartao = new CartaoCredito { Nome = "Sem final", DiaFechamento = 8, DiaVencimento = 15 };
        await S<ICartaoService>().SalvarAsync(cartao);
        var arquivo = Fatura(null, (new DateOnly(2026, 10, 18), "MERCADO", -64m));

        Assert.Null(await S<IImportacaoService>().LocalizarCartaoAsync(arquivo.Extrato));
        await S<IImportacaoService>().CriarImportacaoFaturaAsync(arquivo, "fatura.pdf", cartao.Id, new DateOnly(2026, 11, 1));
        Assert.Equal(cartao.Id, (await S<IImportacaoService>().LocalizarCartaoAsync(arquivo.Extrato))?.Id);
    }

    [Fact]
    public async Task FinalDoCartaoPrecisaTerQuatroDigitos()
    {
        await Assert.ThrowsAsync<RegraNegocioException>(() =>
            S<ICartaoService>().SalvarAsync(new CartaoCredito { Nome = "X", Final = "12", DiaFechamento = 1, DiaVencimento = 10 }));
    }
}
