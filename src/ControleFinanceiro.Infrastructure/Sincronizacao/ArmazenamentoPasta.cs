using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>
/// Sincronização numa pasta (normalmente dentro do Google Drive para computador). Os arquivos ficam na subpasta
/// "ControleFinanceiro-Sync" — ou na própria pasta escolhida, se ela já for essa subpasta.
/// </summary>
public sealed class ArmazenamentoPasta : IArmazenamentoSync
{
    public const string NomeSubpasta = "ControleFinanceiro-Sync";

    private readonly string _pasta;

    public ArmazenamentoPasta(string pasta)
    {
        _pasta = pasta;
        Raiz = File.Exists(Path.Combine(pasta, SincronizacaoService.ArquivoConfiguracao)) ? pasta : Path.Combine(pasta, NomeSubpasta);
    }

    /// <summary>A pasta onde ficam os arquivos da sincronização.</summary>
    public string Raiz { get; }

    private string Completo(string caminho) => Path.Combine(Raiz, caminho.Replace('/', Path.DirectorySeparatorChar));

    private void ConferirPasta()
    {
        if (!Directory.Exists(_pasta))
            throw new RegraNegocioException("A pasta da sincronização não foi encontrada. Confira se o Google Drive está aberto.");
    }

    public Task<IReadOnlyList<ArquivoSync>> ListarAsync()
    {
        ConferirPasta();
        if (!Directory.Exists(Raiz)) return Task.FromResult<IReadOnlyList<ArquivoSync>>([]);

        IReadOnlyList<ArquivoSync> arquivos = Directory.EnumerateFiles(Raiz, "*", SearchOption.AllDirectories)
            .Where(a => !a.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .Select(a => new ArquivoSync(Path.GetRelativePath(Raiz, a).Replace(Path.DirectorySeparatorChar, '/'), File.GetLastWriteTime(a)))
            .ToList();
        return Task.FromResult(arquivos);
    }

    public Task<byte[]?> LerAsync(string caminho)
    {
        var arquivo = Completo(caminho);
        return Task.FromResult(File.Exists(arquivo) ? File.ReadAllBytes(arquivo) : null);
    }

    /// <summary>Grava num temporário e renomeia: quem lê nunca vê um arquivo pela metade.</summary>
    public Task GravarAsync(string caminho, byte[] conteudo, bool substituir)
    {
        ConferirPasta();
        var destino = Completo(caminho);
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        var temporario = destino + ".tmp";
        File.WriteAllBytes(temporario, conteudo);
        File.Move(temporario, destino, overwrite: substituir);
        return Task.CompletedTask;
    }

    public Task ExcluirAsync(string caminho)
    {
        var arquivo = Completo(caminho);
        if (File.Exists(arquivo)) File.Delete(arquivo);
        return Task.CompletedTask;
    }
}
