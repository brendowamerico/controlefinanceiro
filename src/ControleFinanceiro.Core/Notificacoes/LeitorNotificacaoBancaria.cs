using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Notificacoes;

/// <summary>O que foi entendido de uma notificação de movimentação do banco.</summary>
/// <param name="Descricao">Estabelecimento ou pessoa (vazio se não deu para saber).</param>
/// <param name="FinalCartao">Os 4 últimos dígitos do cartão, quando a notificação informa.</param>
public sealed record MovimentacaoNotificada(decimal Valor, TipoTransacao Tipo, string Descricao, string? FinalCartao);

/// <summary>
/// Lê notificações de bancos e carteiras ("Compra de R$ 25,90 aprovada em PADARIA...", "Você recebeu um Pix de
/// R$ 150,00 de MARIA...") e devolve a movimentação. Não depende de um banco específico: procura um valor em reais e
/// uma palavra de movimentação; códigos de acesso, faturas, ofertas e avisos de limite são descartados.
/// </summary>
public static partial class LeitorNotificacaoBancaria
{
    private static readonly string[] PalavrasReceita =
    [
        "voce recebeu", "recebeu", "recebido", "recebida", "recebimento", "credito em conta", "creditado", "deposito",
        "estorno", "estornad", "reembolso", "devolucao", "devolvid",
    ];

    private static readonly string[] PalavrasDespesa =
    [
        "compra", "pagamento", "pagou", "pago", "paga ", "debito", "debitad", "enviado", "enviada", "enviou", "voce fez um pix",
        // "Você fez uma transação Pix de R$ ..." (Next), "Você fez uma transferência de R$ ...", "Você realizou um Pix de R$ ..."
        "voce fez uma trans", "voce realizou um pix", "voce realizou uma trans", "pix realizado", "pix efetuado",
        "transferiu", "transferencia realizada", "transferencia enviada", "saque", "sacou",
    ];

    /// <summary>Notificações que mencionam valores mas não são uma movimentação feita.</summary>
    private static readonly string[] Descartar =
    [
        "codigo", "senha", "token", "verificacao", "fatura fech", "fatura disponivel", "fatura vence", "fatura esta",
        "fatura do cartao fech", "vencimento", "vence hoje", "vence amanha", "oferta", "pre-aprovado", "pre aprovado",
        "emprestimo disponivel", "simule", "agendad", "programad", "nao autorizada", "recusad", "negad", "bloquead",
        "cashback disponivel", "investimento", "rendeu", "rendimento",
    ];

    public static MovimentacaoNotificada? Ler(string? titulo, string? texto)
    {
        var original = $"{titulo?.Trim()}. {texto?.Trim()}".Trim(' ', '.');
        if (original.Length == 0) return null;
        var normal = Normalizar(original);

        if (Descartar.Any(normal.Contains)) return null;

        var tipo = Tipo(normal);
        if (tipo is null) return null;

        var valor = Valor(original, normal);
        if (valor is null or <= 0) return null;

        var final = Final().Match(normal) is { Success: true } f ? f.Groups[1].Value : null;
        return new MovimentacaoNotificada(valor.Value, tipo.Value, Descricao(original, normal, tipo.Value), final);
    }

    /// <summary>Receita ou despesa: vale a palavra que aparece primeiro ("Pix recebido" × "compra estornada").</summary>
    private static TipoTransacao? Tipo(string normal)
    {
        static int Primeira(string texto, IEnumerable<string> palavras) =>
            palavras.Select(p => texto.IndexOf(p, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(int.MaxValue).Min();

        var receita = Primeira(normal, PalavrasReceita);
        var despesa = Primeira(normal, PalavrasDespesa);
        if (receita == int.MaxValue && despesa == int.MaxValue) return null;

        // Estorno/devolução de uma compra é dinheiro voltando, mesmo que "compra" venha antes.
        if (receita != int.MaxValue && (normal.Contains("estorn", StringComparison.Ordinal) || normal.Contains("devolu", StringComparison.Ordinal) ||
                                        normal.Contains("reembols", StringComparison.Ordinal)))
            return TipoTransacao.Receita;
        return receita < despesa ? TipoTransacao.Receita : TipoTransacao.Despesa;
    }

    /// <summary>O primeiro valor em reais que não seja limite nem saldo ("Limite disponível R$ 2.345,00").</summary>
    private static decimal? Valor(string original, string normal)
    {
        foreach (Match m in Dinheiro().Matches(original))
        {
            var antes = normal[Math.Max(0, m.Index - 28)..m.Index];
            if (antes.Contains("limite", StringComparison.Ordinal) || antes.Contains("saldo", StringComparison.Ordinal) ||
                antes.Contains("disponivel", StringComparison.Ordinal))
                continue;

            var inteiro = m.Groups[1].Value.Replace(".", string.Empty);
            var centavos = m.Groups[2].Success ? m.Groups[2].Value : "00";
            if (decimal.TryParse($"{inteiro}.{centavos}", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var valor))
                return valor;
        }

        return null;
    }

    private static string Descricao(string original, string normal, TipoTransacao tipo)
    {
        // Pix e transferências: a outra pessoa ("de MARIA" ao receber, "para JOÃO" ao enviar).
        var ehPix = normal.Contains("pix", StringComparison.Ordinal) || normal.Contains("transfer", StringComparison.Ordinal) ||
                    normal.Contains("ted", StringComparison.Ordinal) || normal.Contains("deposito", StringComparison.Ordinal);
        if (ehPix && Trecho(original, normal, tipo == TipoTransacao.Receita ? Remetente() : Destinatario()) is { } pessoa)
            return pessoa;

        return Trecho(original, normal, Estabelecimento()) ??
               Trecho(original, normal, Local()) ??
               Trecho(original, normal, DepoisDoValor()) ??
               Trecho(original, normal, tipo == TipoTransacao.Receita ? Remetente() : Destinatario()) ??
               (ehPix ? Trecho(original, normal, tipo == TipoTransacao.Receita ? Destinatario() : Remetente()) : null) ??
               string.Empty;
    }

    /// <summary>
    /// Descrição de quando a notificação não diz o lugar nem a pessoa ("Você recebeu uma transação Pix de R$ 150,00"):
    /// o tipo da movimentação, como "Pix recebido" ou "Compra no cartão".
    /// </summary>
    public static string Resumo(string? texto, TipoTransacao tipo)
    {
        var normal = Normalizar(texto ?? string.Empty);
        bool Tem(string palavra) => Regex.IsMatch(normal, $@"\b{palavra}");
        var receita = tipo == TipoTransacao.Receita;

        if (receita && (Tem("estorn") || Tem("devolu") || Tem("reembols"))) return "Estorno";
        if (Tem("pix")) return receita ? "Pix recebido" : "Pix enviado";
        if (Tem("transf") || Tem("ted\\b") || Tem("doc\\b")) return receita ? "Transferência recebida" : "Transferência enviada";
        if (receita) return Tem("deposito") ? "Depósito" : Tem("salario") ? "Salário" : "Recebimento";
        if (Tem("saque") || Tem("sacou")) return "Saque";
        if (Tem("boleto")) return "Pagamento de boleto";
        if (Tem("compra"))
            return Tem("debito") ? "Compra no débito" : Tem("credito") || Tem("cartao") ? "Compra no cartão" : "Compra";
        return Tem("pag") ? "Pagamento" : "Despesa";
    }

    /// <summary>O grupo "d" do padrão (achado no texto normalizado), recortado do texto original com a mesma posição.</summary>
    private static string? Trecho(string original, string normal, Regex padrao)
    {
        foreach (Match m in padrao.Matches(normal))
        {
            var g = m.Groups["d"];
            var trecho = Limpar(original.Substring(g.Index, g.Length));
            if (trecho.Length >= 2 && !char.IsDigit(trecho[0]) && !Generico().IsMatch(Normalizar(trecho))) return trecho;
        }

        return null;
    }

    private static string Limpar(string texto)
    {
        var limpo = Espacos().Replace(texto, " ").Trim(' ', '.', ',', ';', ':', '-', '!', '"', '\'', '*');
        return limpo.Length > 60 ? limpo[..60].TrimEnd() : limpo;
    }

    /// <summary>Minúsculas e sem acento, com o mesmo tamanho do original (as posições batem).</summary>
    public static string Normalizar(string texto)
    {
        var resultado = new StringBuilder(texto.Length);
        foreach (var c in texto)
        {
            if (char.IsSurrogate(c))
            {
                resultado.Append(c); // emoji: fica como está (e o tamanho continua o mesmo)
                continue;
            }

            var decomposto = c.ToString().Normalize(NormalizationForm.FormD);
            resultado.Append(char.ToLowerInvariant(decomposto.Length > 0 ? decomposto[0] : c));
        }

        return resultado.ToString();
    }

    // Fim do trecho: pontuação, outra informação da notificação ou o fim do texto.
    // Palavras inteiras levam \b; prefixos (aprovad-a/o) e "R$" não (depois de "$" não há fronteira de palavra).
    private const string Fim =
        @"(?=\s*(?:[.,;!|()\n]|\s-\s|$|\s(?:(?:para o|para a|com o|com seu|com sua|no cartao|cartao|final|foi|no valor|no dia|hoje|ontem|valor|via)\b" +
        @"|em \d|as \d|de r\$|r\$|realizad|aprovad|confirmad|efetuad|concluid)))";

    [GeneratedRegex(@"r\$\s*-?\s*(\d{1,3}(?:\.\d{3})+|\d+)(?:,(\d{2}))?", RegexOptions.IgnoreCase)]
    private static partial Regex Dinheiro();

    [GeneratedRegex(@"(?:final|finalizado em|terminado em|terminad[oa] em|\*{2,}|•{2,})\s*(\d{4})\b")]
    private static partial Regex Final();

    [GeneratedRegex(@"(?:estabelecimento|na loja|no comercio|no comerciante|lojista)\s*:?\s+(?<d>.+?)" + Fim)]
    private static partial Regex Estabelecimento();

    // "no débito em LOJA", "no crédito em LOJA": o lugar é o que vem depois (não "débito em LOJA").
    [GeneratedRegex(@"\b(?:em|no|na|com)\s+(?!(?:debito|credito)\b)(?<d>(?!\d)(?!r\$)[^\s].+?)" + Fim)]
    private static partial Regex Local();

    [GeneratedRegex(@"r\$\s*[\d.,]+\s+-\s+(?<d>.+?)" + Fim)]
    private static partial Regex DepoisDoValor();

    [GeneratedRegex(@"\b(?:de|do|da)\s+(?<d>(?!r\$)(?!\d)[^\s].+?)" + Fim)]
    private static partial Regex Remetente();

    [GeneratedRegex(@"\b(?:para|pra)\s+(?<d>(?!r\$)(?!\d)(?!o cartao)(?!a conta)(?!seu )(?!sua )[^\s].+?)" + Fim)]
    private static partial Regex Destinatario();

    /// <summary>Trechos que não são nome de nada ("o cartão", "sua conta", "um pix").</summary>
    [GeneratedRegex(@"^(?:o|a|os|as|um|uma|seu|sua|voce|sua conta|seu cartao|cartao|conta|debito|credito|pix|transferencia|compra|pagamento|valor|aprovad[ao]|realizad[ao])\b(?:\s+(?:cartao|conta|pix|credito|debito|final))?$")]
    private static partial Regex Generico();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacos();
}
