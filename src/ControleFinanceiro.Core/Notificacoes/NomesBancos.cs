namespace ControleFinanceiro.Core.Notificacoes;

/// <summary>
/// Nome do banco para mostrar na tela. O Android às vezes não informa o nome do app (só o pacote, como
/// "br.com.bradesco.next"); aqui o pacote vira um nome legível.
/// </summary>
public static class NomesBancos
{
    private static readonly Dictionary<string, string> Conhecidos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["br.com.bradesco.next"] = "Next",
        ["com.bradesco"] = "Bradesco",
        ["br.com.bradesco"] = "Bradesco",
        ["com.nu.production"] = "Nubank",
        ["br.com.intermedium"] = "Inter",
        ["com.itau"] = "Itaú",
        ["com.itau.iti"] = "iti",
        ["br.com.itau.personnalite"] = "Itaú Personnalité",
        ["br.com.bb.android"] = "Banco do Brasil",
        ["br.com.gabba.caixa"] = "Caixa",
        ["br.gov.caixa.tem"] = "Caixa Tem",
        ["com.santander.app"] = "Santander",
        ["br.com.santander.way"] = "Santander Way",
        ["com.c6bank.app"] = "C6 Bank",
        ["br.com.uol.ps.myaccount"] = "PagBank",
        ["com.picpay"] = "PicPay",
        ["com.mercadopago.wallet"] = "Mercado Pago",
        ["br.com.original.bank"] = "Original",
        ["br.com.neon"] = "Neon",
        ["com.neon"] = "Neon",
        ["br.com.btgpactual.banking"] = "BTG Pactual",
        ["br.com.xp.carteira"] = "XP",
        ["com.sicredi.mobile"] = "Sicredi",
        ["br.com.sicoob.app"] = "Sicoob",
        ["com.will.bank"] = "will bank",
        ["br.com.banrisul"] = "Banrisul",
    };

    /// <summary>Segmentos de pacote que não dizem nada do banco ("com.nu.production", "br.com.x.android").</summary>
    private static readonly HashSet<string> Genericos =
        new(StringComparer.OrdinalIgnoreCase) { "br", "com", "android", "app", "apps", "mobile", "production", "prod", "bank", "banking", "wallet", "client" };

    /// <summary>O nome que o Android deu, se for um nome; senão, um nome tirado do pacote.</summary>
    public static string Amigavel(string pacote, string? nome)
    {
        if (!string.IsNullOrWhiteSpace(nome) && !PareceUmPacote(nome, pacote)) return nome.Trim();
        if (Conhecidos.TryGetValue(pacote, out var conhecido)) return conhecido;

        var segmento = pacote.Split('.', StringSplitOptions.RemoveEmptyEntries).Reverse().FirstOrDefault(s => !Genericos.Contains(s));
        return segmento is { Length: > 0 } ? char.ToUpperInvariant(segmento[0]) + segmento[1..] : pacote;
    }

    private static bool PareceUmPacote(string nome, string pacote) =>
        nome.Trim().Equals(pacote, StringComparison.OrdinalIgnoreCase) || (nome.Contains('.') && !nome.Contains(' ') && nome.Count(c => c == '.') >= 2);
}
