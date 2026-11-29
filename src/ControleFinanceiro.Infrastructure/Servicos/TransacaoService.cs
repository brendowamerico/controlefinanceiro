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
            query = query.Where(t => EF.Functions.Like(t.Descricao, termo) || EF.Functions.Like(t.Observacao ?? "", termo) ||
                                     EF.Functions.Like(t.Etiquetas ?? "", termo));
        }

        var lista = await query.OrderByDescending(t => t.Data).ThenByDescending(t => t.Id).ToListAsync();
        await MarcarPrincipaisAsync(db, lista);
        return lista;
    }

    /// <summary>Marca as transações que são principais de uma divisão (têm partes).</summary>
    private static async Task MarcarPrincipaisAsync(AppDbContext db, List<Transacao> lista)
    {
        var ids = lista.Select(t => t.Id).ToList();
        var principais = (await db.Transacoes.AsNoTracking()
                .Where(t => t.TransacaoPrincipalId != null && ids.Contains(t.TransacaoPrincipalId.Value))
                .Select(t => t.TransacaoPrincipalId!.Value)
                .Distinct()
                .ToListAsync())
            .ToHashSet();
        foreach (var t in lista) t.TemPartes = principais.Contains(t.Id);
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
        await using var tx = await db.Database.BeginTransactionAsync();
        if (transacao.Id != 0 && await db.Transacoes.AnyAsync(t => t.Id == transacao.Id && t.TransferenciaId != null))
            throw new RegraNegocioException("Esta transação faz parte de uma transferência: altere pela transferência.");
        transacao.Descricao = transacao.Descricao.Trim();
        transacao.Etiquetas = Transacao.NormalizarEtiquetas(transacao.Etiquetas);
        transacao.Categoria = null;
        transacao.Subcategoria = null;
        await AjustarDivisaoAsync(db, transacao);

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

        // As partes de uma divisão acompanham data, conta/cartão e situação da principal.
        if (transacao.Id != 0 && !transacao.EhParteDeDivisao)
        {
            await db.Transacoes.Where(t => t.TransacaoPrincipalId == transacao.Id).ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Data, transacao.Data)
                .SetProperty(t => t.ContaId, transacao.ContaId)
                .SetProperty(t => t.CartaoCreditoId, transacao.CartaoCreditoId)
                .SetProperty(t => t.MesFatura, transacao.MesFatura)
                .SetProperty(t => t.Situacao, transacao.Situacao)
                .SetProperty(t => t.Tipo, transacao.Tipo));
        }

        await tx.CommitAsync();
    }

    /// <summary>
    /// Numa transação dividida o valor só muda por "Dividir" (as partes precisam somar o total do banco);
    /// uma parte sempre fica com a data, a conta/cartão, o tipo e a situação da principal.
    /// </summary>
    private static async Task AjustarDivisaoAsync(AppDbContext db, Transacao transacao)
    {
        if (transacao.Id == 0) return;
        var atual = await db.Transacoes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == transacao.Id);
        if (atual is null) return;

        transacao.TransacaoPrincipalId = atual.TransacaoPrincipalId;
        var temPartes = await db.Transacoes.AnyAsync(t => t.TransacaoPrincipalId == transacao.Id);
        if ((transacao.EhParteDeDivisao || temPartes) && transacao.Valor != atual.Valor)
            throw new RegraNegocioException("Esta transação está dividida em categorias. Para mudar os valores, use \"Dividir\".");

        if (transacao.TransacaoPrincipalId is { } principalId &&
            await db.Transacoes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == principalId) is { } principal)
        {
            transacao.Data = principal.Data;
            transacao.ContaId = principal.ContaId;
            transacao.CartaoCreditoId = principal.CartaoCreditoId;
            transacao.Situacao = principal.Situacao;
            transacao.Tipo = principal.Tipo;
        }
    }

    public async Task AlterarSituacaoAsync(int id, SituacaoTransacao situacao)
    {
        await using var db = await fabrica.CreateDbContextAsync();

        // Transferência: saída e entrada mudam juntas (só entre contas; com o cartão o efeito é imediato).
        if (await db.Transacoes.Where(t => t.Id == id).Select(t => t.TransferenciaId).FirstOrDefaultAsync() is { } transferenciaId)
        {
            var transferencia = await db.Transferencias.FirstAsync(t => t.Id == transferenciaId);
            if (transferencia.EnvolveCartao)
                throw new RegraNegocioException("Transferências com o cartão ficam sempre efetivadas. Para desfazer, exclua a transferência.");
            transferencia.Situacao = situacao;
            await db.SaveChangesAsync();
            await db.Transacoes.Where(t => t.TransferenciaId == transferenciaId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Situacao, situacao));
            return;
        }

        var principalId = await db.Transacoes.Where(t => t.Id == id).Select(t => t.TransacaoPrincipalId ?? t.Id).FirstOrDefaultAsync();
        await db.Transacoes.Where(t => t.Id == principalId || t.TransacaoPrincipalId == principalId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Situacao, situacao));
    }

    public async Task<IReadOnlyList<Transacao>> ListarDivisaoAsync(int transacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var principalId = await db.Transacoes.Where(t => t.Id == transacaoId).Select(t => t.TransacaoPrincipalId ?? t.Id).FirstOrDefaultAsync();
        return await db.Transacoes.AsNoTracking()
            .Include(t => t.Categoria)
            .Include(t => t.Subcategoria)
            .Where(t => t.Id == principalId || t.TransacaoPrincipalId == principalId)
            .OrderBy(t => t.TransacaoPrincipalId != null).ThenBy(t => t.Id)
            .ToListAsync();
    }

    public async Task DividirAsync(int transacaoId, IReadOnlyList<ParteDivisao> partes)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var (principal, existentes) = await CarregarDivisaoAsync(db, transacaoId);
        if (principal.EhPagamentoFatura) throw new RegraNegocioException("Pagamentos de fatura não podem ser divididos.");
        if (principal.EhTransferencia) throw new RegraNegocioException("Transferências não podem ser divididas em categorias.");
        if (principal.EhDivida) throw new RegraNegocioException("Parcelas de empréstimo já separam os juros; altere pela tela Empréstimos.");
        if (partes.Count < 2) throw new RegraNegocioException("Informe pelo menos duas partes para dividir.");
        if (partes.Any(p => p.Valor <= 0)) throw new RegraNegocioException("Todas as partes precisam ter valor maior que zero.");

        var total = principal.Valor + existentes.Sum(p => p.Valor);
        if (partes.Sum(p => p.Valor) != total)
            throw new RegraNegocioException($"As partes somam {partes.Sum(p => p.Valor):C}, mas a transação é de {total:C}.");

        var subcategorias = await db.Subcategorias.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.CategoriaId);
        int? SubValida(ParteDivisao p) => p.SubcategoriaId is { } s && subcategorias.TryGetValue(s, out var c) && c == p.CategoriaId ? s : null;

        db.Transacoes.RemoveRange(existentes);

        var primeira = partes[0];
        principal.Valor = primeira.Valor;
        principal.CategoriaId = primeira.CategoriaId;
        principal.SubcategoriaId = SubValida(primeira);
        if (!string.IsNullOrWhiteSpace(primeira.Descricao)) principal.Descricao = primeira.Descricao.Trim();

        foreach (var parte in partes.Skip(1))
        {
            db.Transacoes.Add(new Transacao
            {
                Data = principal.Data,
                Descricao = string.IsNullOrWhiteSpace(parte.Descricao) ? principal.Descricao : parte.Descricao.Trim(),
                Valor = parte.Valor,
                Tipo = principal.Tipo,
                Situacao = principal.Situacao,
                CategoriaId = parte.CategoriaId,
                SubcategoriaId = SubValida(parte),
                ContaId = principal.ContaId,
                CartaoCreditoId = principal.CartaoCreditoId,
                MesFatura = principal.MesFatura,
                Etiquetas = principal.Etiquetas,
                Observacao = principal.Observacao,
                TransacaoPrincipalId = principal.Id,
            });
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task JuntarAsync(int transacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var (principal, partes) = await CarregarDivisaoAsync(db, transacaoId);
        principal.Valor += partes.Sum(p => p.Valor);
        db.Transacoes.RemoveRange(partes);
        await db.SaveChangesAsync();
    }

    private static async Task<(Transacao Principal, List<Transacao> Partes)> CarregarDivisaoAsync(AppDbContext db, int transacaoId)
    {
        var alvo = await db.Transacoes.FirstOrDefaultAsync(t => t.Id == transacaoId)
                   ?? throw new RegraNegocioException("Transação não encontrada.");
        var principal = alvo.TransacaoPrincipalId is { } id ? await db.Transacoes.FirstAsync(t => t.Id == id) : alvo;
        var partes = await db.Transacoes.Where(t => t.TransacaoPrincipalId == principal.Id).ToListAsync();
        return (principal, partes);
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var alvo = await db.Transacoes.FirstOrDefaultAsync(t => t.Id == id);

        // Saída ou entrada de uma transferência: a transferência inteira sai (e o limite do cartão volta ao que era).
        if (alvo?.TransferenciaId is { } transferenciaId)
        {
            await TransferenciaService.ExcluirAsync(db, transferenciaId);
            await tx.CommitAsync();
            return;
        }

        // Parte de uma divisão: o valor volta para a transação principal (o total continua igual ao do banco).
        if (alvo is { TransacaoPrincipalId: { } principalId } parte)
        {
            var principal = await db.Transacoes.FirstAsync(t => t.Id == principalId);
            principal.Valor += parte.Valor;
            db.Transacoes.Remove(parte);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return;
        }

        // Lançamentos aprovados em uma importação voltam a ficar pendentes de conferência.
        await TransferenciaService.ReabrirItensImportacaoAsync(db, [id]);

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
