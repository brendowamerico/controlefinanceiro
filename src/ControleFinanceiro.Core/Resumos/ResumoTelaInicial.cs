using System.Globalization;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Core.Resumos;

/// <summary>O que o widget da tela inicial do celular mostra: saldo e o que vence nos próximos dias.</summary>
/// <param name="Saldo">"R$ 1.234,56" (ou "••••" com o bloqueio ligado).</param>
/// <param name="Vencimentos">"3 contas a vencer em 7 dias · R$ 850,00" (ou "Nada a vencer nos próximos 7 dias").</param>
/// <param name="Proximo">"Hoje: Energia R$ 230,45" — a mais urgente (atrasadas primeiro); vazia se não houver.</param>
public sealed record ResumoTelaInicial(string Saldo, string Vencimentos, string Proximo, bool Atrasada)
{
    public const int Dias = 7;
    private static readonly CultureInfo Br = new("pt-BR");

    public static ResumoTelaInicial Montar(decimal saldo, IReadOnlyList<ContaAVencer> aVencer, DateOnly hoje, bool esconderValores)
    {
        string Dinheiro(decimal valor) => esconderValores ? "R$ ••••" : valor.ToString("C", Br);

        // Só o que sai (contas e faturas); recebimentos previstos não são "a vencer".
        var pagar = aVencer.Where(c => !c.EhReceita).OrderBy(c => c.Vencimento).ToList();
        if (pagar.Count == 0)
            return new ResumoTelaInicial(Dinheiro(saldo), $"Nada a vencer nos próximos {Dias} dias", string.Empty, false);

        var total = pagar.Sum(c => Math.Abs(c.Valor));
        var atrasadas = pagar.Count(c => c.Vencimento < hoje);
        var contagem = pagar.Count == 1 ? "1 conta" : $"{pagar.Count} contas";
        var vencimentos = atrasadas > 0
            ? $"{contagem} a pagar ({atrasadas} atrasada{(atrasadas > 1 ? "s" : string.Empty)}) · {Dinheiro(total)}"
            : $"{contagem} a vencer em {Dias} dias · {Dinheiro(total)}";

        var primeira = pagar[0];
        var quando = primeira.DiasParaVencer(hoje) switch
        {
            < 0 => "Atrasada",
            0 => "Hoje",
            1 => "Amanhã",
            _ => primeira.Vencimento.ToString("dd/MM", Br),
        };
        var proximo = $"{quando}: {primeira.Descricao} {Dinheiro(Math.Abs(primeira.Valor))}";
        return new ResumoTelaInicial(Dinheiro(saldo), vencimentos, proximo, primeira.Vencimento < hoje);
    }
}
