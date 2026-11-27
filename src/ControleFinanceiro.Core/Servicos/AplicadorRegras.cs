using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Servicos;

/// <summary>
/// Encontra a regra automática que vale para um lançamento: a descrição normalizada precisa conter o texto da regra
/// (e o tipo bater, quando a regra é só de receitas ou só de despesas). Vence o texto mais longo, o mais específico.
/// </summary>
public sealed class AplicadorRegras
{
    private readonly IReadOnlyList<(Regra Regra, string Texto)> _regras;

    public AplicadorRegras(IEnumerable<Regra> regras)
    {
        _regras = regras
            .Where(r => r.Ativa)
            .Select(r => (Regra: r, Texto: Texto.Normalizar(r.Texto)))
            .Where(r => r.Texto.Length >= 2)
            .OrderByDescending(r => r.Texto.Length)
            .ThenBy(r => r.Regra.Id)
            .ToList();
    }

    public bool Vazio => _regras.Count == 0;

    public Regra? Encontrar(string? descricao, TipoTransacao tipo)
    {
        var texto = Texto.Normalizar(descricao ?? string.Empty);
        if (texto.Length == 0) return null;
        return _regras.FirstOrDefault(r => (r.Regra.Tipo is null || r.Regra.Tipo == tipo) && texto.Contains(r.Texto, StringComparison.Ordinal)).Regra;
    }
}
