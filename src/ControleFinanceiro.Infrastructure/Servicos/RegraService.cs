using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Servicos;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Regras automáticas de categoria e descrição. Valem na importação (veja <see cref="ImportacaoService"/>) e podem
/// ser aplicadas às transações já lançadas. Pagamentos de fatura nunca são alterados.
/// </summary>
public sealed class RegraService(IDbContextFactory<AppDbContext> fabrica) : IRegraService
{
    public async Task<IReadOnlyList<Regra>> ListarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Regras.AsNoTracking()
            .Include(r => r.Categoria)
            .Include(r => r.Subcategoria)
            .OrderByDescending(r => r.Ativa).ThenBy(r => r.Texto)
            .ToListAsync();
    }

    public async Task SalvarAsync(Regra regra)
    {
        regra.Texto = (regra.Texto ?? string.Empty).Trim();
        regra.NovaDescricao = string.IsNullOrWhiteSpace(regra.NovaDescricao) ? null : regra.NovaDescricao.Trim();
        if (regra.Texto.Length < 3) throw new RegraNegocioException("Informe o texto a procurar na descrição (pelo menos 3 letras).");
        if (regra.CategoriaId is null && regra.NovaDescricao is null)
            throw new RegraNegocioException("Escolha uma categoria ou uma nova descrição: a regra precisa mudar alguma coisa.");

        await using var db = await fabrica.CreateDbContextAsync();
        if (regra.CategoriaId is { } categoriaId)
        {
            var categoria = await db.Categorias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoriaId)
                            ?? throw new RegraNegocioException("Categoria não encontrada.");
            if (categoria.Sistema) throw new RegraNegocioException("Esta categoria é usada só pelo sistema.");
            regra.Tipo = categoria.Tipo; // a categoria já diz se é receita ou despesa

            if (regra.SubcategoriaId is { } subId && !await db.Subcategorias.AnyAsync(s => s.Id == subId && s.CategoriaId == categoriaId))
                regra.SubcategoriaId = null;
        }
        else
        {
            regra.SubcategoriaId = null;
        }

        regra.Categoria = null;
        regra.Subcategoria = null;
        db.Entry(regra).State = regra.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await db.Regras.Where(r => r.Id == id).ExecuteDeleteAsync();
    }

    public async Task<int> ContarCorrespondentesAsync(int regraId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var regra = await db.Regras.AsNoTracking().FirstAsync(r => r.Id == regraId);
        return (await CorrespondentesAsync(db, regra, rastrear: false)).Count(t => Mudaria(regra, t));
    }

    public async Task<int> AplicarAsync(int regraId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var regra = await db.Regras.AsNoTracking().FirstAsync(r => r.Id == regraId);

        var alteradas = 0;
        foreach (var t in await CorrespondentesAsync(db, regra, rastrear: true))
        {
            if (!Mudaria(regra, t)) continue;
            if (regra.CategoriaId is not null)
            {
                t.CategoriaId = regra.CategoriaId;
                t.SubcategoriaId = regra.SubcategoriaId;
            }
            if (regra.NovaDescricao is not null) t.Descricao = regra.NovaDescricao;
            alteradas++;
        }

        await db.SaveChangesAsync();
        return alteradas;
    }

    private static async Task<List<Transacao>> CorrespondentesAsync(AppDbContext db, Regra regra, bool rastrear)
    {
        // Partes de divisão ficam de fora: a categoria delas foi escolhida na divisão.
        var consulta = db.Transacoes.Where(t => t.PagamentoFaturaCartaoId == null && t.TransacaoPrincipalId == null);
        if (regra.Tipo is { } tipo) consulta = consulta.Where(t => t.Tipo == tipo);
        if (!rastrear) consulta = consulta.AsNoTracking();

        // A comparação ignora acentos e maiúsculas, como na importação: é feita em memória.
        var aplicador = new AplicadorRegras([regra]);
        return (await consulta.ToListAsync()).Where(t => aplicador.Encontrar(t.Descricao, t.Tipo) is not null).ToList();
    }

    private static bool Mudaria(Regra regra, Transacao t) =>
        (regra.CategoriaId is not null && (t.CategoriaId != regra.CategoriaId || t.SubcategoriaId != regra.SubcategoriaId)) ||
        (regra.NovaDescricao is not null && t.Descricao != regra.NovaDescricao);
}
