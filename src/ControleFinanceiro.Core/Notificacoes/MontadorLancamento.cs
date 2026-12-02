using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Servicos;

namespace ControleFinanceiro.Core.Notificacoes;

/// <summary>O que foi lido de uma notificação de banco (e de qual app veio). <paramref name="Texto"/>: o texto inteiro.</summary>
public sealed record DadosNotificacao(
    decimal Valor, TipoTransacao Tipo, string Descricao, string App, DateTime RecebidaEm, string? FinalCartao, string Texto = "");

/// <summary>De onde a movimentação sai (ou para onde entra), pelo texto da notificação.</summary>
public enum NaturezaMovimentacao { Indefinida, Conta, Cartao }

/// <summary>
/// Monta a transação de uma movimentação avisada por um banco marcado como confiável, do mesmo jeito que o "Lançar"
/// da tela: o cartão pelo final (quando a notificação traz) ou a conta/cartão usado da última vez com esse app, e a
/// categoria sugerida pelas palavras-chave. Sem saber onde lançar, devolve nulo e a movimentação fica para conferir.
/// </summary>
public static partial class MontadorLancamento
{
    // Débito, Pix, transferências, boletos, saques e recebimentos mexem na conta (mesmo com o final do cartão de débito).
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(debito|pix|transferencia|transf|ted|doc|boleto|saque|deposito|salario|recebeu|recebido|recebimento)\b")]
    private static partial System.Text.RegularExpressions.Regex PalavrasConta();

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(compra|credito|cartao)\b")]
    private static partial System.Text.RegularExpressions.Regex PalavrasCartao();

    /// <summary>Conta, cartão ou indefinida, pelo texto (sem acento e em minúsculas) e pelo final do cartão.</summary>
    public static NaturezaMovimentacao Natureza(string? texto, string? finalCartao)
    {
        var normalizado = LeitorNotificacaoBancaria.Normalizar(texto ?? string.Empty);
        if (PalavrasConta().IsMatch(normalizado)) return NaturezaMovimentacao.Conta;
        if (finalCartao is { Length: > 0 } || PalavrasCartao().IsMatch(normalizado)) return NaturezaMovimentacao.Cartao;
        return NaturezaMovimentacao.Indefinida;
    }

    /// <summary>
    /// Conta ou cartão da movimentação. Cartão: pelo final, senão o último cartão usado com esse banco. Conta: a última
    /// conta usada com esse banco. Indefinida: o único destino conhecido; com conta e cartão conhecidos, nulo (conferir).
    /// </summary>
    public static (int? ContaId, int? CartaoId)? EscolherOrigem(
        DadosNotificacao dados, IReadOnlyList<CartaoCredito> cartoes, IReadOnlyList<Conta> contas, int? contaLembrada, int? cartaoLembrado)
    {
        int? cartaoValido = cartaoLembrado is { } c && cartoes.Any(x => x.Id == c && x.Ativo) ? c : null;
        int? contaValida = contaLembrada is { } conta && contas.Any(x => x.Id == conta && x.Ativa) ? conta : null;

        switch (Natureza($"{dados.Texto} {dados.Descricao}", dados.FinalCartao))
        {
            case NaturezaMovimentacao.Cartao:
                if (dados.FinalCartao is { Length: > 0 } final && cartoes.FirstOrDefault(x => x.Ativo && x.Final == final) is { } peloFinal)
                    return (null, peloFinal.Id);
                // Final desconhecido (cartão virtual, por exemplo): o último cartão usado com esse banco.
                if (cartaoValido is { } cartao) return (null, cartao);
                // Final de cartão que o app não conhece e nenhum cartão desse banco: melhor conferir.
                if (dados.FinalCartao is { Length: > 0 }) return null;
                // Banco usado só com conta: "compra aprovada" sem final costuma ser no débito.
                return contaValida is { } contaDoDebito ? (contaDoDebito, null) : null;
            case NaturezaMovimentacao.Conta:
                return contaValida is { } daConta ? (daConta, null) : null;
            default:
                if (contaValida is not null && cartaoValido is not null) return null;
                if (contaValida is { } soConta) return (soConta, null);
                return cartaoValido is { } soCartao ? (null, soCartao) : null;
        }
    }

    /// <summary>
    /// O lugar ou a pessoa lidos da notificação; quando o banco não informa (o Next manda só "Você recebeu uma transação
    /// Pix de R$ 150,00"), o tipo da movimentação e o banco: "Pix recebido - Next".
    /// </summary>
    public static string Descricao(DadosNotificacao dados) =>
        dados.Descricao.Trim() is { Length: > 0 } lida ? lida : $"{LeitorNotificacaoBancaria.Resumo(dados.Texto, dados.Tipo)} - {dados.App}";

    public static Transacao? Montar(
        DadosNotificacao dados,
        IReadOnlyList<CartaoCredito> cartoes,
        IReadOnlyList<Conta> contas,
        int? contaLembrada,
        int? cartaoLembrado,
        IReadOnlyList<Categoria> categorias)
    {
        if (dados.Valor <= 0) return null;
        if (EscolherOrigem(dados, cartoes, contas, contaLembrada, cartaoLembrado) is not { } origem) return null;
        var (contaId, cartaoId) = origem;

        var descricao = Descricao(dados);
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
