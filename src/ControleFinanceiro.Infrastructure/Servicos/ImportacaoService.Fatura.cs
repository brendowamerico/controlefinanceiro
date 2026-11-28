using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Servicos;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>Importação da fatura de cartão de crédito (PDF ou OFX): os lançamentos vão para o cartão, no mês da fatura.</summary>
public sealed partial class ImportacaoService
{
    public async Task<CartaoCredito?> LocalizarCartaoAsync(ExtratoImportado fatura)
    {
        var final = SomenteDigitos(fatura.FinalCartao);
        if (final.Length != 4) return null;

        var todos = await cartoes.ListarAsync(somenteAtivos: false);
        return todos.OrderByDescending(c => c.Ativo).FirstOrDefault(c => SomenteDigitos(c.Final) == final);
    }

    public async Task<CartaoCredito> CriarCartaoDaFaturaAsync(ExtratoImportado fatura, string nome)
    {
        var cartao = new CartaoCredito
        {
            Nome = nome,
            Final = fatura.FinalCartao,
            // A fatura informa o vencimento; o fechamento costuma ser uma semana antes (ajustável em Cartões).
            DiaVencimento = fatura.Vencimento?.Day ?? 10,
            DiaFechamento = fatura.Vencimento?.AddDays(-7).Day ?? 1,
        };

        await cartoes.SalvarAsync(cartao);
        return cartao;
    }

    public async Task<int> CriarImportacaoFaturaAsync(ArquivoLido arquivo, string nomeArquivo, int cartaoId, DateOnly mesFatura)
    {
        var fatura = arquivo.Extrato;
        if (fatura.Lancamentos.Count == 0) throw new RegraNegocioException("A fatura não possui lançamentos para importar.");
        mesFatura = new DateOnly(mesFatura.Year, mesFatura.Month, 1);

        await using var db = await fabrica.CreateDbContextAsync();
        var cartao = await db.Cartoes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaoId)
                     ?? throw new RegraNegocioException("Cartão não encontrado.");

        if (await db.Importacoes.AnyAsync(i => i.CartaoCreditoId == cartaoId && i.MesFatura == mesFatura && i.Status != StatusImportacao.Cancelada))
            throw new RegraNegocioException($"A fatura de {mesFatura:MM/yyyy} do cartão {cartao.Nome} já foi importada. Abra a importação existente no histórico.");

        var categorizador = new Categorizador(await db.Categorias.AsNoTracking().Include(c => c.Subcategorias).ToListAsync());
        var regras = new AplicadorRegras(await db.Regras.AsNoTracking().Where(r => r.Ativa).ToListAsync());

        var chavesExistentes = (await db.Transacoes.AsNoTracking()
                .Where(t => t.CartaoCreditoId == cartaoId && t.ChaveImportacao != null)
                .Select(t => t.ChaveImportacao!)
                .ToListAsync())
            .ToHashSet();

        // Compras do cartão ainda não confirmadas por fatura, nas faturas vizinhas (a data de fechamento pode divergir).
        var mesAnterior = mesFatura.AddMonths(-1);
        var mesSeguinte = mesFatura.AddMonths(1);
        var candidatas = UnirPartesDaDivisao(await db.Transacoes.AsNoTracking()
            .Where(t => t.CartaoCreditoId == cartaoId && t.ChaveImportacao == null && t.MesFatura >= mesAnterior && t.MesFatura <= mesSeguinte)
            .ToListAsync());
        var usadas = new HashSet<int>();
        var recorrenciasVariaveis = await RecorrenciasVariaveisAsync(db);

        var importacao = new Importacao
        {
            Formato = arquivo.Formato,
            NomeArquivo = nomeArquivo,
            CartaoCreditoId = cartaoId,
            MesFatura = mesFatura,
            TotalFatura = fatura.TotalFatura,
            Banco = fatura.Banco,
            NumeroConta = fatura.FinalCartao, // nunca o número completo do cartão
            PeriodoInicio = fatura.PeriodoInicio ?? fatura.Lancamentos.Min(l => l.Data),
            PeriodoFim = fatura.PeriodoFim ?? fatura.Lancamentos.Max(l => l.Data),
            TotalCreditos = fatura.TotalEstornos,
            TotalDebitos = -fatura.TotalCompras,
        };

        var ordem = 0;
        foreach (var lancamento in fatura.Lancamentos)
        {
            var chave = lancamento.GerarChave();
            var tipo = lancamento.Valor >= 0 ? TipoTransacao.Receita : TipoTransacao.Despesa;
            var duplicado = chavesExistentes.Contains(chave);

            if (lancamento.EhPagamentoFatura)
            {
                importacao.Itens.Add(NovoItem(++ordem, lancamento, chave, lancamento.Descricao, null, duplicado, StatusItemImportacao.Ignorado, null, pagamento: true));
                continue;
            }

            var (regra, sugerida) = Sugerir(regras, categorizador, lancamento, tipo);
            var correspondente = duplicado
                ? null
                : ConciliacaoFatura.LocalizarCorrespondente(candidatas, usadas, recorrenciasVariaveis, lancamento, tipo, sugerida?.CategoriaId, mesFatura);
            if (correspondente is not null) usadas.Add(correspondente.Id);

            // A compra já lançada tem a categoria escolhida pelo usuário: ela prevalece sobre a sugestão.
            var sugestao = correspondente?.CategoriaId is { } categoriaManual
                ? new SugestaoCategoria(categoriaManual, correspondente.SubcategoriaId)
                : sugerida;
            var descricao = string.IsNullOrWhiteSpace(regra?.NovaDescricao) ? lancamento.Descricao : regra.NovaDescricao.Trim();

            importacao.Itens.Add(NovoItem(++ordem, lancamento, chave, descricao, sugestao, duplicado,
                duplicado ? StatusItemImportacao.Ignorado : StatusItemImportacao.Pendente, correspondente?.Id, pagamento: false));
        }

        db.Importacoes.Add(importacao);

        // Cartão sem final cadastrado: guarda o da fatura, para reconhecê-lo sozinho na próxima importação.
        if (string.IsNullOrEmpty(cartao.Final) && SomenteDigitos(fatura.FinalCartao) is { Length: 4 } final)
            await db.Cartoes.Where(c => c.Id == cartaoId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Final, final));

        await db.SaveChangesAsync();
        return importacao.Id;
    }

    private static ItemImportacao NovoItem(int ordem, LancamentoExtrato lancamento, string chave, string descricao, SugestaoCategoria? sugestao,
        bool duplicado, StatusItemImportacao status, int? correspondenteId, bool pagamento) => new()
    {
        Ordem = ordem,
        Data = lancamento.Data,
        Descricao = Limitar(descricao, 250),
        DescricaoOriginal = Limitar(lancamento.TextoOriginal, 500),
        Complemento = lancamento.Complemento is null ? null : Limitar(lancamento.Complemento, 200),
        Documento = lancamento.Documento,
        Valor = lancamento.Valor,
        SaldoApos = lancamento.Saldo,
        Chave = chave,
        CategoriaId = sugestao?.CategoriaId,
        SubcategoriaId = sugestao?.SubcategoriaId,
        Duplicado = duplicado,
        Status = status,
        TransacaoCorrespondenteId = correspondenteId,
        Parcela = lancamento.Parcela,
        TotalParcelas = lancamento.TotalParcelas,
        PagamentoFatura = pagamento,
    };

    /// <summary>Regra automática tem prioridade sobre as palavras-chave das categorias.</summary>
    private static (Regra? Regra, SugestaoCategoria? Sugestao) Sugerir(AplicadorRegras regras, Categorizador categorizador,
        LancamentoExtrato lancamento, TipoTransacao tipo)
    {
        var regra = regras.Encontrar(lancamento.TextoCategorizacao, tipo);
        var sugestao = regra?.CategoriaId is { } categoriaRegra
            ? new SugestaoCategoria(categoriaRegra, regra.SubcategoriaId)
            : categorizador.Sugerir(lancamento.TextoCategorizacao, tipo);
        return (regra, sugestao);
    }

    /// <summary>
    /// Uma transação dividida é um único lançamento no banco: fica só a principal, com o valor total das partes,
    /// para a conciliação comparar com o valor do extrato/fatura.
    /// </summary>
    private static List<Transacao> UnirPartesDaDivisao(List<Transacao> transacoes)
    {
        var somaPartes = transacoes.Where(t => t.TransacaoPrincipalId is not null)
            .GroupBy(t => t.TransacaoPrincipalId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Valor));
        var principais = transacoes.Where(t => t.TransacaoPrincipalId is null).ToList();
        foreach (var p in principais)
            if (somaPartes.TryGetValue(p.Id, out var soma)) p.Valor += soma;
        return principais;
    }

    private static async Task<HashSet<int>> RecorrenciasVariaveisAsync(AppDbContext db) =>
        (await db.Recorrencias.AsNoTracking().Where(r => r.ValorVariavel).Select(r => r.Id).ToListAsync()).ToHashSet();
}
