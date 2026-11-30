using ControleFinanceiro.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ControleFinanceiro.Infrastructure.Sincronizacao;

/// <summary>Coluna que aponta para outro registro: na pasta vai o Uid dele, no banco o Id local.</summary>
internal sealed record ReferenciaSync(string Coluna, string TabelaRef, bool AceitaNulo);

/// <summary>Uma tabela sincronizada: colunas copiadas (sem Id e Uid), referências e chaves únicas "naturais".</summary>
internal sealed class TabelaSync(string nome, IReadOnlyList<string> colunas, IReadOnlyDictionary<string, ReferenciaSync> referencias,
    IReadOnlyList<IReadOnlyList<string>> chavesUnicas)
{
    public string Nome { get; } = nome;
    public IReadOnlyList<string> Colunas { get; } = colunas;
    public IReadOnlyDictionary<string, ReferenciaSync> Referencias { get; } = referencias;

    /// <summary>Índices únicos além do Uid (ex.: categoria por tipo e nome): dois aparelhos podem criar o "mesmo" registro.</summary>
    public IReadOnlyList<IReadOnlyList<string>> ChavesUnicas { get; } = chavesUnicas;
}

/// <summary>Tabelas e colunas sincronizadas, tiradas do modelo do EF: uma coluna nova entra sozinha na sincronização.</summary>
internal sealed class MapaSincronizacao
{
    /// <summary>
    /// Colunas que guardam o Id de outro registro sem chave estrangeira no banco (por isso o modelo não as conhece).
    /// Uma nova coluna desse tipo precisa ser incluída aqui, senão o Id local iria para os outros aparelhos.
    /// </summary>
    private static readonly (Type Entidade, string Propriedade, Type Referencia)[] ReferenciasSemChave =
    [
        (typeof(Transacao), nameof(Transacao.PagamentoFaturaCartaoId), typeof(CartaoCredito)),
        (typeof(Transacao), nameof(Transacao.ImportacaoId), typeof(Importacao)),
        (typeof(Transacao), nameof(Transacao.ItemImportacaoOrigemId), typeof(ItemImportacao)),
        (typeof(ItemImportacao), nameof(ItemImportacao.TransacaoCorrespondenteId), typeof(Transacao)),
        (typeof(ItemImportacao), nameof(ItemImportacao.TransacaoId), typeof(Transacao)),
        (typeof(ItemImportacao), nameof(ItemImportacao.TermoAprendidoCategoriaId), typeof(Categoria)),
        (typeof(ItemImportacao), nameof(ItemImportacao.TermoAprendidoSubcategoriaId), typeof(Subcategoria)),
    ];

    private MapaSincronizacao(IReadOnlyDictionary<string, TabelaSync> tabelas) => Tabelas = tabelas;

    public IReadOnlyDictionary<string, TabelaSync> Tabelas { get; }

    public static MapaSincronizacao Criar(IModel modelo)
    {
        var tipos = modelo.GetEntityTypes().Where(t => typeof(Entidade).IsAssignableFrom(t.ClrType)).ToList();
        string Tabela(Type clr) => tipos.Single(t => t.ClrType == clr).GetTableName()!;

        var tabelas = new Dictionary<string, TabelaSync>(StringComparer.Ordinal);
        foreach (var tipo in tipos)
        {
            var nome = tipo.GetTableName()!;
            var colunas = tipo.GetProperties()
                .Where(p => p.Name is not (nameof(Entidade.Id) or nameof(Entidade.Uid)))
                .Select(p => p.GetColumnName())
                .ToList();

            var referencias = new Dictionary<string, ReferenciaSync>(StringComparer.Ordinal);
            foreach (var fk in tipo.GetForeignKeys())
            {
                var propriedade = fk.Properties.Single();
                referencias[propriedade.GetColumnName()] =
                    new ReferenciaSync(propriedade.GetColumnName(), fk.PrincipalEntityType.GetTableName()!, propriedade.IsNullable);
            }

            foreach (var (entidade, nomePropriedade, referencia) in ReferenciasSemChave.Where(r => r.Entidade == tipo.ClrType))
            {
                var propriedade = tipo.FindProperty(nomePropriedade)!;
                referencias[propriedade.GetColumnName()] = new ReferenciaSync(propriedade.GetColumnName(), Tabela(referencia), propriedade.IsNullable);
            }

            var chaves = tipo.GetIndexes()
                .Where(i => i.IsUnique && i.Properties.All(p => p.Name != nameof(Entidade.Uid)))
                .Select(i => (IReadOnlyList<string>)i.Properties.Select(p => p.GetColumnName()).ToList())
                .ToList();

            tabelas[nome] = new TabelaSync(nome, colunas, referencias, chaves);
        }

        return new MapaSincronizacao(tabelas);
    }
}
