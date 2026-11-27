using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.Core.Servicos;

/// <summary>Categoria (e, quando houver, subcategoria) sugerida para um lançamento.</summary>
public sealed record SugestaoCategoria(int CategoriaId, int? SubcategoriaId);

/// <summary>
/// Sugere a categoria/subcategoria de um lançamento a partir das palavras-chave cadastradas.
/// Quando mais de um termo combina, vence o mais longo (mais específico); em caso de empate,
/// o termo de subcategoria tem prioridade sobre o da categoria.
/// </summary>
public sealed class Categorizador
{
    private sealed record Termo(int CategoriaId, int? SubcategoriaId, TipoTransacao Tipo, string Texto);

    private readonly IReadOnlyList<Termo> _termos;

    /// <param name="categorias">Categorias com <see cref="Categoria.Subcategorias"/> carregadas.</param>
    public Categorizador(IEnumerable<Categoria> categorias)
    {
        _termos = categorias
            .SelectMany(c => SepararTermos(c.PalavrasChave).Select(t => new Termo(c.Id, null, c.Tipo, t))
                .Concat(c.Subcategorias.SelectMany(s => SepararTermos(s.PalavrasChave).Select(t => new Termo(c.Id, s.Id, c.Tipo, t)))))
            .OrderByDescending(t => t.Texto.Length)
            .ThenByDescending(t => t.SubcategoriaId.HasValue)
            .ToList();
    }

    public SugestaoCategoria? Sugerir(string descricao, TipoTransacao tipo)
    {
        var texto = Texto.Normalizar(descricao);
        if (texto.Length == 0) return null;

        var termo = _termos.FirstOrDefault(t => t.Tipo == tipo && texto.Contains(t.Texto, StringComparison.Ordinal));
        return termo is null ? null : new SugestaoCategoria(termo.CategoriaId, termo.SubcategoriaId);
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

    /// <summary>Remove um termo das palavras-chave (se existir). Retorna a nova lista.</summary>
    public static string RemoverTermo(string? palavrasChave, string termo)
    {
        var normalizado = Texto.Normalizar(termo);
        return string.Join("; ", SepararTermos(palavrasChave).Where(t => t != normalizado));
    }

    /// <summary>Indica se o termo (normalizado) já está nas palavras-chave.</summary>
    public static bool ContemTermo(string? palavrasChave, string termo) =>
        SepararTermos(palavrasChave).Contains(Texto.Normalizar(termo));
}
