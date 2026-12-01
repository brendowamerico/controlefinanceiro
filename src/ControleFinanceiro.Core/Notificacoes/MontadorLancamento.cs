using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Servicos;

namespace ControleFinanceiro.Core.Notificacoes;

/// <summary>O que foi lido de uma notificação de banco (e de qual app veio).</summary>
public sealed record DadosNotificacao(decimal Valor, TipoTransacao Tipo, string Descricao, string App, DateTime RecebidaEm, string? FinalCartao);

/// <summary>
/// Monta a transação de uma movimentação avisada por um banco marcado como confiável, do mesmo jeito que o "Lançar"
/// da tela: o cartão pelo final (quando a notificação traz) ou a conta/cartão usado da última vez com esse app, e a
/// categoria sugerida pelas palavras-chave. Sem saber onde lançar, devolve nulo e a movimentação fica para conferir.
/// </summary>
public static class MontadorLancamento
{
    public static Transacao? Montar(
        DadosNotificacao dados,
        IReadOnlyList<CartaoCredito> cartoes,
        IReadOnlyList<Conta> contas,
        int? contaLembrada,
        int? cartaoLembrado,
        IReadOnlyList<Categoria> categorias)
    {
        if (dados.Valor <= 0) return null;

        int? contaId = null, cartaoId = null;
        if (dados.FinalCartao is { Length: > 0 } final && cartoes.FirstOrDefault(c => c.Ativo && c.Final == final) is { } peloFinal)
            cartaoId = peloFinal.Id;
        else if (cartaoLembrado is { } c && cartoes.Any(x => x.Id == c && x.Ativo))
            cartaoId = c;
        else if (contaLembrada is { } conta && contas.Any(x => x.Id == conta && x.Ativa))
            contaId = conta;
        else
            return null;

        var descricao = dados.Descricao.Trim().Length > 0 ? dados.Descricao.Trim() : dados.App;
        var sugestao = new Categorizador(categorias).Sugerir(descricao, dados.Tipo);
        return new Transacao
        {
            Data = DateOnly.FromDateTime(dados.RecebidaEm),
            Descricao = descricao,
            Valor = dados.Valor,
            Tipo = dados.Tipo,
            Situacao = SituacaoTransacao.Efetivada,
            ContaId = contaId,
            CartaoCreditoId = cartaoId,
            CategoriaId = sugestao?.CategoriaId,
            SubcategoriaId = sugestao?.SubcategoriaId,
            Observacao = $"Lançado automaticamente pela notificação do {dados.App}",
        };
    }
}
