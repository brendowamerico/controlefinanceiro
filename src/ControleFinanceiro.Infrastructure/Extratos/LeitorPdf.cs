using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Extratos.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace ControleFinanceiro.Infrastructure.Extratos;

/// <summary>Converte um PDF (via PdfPig) no modelo neutro <see cref="DocumentoPdf"/>.</summary>
public static class LeitorPdf
{
    /// <param name="senha">Senha do PDF protegido (ex.: fatura de cartão); sem ela, um PDF protegido gera <see cref="PdfProtegidoException"/>.</param>
    public static DocumentoPdf Ler(Stream stream, string? senha = null)
    {
        PdfDocument pdf;
        try
        {
            pdf = PdfDocument.Open(stream, string.IsNullOrEmpty(senha) ? new ParsingOptions() : new ParsingOptions { Password = senha });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new PdfProtegidoException(senhaInformada: !string.IsNullOrEmpty(senha));
        }

        using (pdf)
        {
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
    }

    public static DocumentoPdf Ler(string caminho, string? senha = null)
    {
        using var stream = File.OpenRead(caminho);
        return Ler(stream, senha);
    }
}
