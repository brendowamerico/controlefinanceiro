namespace ControleFinanceiro.Core.Abstracoes;

/// <summary>O que uma sincronização fez.</summary>
/// <param name="Enviadas">Alterações deste aparelho gravadas na pasta.</param>
/// <param name="Recebidas">Registros criados, alterados ou excluídos aqui por alterações de outros aparelhos.</param>
/// <param name="Conflitos">Campos alterados nos dois lados: ficou a alteração mais recente.</param>
/// <param name="Adiadas">Alterações que dependem de algo que ainda não chegou (serão aplicadas na próxima vez).</param>
public sealed record ResultadoSincronizacao(int Enviadas, int Recebidas, int Conflitos, int Adiadas)
{
    public static readonly ResultadoSincronizacao Vazio = new(0, 0, 0, 0);
}

/// <summary>Um aparelho que participa da sincronização (há uma subpasta dele na pasta sincronizada).</summary>
public sealed record AparelhoSincronizado(string Id, string Nome, string Plataforma, DateTime? UltimoEnvio, bool EsteAparelho);

/// <summary>
/// Sincronização entre aparelhos por uma pasta compartilhada (ex.: Google Drive). Cada aparelho grava as suas
/// alterações em arquivos próprios, criptografados com a senha da sincronização, e aplica os dos outros.
/// Os registros são identificados pelo Uid; nos conflitos, vence a alteração mais recente de cada campo.
/// </summary>
public interface ISincronizacaoService
{
    /// <summary>A pasta (ou a subpasta de sincronização dentro dela) já tem uma sincronização criada?</summary>
    bool PastaTemSincronizacao(string pasta);

    /// <summary>Este banco está sincronizando (registrando as alterações)?</summary>
    Task<bool> AtivaAsync();

    /// <summary>Cria uma sincronização nova na pasta, enviando todos os dados deste aparelho. Retorna a chave de criptografia.</summary>
    Task<byte[]> CriarAsync(string pasta, string senha, string nomeAparelho, string plataforma);

    /// <summary>
    /// Entra numa sincronização existente: confere a senha, faz um backup e substitui os dados deste aparelho
    /// pelos da pasta. Retorna a chave de criptografia.
    /// </summary>
    Task<byte[]> EntrarAsync(string pasta, string senha, string nomeAparelho, string plataforma);

    /// <summary>Envia as alterações deste aparelho e aplica as dos outros.</summary>
    Task<ResultadoSincronizacao> SincronizarAsync(string pasta, byte[] chave);

    /// <summary>Para de sincronizar este aparelho (os arquivos da pasta ficam como estão).</summary>
    Task DesativarAsync();

    /// <summary>Aparelhos que participam da sincronização da pasta.</summary>
    Task<IReadOnlyList<AparelhoSincronizado>> ListarAparelhosAsync(string pasta);
}
