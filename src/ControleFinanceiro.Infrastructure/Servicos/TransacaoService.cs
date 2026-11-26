using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

public sealed class TransacaoService(IDbContextFactory<AppDbContext> fabrica) : ITransacaoService
{
    public async Task<IReadOnlyList<Transacao>> ListarAsync(FiltroTransacoes filtro)
    {
        await using var db = await fabrica.CreateDbContextAsync();

        var query = db.Transacoes.AsNoTracking()
            .Include(t => t.Categoria)
            .Include(t => t.Subcategoria)
            .Include(t => t.Conta)
            .Include(t => t.CartaoCredito)
            .Where(t => t.Data >= filtro.Inicio && t.Data <= filtro.Fim);

        if (filtro.ContaId is { } contaId) query = query.Where(t => t.ContaId == contaId);
        if (filtro.CartaoId is { } cartaoId) query = query.Where(t => t.CartaoCreditoId == cartaoId);
        if (filtro.CategoriaId is { } categoriaId) query = query.Where(t => t.CategoriaId == categoriaId);
        if (filtro.Tipo is { } tipo) query = query.Where(t => t.Tipo == tipo);
        if (filtro.Situacao is { } situacao) query = query.Where(t => t.Situacao == situacao);
        if (!string.IsNullOrWhiteSpace(filtro.Texto))
        {
            var termo = $"%{filtro.Texto.Trim()}%";
            query = query.Where(t => EF.Functions.Like(t.Descricao, termo) || EF.Functions.Like(t.Observacao ?? "", termo));
        }

        return await query.OrderByDescending(t => t.Data).ThenByDescending(t => t.Id).ToListAsync();
    }

    public async Task<IReadOnlyList<Transacao>> ListarRecentesAsync(int quantidade)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Transacoes.AsNoTracking()
            .Include(t => t.Categoria)
            .Include(t => t.Subcategoria)
            .Include(t => t.Conta)
            .Include(t => t.CartaoCredito)
            .OrderByDescending(t => t.Data).ThenByDescending(t => t.Id)
            .Take(quantidade)
            .ToListAsync();
    }

    public async Task SalvarAsync(Transacao transacao, int parcelas = 1)
    {
        Validar(transacao, parcelas);

        await using var db = await fabrica.CreateDbContextAsync();
        transacao.Descricao = transacao.Descricao.Trim();
        transacao.Categoria = null;
        transacao.Subcategoria = null;

        // A subcategoria precisa pertencer à categoria escolhida.
        if (transacao.SubcategoriaId is { } subcategoriaId &&
            !await db.Subcategorias.AnyAsync(s => s.Id == subcategoriaId && s.CategoriaId == transacao.CategoriaId))
            transacao.SubcategoriaId = null;
        transacao.Conta = null;
        transacao.CartaoCredito = null;

        CartaoCredito? cartao = null;
        if (transacao.CartaoCreditoId is { } cartaoId)
        {
            cartao = await db.Cartoes.AsNoTracking().FirstAsync(c => c.Id == cartaoId);
            transacao.ContaId = null;
            transacao.MesFatura = cartao.CalcularMesFatura(transacao.Data);
        }
        else
        {
            transacao.MesFatura = null;
            transacao.Parcela = null;
            transacao.TotalParcelas = null;
        }

        if (transacao.Id != 0)
        {
            db.Entry(transacao).State = EntityState.Modified;
        }
        else if (cartao is not null && parcelas > 1)
        {
            foreach (var parcela in GerarParcelas(transacao, cartao, parcelas))
                db.Transacoes.Add(parcela);
        }
        else
        {
            db.Transacoes.Add(transacao);
        }

        await db.SaveChangesAsync();
    }

    public async Task AlterarSituacaoAsync(int id, SituacaoTransacao situacao)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await db.Transacoes.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Situacao, situacao));
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        // Lançamentos aprovados em uma importação voltam a ficar pendentes de conferência.
        var itens = await db.ItensImportacao.Include(i => i.Importacao).Where(i => i.TransacaoId == id).ToListAsync();
        foreach (var item in itens)
        {
            item.TransacaoId = null;
            item.Status = StatusItemImportacao.Pendente;
            if (item.Importacao is { } importacao)
            {
                importacao.Status = StatusImportacao.EmConferencia;
                importacao.ConcluidaEm = null;
            }
        }

        await db.SaveChangesAsync();
        await db.Transacoes.Where(t => t.Id == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    private static void Validar(Transacao t, int parcelas)
    {
        if (string.IsNullOrWhiteSpace(t.Descricao)) throw new RegraNegocioException("Informe a descrição.");
        if (t.Valor <= 0) throw new RegraNegocioException("O valor deve ser maior que zero.");
        if (t.ContaId is null && t.CartaoCreditoId is null) throw new RegraNegocioException("Selecione uma conta ou um cartão de crédito.");
        if (parcelas is < 1 or > 72) throw new RegraNegocioException("O número de parcelas deve estar entre 1 e 72.");
    }

    /// <summary>Divide o valor em parcelas mensais; o arredondamento fica na primeira parcela.</summary>
    private static IEnumerable<Transacao> GerarParcelas(Transacao modelo, CartaoCredito cartao, int parcelas)
    {
        var valorParcela = Math.Round(modelo.Valor / parcelas, 2, MidpointRounding.ToZero);
        var resto = modelo.Valor - valorParcela * parcelas;

        for (var i = 0; i < parcelas; i++)
        {
            var data = modelo.Data.AddMonths(i);
            yield return new Transacao
            {
                Data = data,
                Descricao = $"{modelo.Descricao} ({i + 1}/{parcelas})",
                Valor = valorParcela + (i == 0 ? resto : 0),
                Tipo = modelo.Tipo,
                Situacao = modelo.Situacao,
                CategoriaId = modelo.CategoriaId,
                SubcategoriaId = modelo.SubcategoriaId,
                CartaoCreditoId = cartao.Id,
                MesFatura = cartao.CalcularMesFatura(modelo.Data).AddMonths(i),
                Parcela = i + 1,
                TotalParcelas = parcelas,
                Documento = modelo.Documento,
                Observacao = modelo.Observacao,
            };
        }
    }
}
