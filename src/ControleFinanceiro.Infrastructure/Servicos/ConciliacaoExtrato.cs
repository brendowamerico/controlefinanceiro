using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Servicos;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Regras da conferência do extrato: encontrar o lançamento pendente correspondente, conciliá-lo, aprender a categoria
/// escolhida e desfazer tudo isso quando o usuário devolve um item aprovado para pendente.
/// </summary>
internal static class ConciliacaoExtrato
{
    /// <summary>Diferença máxima de dias para considerar um lançamento manual pendente como o mesmo do extrato.</summary>
    public const int JanelaConciliacaoDias = 5;

    /// <summary>
    /// Procura o lançamento pendente (manual ou de recorrência) que corresponde ao do extrato, na janela de dias:
    /// primeiro pelo mesmo valor; depois, entre as recorrências de valor variável, pela mesma categoria sugerida.
    /// </summary>
    public static Transacao? LocalizarCorrespondente(List<Transacao> pendentes, HashSet<int> usadas, HashSet<int> recorrenciasVariaveis,
        LancamentoExtrato lancamento, TipoTransacao tipo, int? categoriaSugerida)
    {
        var candidatas = pendentes
            .Where(p => !usadas.Contains(p.Id) && p.Tipo == tipo)
            .Select(p => new { p, Distancia = Math.Abs(p.Data.DayNumber - lancamento.Data.DayNumber) })
            .Where(x => x.Distancia <= JanelaConciliacaoDias)
            .OrderBy(x => x.Distancia)
            .Select(x => x.p)
            .ToList();

        var valor = Math.Abs(lancamento.Valor);
        return candidatas.FirstOrDefault(p => p.Valor == valor)
               ?? candidatas.FirstOrDefault(p =>
                   p.RecorrenciaId is { } recorrenciaId && recorrenciasVariaveis.Contains(recorrenciaId) &&
                   p.CategoriaId is not null && p.CategoriaId == categoriaSugerida);
    }

    /// <summary>
    /// Confirma o lançamento pendente com os dados do extrato, guardando no item a data e o valor anteriores
    /// para que a aprovação possa ser desfeita sem perder o que o usuário tinha lançado.
    /// </summary>
    public static async Task ConciliarAsync(AppDbContext db, Transacao existente, ItemImportacao item, int importacaoId)
    {
        var partes = await db.Transacoes.Where(t => t.TransacaoPrincipalId == existente.Id).ToListAsync();

        item.DataAntesDaConciliacao = existente.Data;
        item.ValorAntesDaConciliacao = existente.Valor;
        item.SituacaoAntesDaConciliacao = existente.Situacao; // transferência efetivada volta efetivada ao desfazer

        existente.Situacao = SituacaoTransacao.Conciliada;
        existente.Data = item.Data;
        // Recorrência de valor variável: vale o valor do extrato. Numa transação dividida, as partes já somam o valor.
        if (partes.Count == 0) existente.Valor = Math.Abs(item.Valor);
        existente.Documento ??= item.Documento;
        existente.ChaveImportacao = item.Chave;
        existente.ImportacaoId = importacaoId;
        if (existente.CategoriaId is null)
        {
            existente.CategoriaId = item.CategoriaId;
            existente.SubcategoriaId = item.SubcategoriaId;
        }

        foreach (var parte in partes)
        {
            parte.Situacao = SituacaoTransacao.Conciliada;
            parte.Data = item.Data;
        }

        item.TransacaoId = existente.Id;
    }

    /// <summary>
    /// Desfaz a aprovação de um item: a transação criada pela importação é excluída (com as partes, se foi dividida);
    /// um lançamento manual conciliado volta a ficar pendente com a data e o valor de antes, e continua vinculado ao item
    /// para ser conciliado de novo. O termo que a aprovação ensinou à categoria também é removido.
    /// </summary>
    public static async Task DesfazerAprovacaoAsync(AppDbContext db, ItemImportacao item, IReadOnlyList<Categoria> categorias)
    {
        if (item.TransacaoId is { } transacaoId &&
            await db.Transacoes.FirstOrDefaultAsync(t => t.Id == transacaoId) is { } transacao)
        {
            if (item.TransacaoCorrespondenteId == transacao.Id)
            {
                // Na fatura de cartão o lançamento conciliado podia estar efetivado; no extrato, sempre pendente.
                transacao.Situacao = item.SituacaoAntesDaConciliacao ?? SituacaoTransacao.Pendente;
                transacao.ChaveImportacao = null;
                transacao.ImportacaoId = null;
                if (item.DataAntesDaConciliacao is { } data) transacao.Data = data;
                if (item.ValorAntesDaConciliacao is { } valor) transacao.Valor = valor;
                if (item.MesFaturaAntesDaConciliacao is { } mes) transacao.MesFatura = mes;

                foreach (var parte in await db.Transacoes.Where(t => t.TransacaoPrincipalId == transacao.Id).ToListAsync())
                {
                    parte.Situacao = transacao.Situacao;
                    parte.Data = transacao.Data;
                    parte.MesFatura = transacao.MesFatura;
                }
            }
            else
            {
                db.Transacoes.Remove(transacao);
                // Parcelas futuras lançadas por esta aprovação, desde que nenhuma fatura posterior as tenha confirmado.
                db.Transacoes.RemoveRange(await db.Transacoes
                    .Where(t => t.ItemImportacaoOrigemId == item.Id && t.ChaveImportacao == null)
                    .ToListAsync());
            }
        }

        EsquecerTermo(item, categorias);
        item.DataAntesDaConciliacao = null;
        item.ValorAntesDaConciliacao = null;
        item.SituacaoAntesDaConciliacao = null;
        item.MesFaturaAntesDaConciliacao = null;
        item.TransacaoId = null;
        item.Status = StatusItemImportacao.Pendente;
    }

    /// <summary>
    /// Se o usuário escolheu uma categoria/subcategoria diferente da sugerida, o favorecido/estabelecimento
    /// passa a ser palavra-chave dela (da subcategoria, quando escolhida) — as próximas importações já virão classificadas.
    /// O termo fica registrado no item, para ser removido se a aprovação for desfeita.
    /// </summary>
    public static void Aprender(IReadOnlyList<Categoria> categorias, Categorizador categorizador, ItemImportacao item)
    {
        if (item.CategoriaId is not { } categoriaId || string.IsNullOrWhiteSpace(item.Complemento)) return;

        var sugestao = categorizador.Sugerir(string.IsNullOrWhiteSpace(item.DescricaoOriginal) ? item.Descricao : item.DescricaoOriginal, item.Tipo);
        if (sugestao?.CategoriaId == categoriaId && sugestao.SubcategoriaId == item.SubcategoriaId) return;

        var categoria = categorias.FirstOrDefault(c => c.Id == categoriaId);
        if (categoria is null || categoria.Sistema) return;

        var subcategoria = item.SubcategoriaId is { } subId ? categoria.Subcategorias.FirstOrDefault(s => s.Id == subId) : null;
        if (subcategoria is not null)
        {
            if (Categorizador.ContemTermo(subcategoria.PalavrasChave, item.Complemento)) return;
            subcategoria.PalavrasChave = Categorizador.AdicionarTermo(subcategoria.PalavrasChave, item.Complemento);
            Registrar(item, categoria.Id, subcategoria.Id, subcategoria.PalavrasChave);
        }
        else if (sugestao?.CategoriaId != categoriaId)
        {
            if (Categorizador.ContemTermo(categoria.PalavrasChave, item.Complemento)) return;
            categoria.PalavrasChave = Categorizador.AdicionarTermo(categoria.PalavrasChave, item.Complemento);
            Registrar(item, categoria.Id, null, categoria.PalavrasChave);
        }
    }

    private static void Registrar(ItemImportacao item, int categoriaId, int? subcategoriaId, string palavrasAtualizadas)
    {
        // AdicionarTermo ignora termos curtos demais; só registra o que de fato entrou na lista.
        if (!Categorizador.ContemTermo(palavrasAtualizadas, item.Complemento!)) return;
        item.TermoAprendido = item.Complemento;
        item.TermoAprendidoCategoriaId = categoriaId;
        item.TermoAprendidoSubcategoriaId = subcategoriaId;
    }

    private static void EsquecerTermo(ItemImportacao item, IReadOnlyList<Categoria> categorias)
    {
        if (item.TermoAprendido is { } termo && categorias.FirstOrDefault(c => c.Id == item.TermoAprendidoCategoriaId) is { } categoria)
        {
            if (item.TermoAprendidoSubcategoriaId is { } subId)
            {
                if (categoria.Subcategorias.FirstOrDefault(s => s.Id == subId) is { } subcategoria)
                    subcategoria.PalavrasChave = Categorizador.RemoverTermo(subcategoria.PalavrasChave, termo);
            }
            else
            {
                categoria.PalavrasChave = Categorizador.RemoverTermo(categoria.PalavrasChave, termo);
            }
        }

        item.TermoAprendido = null;
        item.TermoAprendidoCategoriaId = null;
        item.TermoAprendidoSubcategoriaId = null;
    }
}
