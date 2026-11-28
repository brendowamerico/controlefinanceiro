using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Regras da conferência da fatura de cartão: encontrar a compra já lançada no cartão (à mão, por recorrência ou como
/// parcela futura de uma fatura anterior), conciliá-la, criar a compra nova com as parcelas futuras e desfazer.
/// </summary>
internal static class ConciliacaoFatura
{
    /// <summary>Diferença aceita no valor de uma parcela: bancos e o aplicativo arredondam a divisão de formas diferentes.</summary>
    private const decimal ToleranciaParcela = 0.10m;

    /// <summary>
    /// Procura no cartão a compra correspondente ao lançamento da fatura. Parcela: mesmo número, mesmo total e valor
    /// (com tolerância de arredondamento), a do mês da fatura primeiro. À vista: mesmo valor até 5 dias de diferença na data,
    /// ou recorrência de valor variável da mesma categoria sugerida.
    /// </summary>
    public static Transacao? LocalizarCorrespondente(List<Transacao> candidatas, HashSet<int> usadas, HashSet<int> recorrenciasVariaveis,
        LancamentoExtrato lancamento, TipoTransacao tipo, int? categoriaSugerida, DateOnly mesFatura)
    {
        var valor = Math.Abs(lancamento.Valor);
        var livres = candidatas.Where(c => !usadas.Contains(c.Id) && c.Tipo == tipo).ToList();

        if (lancamento is { Parcela: { } parcela, TotalParcelas: { } total })
        {
            var mesma = livres
                .Where(c => c.Parcela == parcela && c.TotalParcelas == total && Math.Abs(c.Valor - valor) <= ToleranciaParcela)
                .OrderBy(c => c.MesFatura == mesFatura ? 0 : 1)
                .ThenBy(c => Math.Abs(c.Valor - valor))
                .ThenBy(c => Math.Abs(c.Data.DayNumber - lancamento.Data.DayNumber))
                .FirstOrDefault();
            if (mesma is not null) return mesma;
        }

        var proximas = livres
            .Where(c => Math.Abs(c.Data.DayNumber - lancamento.Data.DayNumber) <= ConciliacaoExtrato.JanelaConciliacaoDias)
            .Where(c => lancamento.Parcela is null || c.Parcela is null)
            .OrderBy(c => c.MesFatura == mesFatura ? 0 : 1)
            .ThenBy(c => Math.Abs(c.Data.DayNumber - lancamento.Data.DayNumber))
            .ToList();

        return proximas.FirstOrDefault(c => c.Valor == valor)
               ?? proximas.FirstOrDefault(c =>
                   c.RecorrenciaId is { } recorrenciaId && recorrenciasVariaveis.Contains(recorrenciaId) &&
                   c.CategoriaId is not null && c.CategoriaId == categoriaSugerida);
    }

    /// <summary>
    /// Confirma a compra do cartão com os dados da fatura e a coloca no mês da fatura importada. Guarda no item
    /// data, valor, situação e mês anteriores, para a aprovação poder ser desfeita.
    /// </summary>
    public static async Task ConciliarAsync(AppDbContext db, Transacao existente, ItemImportacao item, Importacao importacao)
    {
        var partes = await db.Transacoes.Where(t => t.TransacaoPrincipalId == existente.Id).ToListAsync();

        item.DataAntesDaConciliacao = existente.Data;
        item.ValorAntesDaConciliacao = existente.Valor;
        item.SituacaoAntesDaConciliacao = existente.Situacao;
        item.MesFaturaAntesDaConciliacao = existente.MesFatura;

        existente.Situacao = SituacaoTransacao.Conciliada;
        // Numa parcela a fatura costuma mostrar a data da compra original; a data da parcela lançada fica como está.
        if (item.Parcela is null) existente.Data = item.Data;
        existente.MesFatura = importacao.MesFatura;
        if (partes.Count == 0) existente.Valor = Math.Abs(item.Valor);
        existente.Documento ??= item.Documento;
        existente.ChaveImportacao = item.Chave;
        existente.ImportacaoId = importacao.Id;
        if (existente.CategoriaId is null)
        {
            existente.CategoriaId = item.CategoriaId;
            existente.SubcategoriaId = item.SubcategoriaId;
        }

        foreach (var parte in partes)
        {
            parte.Situacao = SituacaoTransacao.Conciliada;
            parte.Data = existente.Data;
            parte.MesFatura = existente.MesFatura;
        }

        item.TransacaoId = existente.Id;
    }

    /// <summary>Compra nova no cartão, já no mês da fatura importada. Numa parcela, a descrição leva "(3/10)", como no lançamento manual.</summary>
    public static Transacao CriarTransacao(ItemImportacao item, Importacao importacao, CartaoCredito cartao) => new()
    {
        Data = DataDaParcela(item, importacao, cartao),
        Descricao = DescricaoDaParcela(item.Descricao, item.Parcela, item.TotalParcelas),
        Valor = Math.Abs(item.Valor),
        Tipo = item.Tipo,
        Situacao = SituacaoTransacao.Conciliada,
        CategoriaId = item.CategoriaId,
        SubcategoriaId = item.SubcategoriaId,
        CartaoCreditoId = cartao.Id,
        MesFatura = importacao.MesFatura,
        Parcela = item.Parcela,
        TotalParcelas = item.TotalParcelas,
        Documento = item.Documento,
        ChaveImportacao = item.Chave,
        ImportacaoId = importacao.Id,
    };

    /// <summary>
    /// Lança as parcelas que ainda virão (da seguinte até a última), uma por fatura, para aparecerem nas faturas
    /// futuras e na previsão. Não duplica parcela que já exista no cartão. A próxima fatura importada as confirma.
    /// </summary>
    public static async Task LancarParcelasFuturasAsync(AppDbContext db, Transacao compra, ItemImportacao item, Importacao importacao)
    {
        if (item is not { Parcela: { } parcela, TotalParcelas: { } total } || parcela >= total || importacao.MesFatura is not { } mes) return;

        var ultimoMes = mes.AddMonths(total - parcela + 1);
        var existentes = await db.Transacoes.AsNoTracking()
            .Where(t => t.CartaoCreditoId == compra.CartaoCreditoId && t.TotalParcelas == total && t.Tipo == compra.Tipo &&
                        t.MesFatura > mes && t.MesFatura <= ultimoMes)
            .Select(t => new { t.Parcela, t.Valor })
            .ToListAsync();

        for (var numero = parcela + 1; numero <= total; numero++)
        {
            if (existentes.Any(e => e.Parcela == numero && Math.Abs(e.Valor - compra.Valor) <= ToleranciaParcela)) continue;

            var meses = numero - parcela;
            db.Transacoes.Add(new Transacao
            {
                Data = compra.Data.AddMonths(meses),
                Descricao = DescricaoDaParcela(item.Descricao, numero, total),
                Valor = compra.Valor,
                Tipo = compra.Tipo,
                Situacao = SituacaoTransacao.Efetivada,
                CategoriaId = compra.CategoriaId,
                SubcategoriaId = compra.SubcategoriaId,
                CartaoCreditoId = compra.CartaoCreditoId,
                MesFatura = mes.AddMonths(meses),
                Parcela = numero,
                TotalParcelas = total,
                ImportacaoId = importacao.Id,
                ItemImportacaoOrigemId = item.Id,
            });
        }
    }

    /// <summary>
    /// Data da compra lançada: à vista, a da fatura. Na parcela, a data da compra original mais os meses da parcela
    /// (como no parcelamento manual) — a menos que isso passe do vencimento, sinal de que a fatura já mostra a data da parcela.
    /// </summary>
    private static DateOnly DataDaParcela(ItemImportacao item, Importacao importacao, CartaoCredito cartao)
    {
        if (item.Parcela is not { } parcela || parcela <= 1 || importacao.MesFatura is not { } mes) return item.Data;
        var deslocada = item.Data.AddMonths(parcela - 1);
        return deslocada <= cartao.CalcularVencimento(mes) ? deslocada : item.Data;
    }

    private static string DescricaoDaParcela(string descricao, int? parcela, int? total)
    {
        var texto = descricao.Trim();
        if (parcela is null || total is null) return texto;
        var (semParcela, _, _) = FaturaCartao.SepararParcela(texto);
        var resultado = $"{semParcela} ({parcela}/{total})";
        return resultado.Length <= 250 ? resultado : resultado[^250..];
    }
}
