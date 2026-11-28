using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Infrastructure.Extratos;
using Xunit.Abstractions;

namespace ControleFinanceiro.Tests;

/// <summary>
/// Valida o leitor contra um extrato real, informado pela variável de ambiente
/// CF_EXTRATO_PDF. Os dados pessoais não ficam no repositório; sem a variável o teste é ignorado.
/// </summary>
public class ExtratoRealTests(ITestOutputHelper output)
{
    [Fact]
    public void ExtratoNextReal_EhLidoSemInconsistencias()
    {
        var caminho = Environment.GetEnvironmentVariable("CF_EXTRATO_PDF");
        if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
        {
            output.WriteLine("CF_EXTRATO_PDF não definido — teste ignorado.");
            return;
        }

        var documento = LeitorPdf.Ler(caminho);
        var layout = new LayoutBradescoNextPdf();

        Assert.True(layout.Reconhece(documento));
        var extrato = layout.Interpretar(documento);

        output.WriteLine($"{extrato.Banco} | Ag {extrato.Agencia} | Cc {extrato.NumeroConta} | {extrato.PeriodoInicio} a {extrato.PeriodoFim}");
        output.WriteLine($"Saldo anterior {extrato.SaldoAnterior} | final {extrato.SaldoFinal} | {extrato.Lancamentos.Count} lançamentos");
        foreach (var l in extrato.Lancamentos)
            output.WriteLine($"{l.Data:dd/MM} | {l.Documento,-8} | {l.Valor,10} | {l.Saldo,10} | {l.Descricao}");

        var problemas = extrato.Validar();
        foreach (var p in problemas) output.WriteLine("PROBLEMA: " + p);
        Assert.Empty(problemas);
    }

    /// <summary>Fatura de cartão real em PDF (CF_FATURA_PDF), lida pela leitura genérica: a soma deve bater com o total.</summary>
    [Fact]
    public void FaturaCartaoReal_EhLidaEConfereComOTotal()
    {
        var caminho = Environment.GetEnvironmentVariable("CF_FATURA_PDF");
        if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
        {
            output.WriteLine("CF_FATURA_PDF não definido — teste ignorado.");
            return;
        }

        var documento = LeitorPdf.Ler(caminho);
        var layout = new LayoutFaturaCartaoPdf();

        Assert.True(layout.Reconhece(documento));
        var fatura = layout.Interpretar(documento);

        output.WriteLine($"{fatura.Banco} | final {fatura.FinalCartao} | vencimento {fatura.Vencimento:dd/MM/yyyy} | total {fatura.TotalFatura}");
        output.WriteLine($"Compras {fatura.TotalCompras} | estornos {fatura.TotalEstornos} | pagamentos {fatura.TotalPagamentos} | {fatura.Lancamentos.Count} lançamentos");
        foreach (var l in fatura.Lancamentos)
            output.WriteLine($"{l.Data:dd/MM/yyyy} | {l.Valor,10} | {(l.Parcela is null ? "" : $"{l.Parcela}/{l.TotalParcelas}"),-5} | {(l.EhPagamentoFatura ? "PAGTO" : ""),-5} | {l.Descricao}");

        var problemas = fatura.Validar();
        foreach (var p in problemas) output.WriteLine("PROBLEMA: " + p);
        Assert.NotEmpty(fatura.Lancamentos);
        Assert.Empty(problemas);
    }
}
