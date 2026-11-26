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
}
