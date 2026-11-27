using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Abstracoes;

/// <summary>Um arquivo de backup do banco de dados.</summary>
public sealed record Backup(string Caminho, DateTime CriadoEm, TipoBackup Tipo, long Tamanho)
{
    public string NomeArquivo => Path.GetFileName(Caminho);
}

/// <summary>
/// Cópias de segurança do banco SQLite. Os backups ficam na pasta <see cref="PastaBackups"/>, ao lado do banco;
/// os automáticos são limitados por tipo (os mais antigos são apagados), os manuais nunca são apagados.
/// </summary>
public interface IBackupService
{
    string PastaBackups { get; }

    /// <summary>Copia o banco atual para a pasta de backups.</summary>
    Task<Backup> CriarAsync(TipoBackup tipo);

    /// <summary>Cria o backup diário se ainda não houver nenhum backup feito hoje. Retorna o backup criado, se houver.</summary>
    Task<Backup?> CriarDiarioSeNecessarioAsync();

    /// <summary>Backups existentes, do mais recente para o mais antigo.</summary>
    IReadOnlyList<Backup> Listar();

    /// <summary>Salva uma cópia do banco atual em outro lugar (pendrive, nuvem...).</summary>
    Task SalvarCopiaAsync(string destino);

    /// <summary>
    /// Substitui os dados atuais pelos do arquivo informado (um backup ou cópia salva). Antes, faz um backup
    /// "antes de restaurar" dos dados atuais; depois, atualiza a estrutura do banco se o backup for de uma versão anterior.
    /// </summary>
    Task RestaurarAsync(string arquivo);
}
