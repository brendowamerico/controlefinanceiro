using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Resumos;

namespace ControleFinanceiro.Tests;

public sealed class ResumoTelaInicialTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 2);

    [Fact]
    public void SemNadaAVencerMostraSoOSaldo()
    {
        var resumo = ResumoTelaInicial.Montar(1234.56m, [], Hoje, esconderValores: false);
        Assert.Equal("R$ 1.234,56", resumo.Saldo);
        Assert.Equal("Nada a vencer nos próximos 7 dias", resumo.Vencimentos);
        Assert.Equal(string.Empty, resumo.Proximo);
    }

    [Fact]
    public void ContaAsAVencerEAMaisUrgentePrimeiro()
    {
        IReadOnlyList<ContaAVencer> contas =
        [
            new("Internet", Hoje.AddDays(3), -120m, "Conta"),
            new("Energia", Hoje, -230.45m, "Conta"),
            new("Salário", Hoje.AddDays(1), 3000m, "Conta"), // recebimento: não entra
        ];

        var resumo = ResumoTelaInicial.Montar(500m, contas, Hoje, esconderValores: false);
        Assert.Equal("2 contas a vencer em 7 dias · R$ 350,45", resumo.Vencimentos);
        Assert.Equal("Hoje: Energia R$ 230,45", resumo.Proximo);
        Assert.False(resumo.Atrasada);
    }

    [Fact]
    public void AtrasadaApareceEmDestaque()
    {
        var resumo = ResumoTelaInicial.Montar(0m, [new("Fatura Visa", Hoje.AddDays(-2), -900m, "Cartão", CartaoId: 1)], Hoje, false);
        Assert.Equal("1 conta a pagar (1 atrasada) · R$ 900,00", resumo.Vencimentos);
        Assert.StartsWith("Atrasada: Fatura Visa", resumo.Proximo);
        Assert.True(resumo.Atrasada);
    }

    [Fact]
    public void ComBloqueioEscondeOsValores()
    {
        var resumo = ResumoTelaInicial.Montar(1234.56m, [new("Energia", Hoje.AddDays(1), -230m, "Conta")], Hoje, esconderValores: true);
        Assert.DoesNotContain("1.234", resumo.Saldo);
        Assert.DoesNotContain("230", resumo.Vencimentos + resumo.Proximo);
        Assert.Equal("Amanhã: Energia R$ ••••", resumo.Proximo);
    }
}
