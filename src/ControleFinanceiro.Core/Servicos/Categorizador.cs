using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Servicos;

/// <summary>
/// Sugere a categoria de um lançamento a partir das palavras-chave das categorias.
/// Quando mais de um termo combina, vence o mais longo (mais específico).
/// </summary>
public sealed class Categorizador
{
    private readonly IReadOnlyList<(int CategoriaId, TipoTransacao Tipo, string Termo)> _termos;

    public Categorizador(IEnumerable<Categoria> categorias)
    {
        _termos = categorias
            .SelectMany(c => SepararTermos(c.PalavrasChave).Select(t => (c.Id, c.Tipo, t)))
            .OrderByDescending(t => t.Item3.Length)
            .ToList();
    }

    public int? Sugerir(string descricao, TipoTransacao tipo)
    {
        var texto = Texto.Normalizar(descricao);
        if (texto.Length == 0) return null;

        foreach (var (categoriaId, tipoCategoria, termo) in _termos)
        {
            if (tipoCategoria == tipo && texto.Contains(termo, StringComparison.Ordinal))
                return categoriaId;
        }

        return null;
    }

    public static IEnumerable<string> SepararTermos(string? palavrasChave) =>
        (palavrasChave ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Texto.Normalizar)
            .Where(t => t.Length >= 2)
            .Distinct();

    /// <summary>Adiciona um termo às palavras-chave, sem duplicar. Retorna a nova lista.</summary>
    public static string AdicionarTermo(string? palavrasChave, string termo)
    {
        var normalizado = Texto.Normalizar(termo);
        var termos = SepararTermos(palavrasChave).ToList();
        if (normalizado.Length >= 3 && !termos.Contains(normalizado))
            termos.Add(normalizado);
        return string.Join("; ", termos);
    }
}
