namespace ControleFinanceiro.Core.Extratos.Pdf;

/// <summary>Palavra extraída de um PDF com sua posição (Y cresce de cima para baixo, em pontos).</summary>
public sealed record PalavraPdf(string Texto, double X, double Y, double Largura);

public sealed record PaginaPdf(int Numero, double Largura, double Altura, IReadOnlyList<PalavraPdf> Palavras);

/// <summary>Representação neutra de um PDF, desacoplada da biblioteca de leitura.</summary>
public sealed record DocumentoPdf(IReadOnlyList<PaginaPdf> Paginas)
{
    public string TextoCompleto => string.Join('\n', Paginas.SelectMany(p => LinhaPdf.Agrupar(p.Palavras)).Select(l => l.Texto));
}

/// <summary>Palavras que compartilham a mesma linha base.</summary>
public sealed class LinhaPdf
{
    public double Y { get; }
    public IReadOnlyList<PalavraPdf> Palavras { get; }
    public string Texto => string.Join(' ', Palavras.Select(p => p.Texto));

    private LinhaPdf(double y, IReadOnlyList<PalavraPdf> palavras)
    {
        Y = y;
        Palavras = palavras;
    }

    public string TextoEntre(double xInicial, double xFinal) =>
        string.Join(' ', Palavras.Where(p => p.X >= xInicial && p.X < xFinal).Select(p => p.Texto)).Trim();

    public PalavraPdf? Encontrar(string texto) =>
        Palavras.FirstOrDefault(p => p.Texto.Equals(texto, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<LinhaPdf> Agrupar(IEnumerable<PalavraPdf> palavras, double tolerancia = 2.0)
    {
        var linhas = new List<(double Y, List<PalavraPdf> Palavras)>();

        foreach (var palavra in palavras.OrderBy(p => p.Y).ThenBy(p => p.X))
        {
            if (linhas.Count > 0 && Math.Abs(linhas[^1].Y - palavra.Y) <= tolerancia)
                linhas[^1].Palavras.Add(palavra);
            else
                linhas.Add((palavra.Y, new List<PalavraPdf> { palavra }));
        }

        return linhas
            .Select(l => new LinhaPdf(l.Y, l.Palavras.OrderBy(p => p.X).ToList()))
            .ToList();
    }
}

/// <summary>
/// Interpreta o layout de extrato em PDF de um banco específico.
/// Para suportar um novo banco basta implementar esta interface e registrá-la.
/// </summary>
public interface ILayoutExtratoPdf
{
    string Nome { get; }
    bool Reconhece(DocumentoPdf documento);
    ExtratoImportado Interpretar(DocumentoPdf documento);
}
