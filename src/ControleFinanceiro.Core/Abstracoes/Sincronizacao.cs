namespace ControleFinanceiro.Core.Abstracoes;

/// <summary>O que uma sincronização fez.</summary>
/// <param name="Enviadas">Alterações deste aparelho gravadas no armazenamento.</param>
/// <param name="Recebidas">Registros criados, alterados ou excluídos aqui por alterações de outros aparelhos.</param>
/// <param name="Conflitos">Campos alterados nos dois lados: ficou a alteração mais recente.</param>
/// <param name="Adiadas">Alterações que dependem de algo que ainda não chegou (serão aplicadas na próxima vez).</param>
public sealed record ResultadoSincronizacao(int Enviadas, int Recebidas, int Conflitos, int Adiadas)
{
    public static readonly ResultadoSincronizacao Vazio = new(0, 0, 0, 0);
}

/// <summary>Um aparelho que participa da sincronização.</summary>
public sealed record AparelhoSincronizado(string Id, string Nome, string Plataforma, DateTime? UltimoEnvio, bool EsteAparelho);

/// <summary>Um arquivo da sincronização. O caminho é relativo e usa "/" (ex.: "aparelhos/abc/00000001.cfs").</summary>
public sealed record ArquivoSync(string Caminho, DateTime? Modificado);

/// <summary>
/// Onde ficam os arquivos da sincronização: uma pasta (ex.: Google Drive para computador) ou a área do aplicativo
/// numa conta do Google Drive (acessada pela internet, funciona também no celular).
/// </summary>
public interface IArmazenamentoSync
{
    /// <summary>Todos os arquivos da sincronização.</summary>
    Task<IReadOnlyList<ArquivoSync>> ListarAsync();

    /// <summary>O conteúdo do arquivo, ou nulo se não existir.</summary>
    Task<byte[]?> LerAsync(string caminho);

    /// <param name="substituir">Falso: o arquivo é novo e nunca pode sobrescrever outro.</param>
    Task GravarAsync(string caminho, byte[] conteudo, bool substituir);

    Task ExcluirAsync(string caminho);
}

/// <summary>Uma conta do Google conectada ao aplicativo (o token permite acessar a área do aplicativo no Drive).</summary>
public sealed record ContaGoogle(string Token, string? Email);

/// <summary>Cria os armazenamentos da sincronização e conecta contas do Google.</summary>
public interface IArmazenamentosSync
{
    IArmazenamentoSync Pasta(string pasta);

    IArmazenamentoSync Google(string token);

    /// <summary>Este aplicativo foi compilado com as credenciais do Google (sem elas, só a pasta está disponível).</summary>
    bool GoogleDisponivel { get; }

    /// <summary>Abre o navegador para a pessoa autorizar o acesso e espera a resposta do Google.</summary>
    Task<ContaGoogle> ConectarGoogleAsync(Func<Uri, Task> abrirNavegador, CancellationToken cancelamento = default);
}

/// <summary>
/// Sincronização entre aparelhos por um armazenamento compartilhado. Cada aparelho grava as suas alterações em
/// arquivos próprios, criptografados com a senha da sincronização, e aplica os dos outros.
/// Os registros são identificados pelo Uid; nos conflitos, vence a alteração mais recente de cada campo.
/// </summary>
public interface ISincronizacaoService
{
    /// <summary>O armazenamento já tem uma sincronização criada?</summary>
    Task<bool> ExisteAsync(IArmazenamentoSync armazenamento);

    /// <summary>Este banco está sincronizando (registrando as alterações)?</summary>
    Task<bool> AtivaAsync();

    /// <summary>Cria uma sincronização nova, enviando todos os dados deste aparelho. Retorna a chave de criptografia.</summary>
    Task<byte[]> CriarAsync(IArmazenamentoSync armazenamento, string senha, string nomeAparelho, string plataforma);

    /// <summary>
    /// Entra numa sincronização existente: confere a senha, faz um backup e substitui os dados deste aparelho
    /// pelos da sincronização. Retorna a chave de criptografia.
    /// </summary>
    Task<byte[]> EntrarAsync(IArmazenamentoSync armazenamento, string senha, string nomeAparelho, string plataforma);

    /// <summary>Envia as alterações deste aparelho e aplica as dos outros.</summary>
    Task<ResultadoSincronizacao> SincronizarAsync(IArmazenamentoSync armazenamento, byte[] chave);

    /// <summary>
    /// Copia uma sincronização inteira para outro armazenamento (ex.: da pasta para a conta do Google), para os
    /// aparelhos continuarem nela sem perder nada. O destino não pode ter outra sincronização.
    /// </summary>
    Task MigrarAsync(IArmazenamentoSync origem, IArmazenamentoSync destino, byte[] chave);

    /// <summary>Para de sincronizar este aparelho (os arquivos ficam como estão).</summary>
    Task DesativarAsync();

    /// <summary>Aparelhos que participam da sincronização.</summary>
    Task<IReadOnlyList<AparelhoSincronizado>> ListarAparelhosAsync(IArmazenamentoSync armazenamento);
}
