using ControleFinanceiro.Core.Extratos.Pdf;
using UglyToad.PdfPig;

namespace ControleFinanceiro.Infrastructure.Extratos;

/// <summary>Converte um PDF (via PdfPig) no modelo neutro <see cref="DocumentoPdf"/>.</summary>
public static class LeitorPdf
{
    public static DocumentoPdf Ler(Stream stream)
    {
        using var pdf = PdfDocument.Open(stream);
        var paginas = new List<PaginaPdf>();

        foreach (var pagina in pdf.GetPages())
        {
            var palavras = pagina.GetWords()
                .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .Select(w => new PalavraPdf(
                    w.Text,
                    w.BoundingBox.Left,
                    pagina.Height - w.BoundingBox.Bottom, // converte para Y de cima para baixo
                    w.BoundingBox.Width))
                .ToList();

            paginas.Add(new PaginaPdf(pagina.Number, pagina.Width, pagina.Height, palavras));
        }

        return new DocumentoPdf(paginas);
    }

    public static DocumentoPdf Ler(string caminho)
    {
        using var stream = File.OpenRead(caminho);
        return Ler(stream);
    }
}
