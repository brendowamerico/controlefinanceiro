using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Dados;

public static class InicializadorBanco
{
    public const string NomeCategoriaPagamentoFatura = "Pagamento de Fatura";

    // Categorias de movimentação interna (também criadas pela migração MovimentacoesInternas em bancos existentes).
    public const string NomeAplicacoes = "Aplicações em Investimento";
    public const string NomeResgates = "Resgates de Investimento";
    public const string NomeTransferenciaEntreContas = "Transferência entre Contas";
    public const string CorInvestimentos = "#7C3AED";
    public const string PalavrasAplicacoes = "APLIC.INVEST; APLICACAO INVEST";
    public const string PalavrasResgates = "RESGATE INVEST; RESG.AUTOM.INVEST";

    /// <summary>
    /// Aplica as migrações pendentes e cria as categorias padrão num banco novo.
    /// Com <paramref name="backup"/>, um banco que já tem dados é copiado antes de qualquer migração.
    /// </summary>
    public static async Task InicializarAsync(IDbContextFactory<AppDbContext> fabrica, IBackupService? backup = null)
    {
        await using var db = await fabrica.CreateDbContextAsync();

        if (backup is not null &&
            (await db.Database.GetAppliedMigrationsAsync()).Any() &&
            (await db.Database.GetPendingMigrationsAsync()).Any())
        {
            await backup.CriarAsync(TipoBackup.AntesDaAtualizacao);
        }

        await db.Database.MigrateAsync();
        await Sincronizacao.GatilhosSincronizacao.InstalarAsync(db);

        if (!await db.Categorias.AnyAsync())
        {
            db.Categorias.AddRange(CategoriasPadrao());
            await db.SaveChangesAsync();
        }
    }

    private static IEnumerable<Categoria> CategoriasPadrao()
    {
        Categoria D(string nome, string cor, string palavras, bool sistema = false, bool interna = false) =>
            new() { Nome = nome, Tipo = TipoTransacao.Despesa, Cor = cor, PalavrasChave = palavras, Sistema = sistema, MovimentacaoInterna = interna };

        Categoria R(string nome, string cor, string palavras, bool interna = false) =>
            new() { Nome = nome, Tipo = TipoTransacao.Receita, Cor = cor, PalavrasChave = palavras, MovimentacaoInterna = interna };

        var categorias = new List<Categoria>
        {
            D("Mercado", "#16A34A", "SUPERMERCADO; MERCADO; ATACADAO; ASSAI; ACOUGUE; HORTIFRUTI; PANIFICADORA; PADARIA; PAES; DISTRIBUIDOR"),
            D("Restaurantes e Lanches", "#F97316", "RESTAURANTE; LANCHONETE; LANCHES; ESPETINHO; CHURRASC; COXINHA; PIZZA; IFOOD; BURGER; JANTINHA; SORVETERIA"),
            D("Transporte", "#0EA5E9", "POSTO; AUTO POSTO; COMBUSTIVEL; UBER; ESTACIONAMENTO; PEDAGIO"),
            D("Moradia", "#8B5CF6", "ALUGUEL; CONDOMINIO; EQUATORIAL; ENERGIA; SANEAMENTO; MATERIAIS DE CON"),
            D("Internet e Telefone", "#06B6D4", "INTERNET; TELECOM; CLARO; VIVO; TIM CELULAR"),
            D("Assinaturas", "#E11D48", "NETFLIX; SPOTIFY; AMAZON PRIME; DISNEY; YOUTUBE; APPLE.COM; GOOGLE; ASSINY"),
            D("Saúde", "#EF4444", "DROGARIA; FARMACIA; DROGASIL; HOSPITAL; CLINICA; LABORATORIO"),
            D("Compras", "#EC4899", "LOJA; MAGAZINE; SHOPEE; MERCADOLIVRE; UTILIDADES; PAPELARIA; COMERCIAL"),
            D("Educação", "#6366F1", "ESCOLA; CURSO; FACULDADE; LIVRARIA"),
            D("Lazer", "#F59E0B", "CINEMA; INGRESSO; SHOW; TEATRO"),
            D("Transferências Enviadas", "#64748B", "PIX ENVIADO; TED ENVIADA; DOC ENVIADO; TRANSFERENCIA ENVIADA"),
            D("Taxas e Tarifas", "#78716C", "TARIFA; IOF; JUROS; ANUIDADE; CESTA"),
            D("Outras Despesas", "#94A3B8", "PIX QR CODE"),
            D(NomeCategoriaPagamentoFatura, "#475569", string.Empty, sistema: true),

            // Movimentações internas: mexem no saldo, mas não são receita nem despesa.
            D(NomeAplicacoes, CorInvestimentos, PalavrasAplicacoes, interna: true),
            D(NomeTransferenciaEntreContas, "#64748B", string.Empty, interna: true),

            R("Salário", "#16A34A", "SALARIO; PROVENTOS; FOLHA PAGAMENTO"),
            R("Transferências Recebidas", "#0EA5E9", "PIX RECEBIDO; TED RECEBIDA; TRANSFERENCIA RECEBIDA"),
            R("Rendimentos", "#8B5CF6", "RENDIMENTO; RENTAB"),
            R("Vendas e Serviços", "#F59E0B", string.Empty),
            R("Outras Receitas", "#94A3B8", "ESTORNO; DEVOLUCAO"),
            R(NomeResgates, CorInvestimentos, PalavrasResgates, interna: true),
            R(NomeTransferenciaEntreContas, "#64748B", string.Empty, interna: true),
        };

        foreach (var (nomeCategoria, nome, palavras) in SubcategoriasPadrao)
            categorias.First(c => c.Tipo == TipoTransacao.Despesa && c.Nome == nomeCategoria)
                .Subcategorias.Add(new Subcategoria { Nome = nome, PalavrasChave = palavras });

        return categorias;
    }

    /// <summary>Subcategorias iniciais (categoria de despesa, nome, palavras-chave).</summary>
    public static readonly IReadOnlyList<(string Categoria, string Nome, string PalavrasChave)> SubcategoriasPadrao =
    [
        ("Mercado", "Supermercado", "SUPERMERCADO; MERCADO; ATACADAO; ASSAI"),
        ("Mercado", "Padaria", "PANIFICADORA; PADARIA; PAES"),
        ("Mercado", "Açougue", "ACOUGUE"),
        ("Mercado", "Hortifruti", "HORTIFRUTI"),
        ("Restaurantes e Lanches", "Restaurantes", "RESTAURANTE; CHURRASC; ESPETINHO; JANTINHA"),
        ("Restaurantes e Lanches", "Lanches", "LANCHONETE; LANCHES; COXINHA; BURGER; PIZZA; SORVETERIA"),
        ("Restaurantes e Lanches", "Delivery", "IFOOD"),
        ("Transporte", "Combustível", "POSTO; AUTO POSTO; COMBUSTIVEL"),
        ("Transporte", "Aplicativos", "UBER"),
        ("Transporte", "Estacionamento e Pedágio", "ESTACIONAMENTO; PEDAGIO"),
        ("Moradia", "Aluguel", "ALUGUEL"),
        ("Moradia", "Condomínio", "CONDOMINIO"),
        ("Moradia", "Energia", "EQUATORIAL; ENERGIA"),
        ("Moradia", "Água", "SANEAMENTO"),
        ("Moradia", "Manutenção", "MATERIAIS DE CON; MATERIAL DE CONSTRUCAO"),
        ("Internet e Telefone", "Internet", "INTERNET"),
        ("Internet e Telefone", "Celular", "CLARO; VIVO; TIM CELULAR"),
        ("Saúde", "Farmácia", "DROGARIA; FARMACIA; DROGASIL"),
        ("Saúde", "Consultas e Exames", "HOSPITAL; CLINICA; LABORATORIO"),
    ];
}
