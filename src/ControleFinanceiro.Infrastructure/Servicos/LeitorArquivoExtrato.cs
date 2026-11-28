using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos.Ofx;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Infrastructure.Extratos;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>Lê um extrato em PDF (pelos layouts registrados) ou OFX, sem gravar nada.</summary>
internal sealed class LeitorArquivoExtrato(IEnumerable<ILayoutExtratoPdf> layoutsPdf)
{
    public async Task<ArquivoLido> LerAsync(string caminho, string? senha = null)
    {
        if (!File.Exists(caminho)) throw new RegraNegocioException("Arquivo não encontrado.");

        var extensao = Path.GetExtension(caminho).ToLowerInvariant();
        return extensao switch
        {
            ".pdf" => await Task.Run(() => LerPdf(caminho, senha)),
            ".ofx" => await Task.Run(() => LerOfx(caminho)),
            _ => throw new RegraNegocioException("Formato não suportado. Selecione um extrato em PDF ou OFX."),
        };
    }

    private ArquivoLido LerPdf(string caminho, string? senha)
    {
        DocumentoPdf documento;
        try
        {
            documento = LeitorPdf.Ler(caminho, senha);
        }
        catch (PdfProtegidoException)
        {
            throw; // a tela pede a senha e tenta de novo
        }
        catch (Exception ex)
        {
            throw new RegraNegocioException($"Não foi possível abrir o PDF: {ex.Message}");
        }

        var layout = layoutsPdf.FirstOrDefault(l => l.Reconhece(documento))
                     ?? throw new RegraNegocioException("O layout deste PDF não foi reconhecido. Modelos suportados: " +
                                                       string.Join(", ", layoutsPdf.Select(l => l.Nome)) + ".");

        var extrato = layout.Interpretar(documento);
        return new ArquivoLido(extrato, FormatoImportacao.Pdf, layout.Nome, extrato.Validar());
    }

    private static ArquivoLido LerOfx(string caminho)
    {
        var extrato = OfxParser.Ler(File.ReadAllBytes(caminho));
        return new ArquivoLido(extrato, FormatoImportacao.Ofx, "OFX", extrato.Validar());
    }
}
