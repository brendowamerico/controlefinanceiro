using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Infrastructure.Sincronizacao;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// A pasta da sincronização escolhida no seletor de pastas do Android — por exemplo, a ControleFinanceiro-Sync do
/// Google Drive, a mesma que o computador usa. O acesso fica guardado como um "marcador" (permissão permanente do
/// Android), então a pasta não precisa ser escolhida de novo.
/// O app do Drive às vezes mostra uma pasta antes de terminar de carregá-la: pasta vazia é listada de novo, e a
/// sincronização lida com arquivos que ainda não apareceram (espera a próxima vez).
/// </summary>
public sealed class ArmazenamentoSaf(string marcador) : IArmazenamentoSync
{
    private static readonly TimeSpan EsperaPastaVazia = TimeSpan.FromMilliseconds(800);
    private const int TentativasPastaVazia = 3;

    private IStorageFolder? _raiz;
    private readonly Dictionary<string, IStorageItem> _itens = new(StringComparer.Ordinal);

    /// <summary>Guarda o acesso permanente à pasta escolhida e devolve o marcador para reabri-la depois.</summary>
    public static async Task<string> GuardarAcessoAsync(IStorageFolder pasta) =>
        await pasta.SaveBookmarkAsync() ?? throw new RegraNegocioException("O Android não permitiu guardar o acesso a esta pasta.");

    private static IStorageProvider Provedor =>
        TopLevel.GetTopLevel(App.Raiz)?.StorageProvider ?? throw new RegraNegocioException("O acesso às pastas ainda não está disponível.");

    private async Task<IStorageFolder> RaizAsync()
    {
        if (_raiz is not null) return _raiz;

        IStorageFolder pasta = await Provedor.OpenFolderBookmarkAsync(marcador)
                    ?? throw new RegraNegocioException("Sem acesso à pasta da sincronização. Escolha a pasta de novo na tela Sincronizar.");

        // Escolheu a pasta de cima (ex.: Meu Drive)? Usa a ControleFinanceiro-Sync dentro dela.
        var itens = await ListarAsync(pasta);
        if (!itens.Any(i => i.Name == SincronizacaoService.ArquivoConfiguracao) &&
            itens.OfType<IStorageFolder>().FirstOrDefault(i => i.Name == ArmazenamentoPasta.NomeSubpasta) is { } subpasta)
            pasta = subpasta;

        return _raiz = pasta;
    }

    // Toda operação roda fora da thread da tela: as consultas ao app do Drive são chamadas bloqueantes e podem levar
    // segundos (na thread da tela, o Android mostraria "não está respondendo").
    public Task<IReadOnlyList<ArquivoSync>> ListarAsync() => Task.Run(ListarForaDaTelaAsync);

    public Task<byte[]?> LerAsync(string caminho) => Task.Run(() => LerForaDaTelaAsync(caminho));

    public Task GravarAsync(string caminho, byte[] conteudo, bool substituir) => Task.Run(() => GravarForaDaTelaAsync(caminho, conteudo, substituir));

    public Task ExcluirAsync(string caminho) => Task.Run(() => ExcluirForaDaTelaAsync(caminho));

    private async Task<IReadOnlyList<ArquivoSync>> ListarForaDaTelaAsync()
    {
        var raiz = await RaizAsync();
        var arquivos = new List<ArquivoSync>();
        var itens = new Dictionary<string, IStorageItem>(StringComparer.Ordinal);

        async Task Percorrer(IStorageFolder pasta, string prefixo, int nivel)
        {
            foreach (var item in await ListarAsync(pasta))
            {
                var caminho = prefixo + item.Name;
                itens[caminho] = item;
                if (item is IStorageFolder subpasta)
                {
                    // Só a estrutura da sincronização: aparelhos/<id>/arquivos.
                    if (nivel < 2) await Percorrer(subpasta, caminho + "/", nivel + 1);
                }
                else
                {
                    arquivos.Add(new ArquivoSync(caminho, null));
                }
            }
        }

        await Percorrer(raiz, string.Empty, 0);

        // A data do último arquivo de cada aparelho (só ela: no Drive, cada consulta custa).
        foreach (var ultimo in arquivos.Where(a => a.Caminho.EndsWith(".cfs", StringComparison.Ordinal))
                     .GroupBy(a => Path.GetDirectoryName(a.Caminho))
                     .Select(g => g.MaxBy(a => a.Caminho)!)
                     .ToList())
        {
            try
            {
                var propriedades = await itens[ultimo.Caminho].GetBasicPropertiesAsync();
                arquivos[arquivos.IndexOf(ultimo)] = ultimo with { Modificado = propriedades.DateModified?.LocalDateTime };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
            }
        }

        lock (_itens)
        {
            _itens.Clear();
            foreach (var (caminho, item) in itens) _itens[caminho] = item;
        }

        return arquivos;
    }

    private async Task<byte[]?> LerForaDaTelaAsync(string caminho)
    {
        if (await ItemAsync(caminho) is not IStorageFile arquivo) return null;
        await using var fluxo = await arquivo.OpenReadAsync();
        using var memoria = new MemoryStream();
        await fluxo.CopyToAsync(memoria);
        return memoria.ToArray();
    }

    private async Task GravarForaDaTelaAsync(string caminho, byte[] conteudo, bool substituir)
    {
        var existente = await ItemAsync(caminho);
        if (existente is not null)
        {
            if (!substituir) throw new IOException($"O arquivo {caminho} já existe na pasta da sincronização.");
            await existente.DeleteAsync();
            Esquecer(caminho);
        }

        var partes = caminho.Split('/');
        var pasta = await RaizAsync();
        var prefixo = string.Empty;
        foreach (var nome in partes[..^1])
        {
            prefixo += nome;
            pasta = await ItemAsync(prefixo) as IStorageFolder
                    ?? await pasta.CreateFolderAsync(nome)
                    ?? throw new IOException($"Não foi possível criar a pasta {prefixo}.");
            Lembrar(prefixo, pasta);
            prefixo += "/";
        }

        var arquivo = await pasta.CreateFileAsync(partes[^1]) ?? throw new IOException($"Não foi possível criar {caminho}.");
        if (arquivo.Name != partes[^1])
        {
            // O provedor mudou o nome (ex.: "arquivo (1).cfs"): os outros aparelhos não o reconheceriam.
            await arquivo.DeleteAsync();
            throw new IOException($"A pasta não aceitou o nome {partes[^1]} (criou {arquivo.Name}).");
        }

        await using (var fluxo = await arquivo.OpenWriteAsync())
        {
            await fluxo.WriteAsync(conteudo);
        }

        Lembrar(caminho, arquivo);
    }

    private async Task ExcluirForaDaTelaAsync(string caminho)
    {
        if (await ItemAsync(caminho) is { } item)
        {
            await item.DeleteAsync();
            Esquecer(caminho);
        }
    }

    /// <summary>O item pelo caminho: da última listagem ou procurado pelo nome, pasta a pasta.</summary>
    private async Task<IStorageItem?> ItemAsync(string caminho)
    {
        lock (_itens)
        {
            if (_itens.TryGetValue(caminho, out var conhecido)) return conhecido;
        }

        IStorageFolder pasta = await RaizAsync();
        var partes = caminho.Split('/');
        for (var i = 0; i < partes.Length; i++)
        {
            var item = (await ListarAsync(pasta)).FirstOrDefault(x => x.Name == partes[i]);
            if (item is null) return null;
            if (i == partes.Length - 1)
            {
                Lembrar(caminho, item);
                return item;
            }

            if (item is not IStorageFolder subpasta) return null;
            pasta = subpasta;
        }

        return null;
    }

    private void Lembrar(string caminho, IStorageItem item)
    {
        lock (_itens) _itens[caminho] = item;
    }

    private void Esquecer(string caminho)
    {
        lock (_itens) _itens.Remove(caminho);
    }

    /// <summary>Lista uma pasta; vazia, tenta de novo (o Drive pode ainda estar carregando).</summary>
    private static async Task<List<IStorageItem>> ListarAsync(IStorageFolder pasta)
    {
        for (var tentativa = 1; ; tentativa++)
        {
            var itens = new List<IStorageItem>();
            await foreach (var item in pasta.GetItemsAsync()) itens.Add(item);
            if (itens.Count > 0 || tentativa >= TentativasPastaVazia) return itens;
            await Task.Delay(EsperaPastaVazia);
        }
    }
}

/// <summary>No celular, "pasta" é o marcador de uma pasta escolhida no seletor do Android; a conta do Google é igual.</summary>
public sealed class ArmazenamentosMovel(ArmazenamentosSync padrao) : IArmazenamentosSync
{
    public IArmazenamentoSync Pasta(string pasta) => new ArmazenamentoSaf(pasta);
    public IArmazenamentoSync Google(string token) => padrao.Google(token);
    public bool GoogleDisponivel => padrao.GoogleDisponivel;

    public Task<ContaGoogle> ConectarGoogleAsync(Func<Uri, Task> abrirNavegador, CancellationToken cancelamento = default) =>
        padrao.ConectarGoogleAsync(abrirNavegador, cancelamento);
}
