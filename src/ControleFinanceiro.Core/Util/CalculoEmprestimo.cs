namespace ControleFinanceiro.Core.Util;

/// <summary>Contas de empréstimo parcelado (parcelas iguais, sistema Price).</summary>
public static class CalculoEmprestimo
{
    /// <summary>
    /// Taxa de juros mensal implícita: a taxa <c>i</c> em que <c>valor = parcela × (1 − (1 + i)^−n) / i</c>.
    /// Nula quando não há juros (o total das parcelas não passa do valor emprestado) ou os dados não fazem sentido.
    /// </summary>
    public static double? TaxaMensal(decimal valorEmprestado, decimal valorParcela, int parcelas)
    {
        if (valorEmprestado <= 0 || valorParcela <= 0 || parcelas < 1 || valorParcela * parcelas <= valorEmprestado) return null;

        var pv = (double)valorEmprestado;
        var pmt = (double)valorParcela;
        if (parcelas == 1) return pmt / pv - 1;

        double ValorPresente(double i) => pmt * (1 - Math.Pow(1 + i, -parcelas)) / i;

        // O valor presente cai conforme a taxa sobe: busca binária entre 0% e 100% ao mês.
        double baixo = 1e-9, alto = 1.0;
        if (ValorPresente(alto) > pv) return null;
        for (var passo = 0; passo < 100; passo++)
        {
            var meio = (baixo + alto) / 2;
            if (ValorPresente(meio) > pv) baixo = meio; else alto = meio;
        }

        return (baixo + alto) / 2;
    }
}
