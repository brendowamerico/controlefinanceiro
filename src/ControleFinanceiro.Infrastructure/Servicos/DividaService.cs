using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Empréstimos e dívidas. As parcelas são transações pendentes na conta — entram em contas a vencer, lembretes,
/// previsão de saldo e conciliação com o extrato como qualquer lançamento pendente. Em cada parcela, a devolução do
/// valor emprestado é movimentação interna e os juros são uma parte separada (despesa ou receita), para os relatórios
/// mostrarem só o custo (ou o ganho) real.
/// </summary>
public sealed class DividaService(IDbContextFactory<AppDbContext> fabrica) : IDividaService
{
    public const string NomeCategoriaInterna = "Empréstimos e Dívidas";
    public const string NomeJurosPagos = "Juros de Empréstimos";
    public const string NomeJurosRecebidos = "Juros Recebidos";

    public async Task<IReadOnlyList<SituacaoDivida>> ListarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var dividas = await db.Dividas.AsNoTracking().Include(d => d.Conta).ToListAsync();
        var parcelas = await db.Transacoes.AsNoTracking()
            .Where(t => t.DividaId != null && t.Parcela != null && t.TransacaoPrincipalId == null)
            .ToListAsync();
        var juros = await SomaDasPartesAsync(db, parcelas.Select(p => p.Id));

        return dividas
            .Select(d =>
            {
                var daDivida = parcelas.Where(p => p.DividaId == d.Id).OrderBy(p => p.Parcela).ToList();
                decimal Total(Transacao p) => p.Valor + juros.GetValueOrDefault(p.Id);
                var pagas = daDivida.Where(p => p.Situacao != SituacaoTransacao.Pendente).ToList();
                var pendentes = daDivida.Where(p => p.Situacao == SituacaoTransacao.Pendente).ToList();
                var valorPago = d.ParcelasPagasAntes * d.ValorParcela + pagas.Sum(Total);
                var saldoRestante = pendentes.Sum(Total);

                // Depois das somas: a próxima é exibida com os juros (o objeto é só para a tela).
                var proxima = pendentes.FirstOrDefault();
                if (proxima is not null) proxima.Valor = Total(proxima);

                return new SituacaoDivida(d, d.ParcelasPagasAntes + pagas.Count, valorPago, saldoRestante, proxima);
            })
            .OrderBy(s => s.Quitada)
            .ThenBy(s => s.Proxima?.Data ?? DateOnly.MaxValue)
            .ThenBy(s => s.Divida.Descricao)
            .ToList();
    }

    public async Task<Divida?> ObterAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Dividas.AsNoTracking().Include(d => d.Conta).FirstOrDefaultAsync(d => d.Id == id);
    }

    public async Task SalvarAsync(Divida divida)
    {
        Validar(divida);

        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var conta = await db.Contas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == divida.ContaId)
                    ?? throw new RegraNegocioException("Selecione a conta das parcelas.");

        var existentes = divida.Id == 0 ? [] : await db.Transacoes.Where(t => t.DividaId == divida.Id).ToListAsync();
        var parcelasPagas = existentes.Where(t => t.Parcela != null && t.TransacaoPrincipalId == null && t.Situacao != SituacaoTransacao.Pendente).ToList();

        if (divida.Id != 0)
        {
            var anterior = await db.Dividas.AsNoTracking().FirstOrDefaultAsync(d => d.Id == divida.Id)
                           ?? throw new RegraNegocioException("Empréstimo não encontrado.");
            if (anterior.Sentido != divida.Sentido && parcelasPagas.Count > 0)
                throw new RegraNegocioException("Já há parcelas pagas: não dá para trocar entre \"eu devo\" e \"me devem\". Cadastre outro.");
            divida.CriadoEm = anterior.CriadoEm;
        }

        divida.Descricao = divida.Descricao.Trim();
        divida.Pessoa = string.IsNullOrWhiteSpace(divida.Pessoa) ? null : divida.Pessoa.Trim();
        divida.Observacao = string.IsNullOrWhiteSpace(divida.Observacao) ? null : divida.Observacao.Trim();
        divida.Conta = null;
        db.Entry(divida).State = divida.Id == 0 ? EntityState.Added : EntityState.Modified;
        await db.SaveChangesAsync();

        var interna = await CategoriaAsync(db, NomeCategoriaInterna, divida.EuDevo ? TipoTransacao.Despesa : TipoTransacao.Receita, interna: true);
        var internaInicial = await CategoriaAsync(db, NomeCategoriaInterna, divida.EuDevo ? TipoTransacao.Receita : TipoTransacao.Despesa, interna: true);
        var categoriaJuros = divida.EuDevo
            ? await CategoriaAsync(db, NomeJurosPagos, TipoTransacao.Despesa, interna: false)
            : await CategoriaAsync(db, NomeJurosRecebidos, TipoTransacao.Receita, interna: false);

        // Parcelas pendentes são refeitas; as pagas ficam como estão (é histórico).
        var pendentes = existentes.Where(t => t.Parcela != null && t.Situacao == SituacaoTransacao.Pendente).ToList();
        var idsPendentes = pendentes.Where(t => t.TransacaoPrincipalId == null).Select(t => t.Id).ToHashSet();
        db.Transacoes.RemoveRange(pendentes.Concat(existentes.Where(t => t.TransacaoPrincipalId is { } p && idsPendentes.Contains(p))).Distinct());

        AjustarMovimentoInicial(db, divida, existentes.FirstOrDefault(t => t.Parcela == null && t.TransacaoPrincipalId == null), internaInicial);

        var numerosPagos = parcelasPagas.Select(p => p.Parcela!.Value).ToHashSet();
        var tipo = divida.EuDevo ? TipoTransacao.Despesa : TipoTransacao.Receita;
        var novas = new List<(Transacao Principal, decimal Juros)>();
        for (var numero = divida.ParcelasPagasAntes + 1; numero <= divida.Parcelas; numero++)
        {
            if (numerosPagos.Contains(numero)) continue;

            var amortizacao = Math.Min(divida.ValorParcela, divida.AmortizacaoDaParcela(numero));
            var principal = new Transacao
            {
                Data = divida.VencimentoDaParcela(numero),
                Descricao = Limitar($"{(divida.EuDevo ? "Parcela" : "Recebimento")} {divida.Descricao} ({numero}/{divida.Parcelas})"),
                Valor = amortizacao,
                Tipo = tipo,
                Situacao = SituacaoTransacao.Pendente,
                CategoriaId = interna,
                ContaId = conta.Id,
                Parcela = numero,
                TotalParcelas = divida.Parcelas,
                DividaId = divida.Id,
                Observacao = divida.Pessoa,
            };
            db.Transacoes.Add(principal);
            novas.Add((principal, divida.ValorParcela - amortizacao));
        }

        await db.SaveChangesAsync();

        // Juros: parte separada da mesma parcela (como "dividir em categorias"), com a mesma data, conta e situação.
        foreach (var (principal, juros) in novas.Where(n => n.Juros > 0))
        {
            db.Transacoes.Add(new Transacao
            {
                Data = principal.Data,
                Descricao = Limitar($"Juros {divida.Descricao} ({principal.Parcela}/{divida.Parcelas})"),
                Valor = juros,
                Tipo = tipo,
                Situacao = SituacaoTransacao.Pendente,
                CategoriaId = categoriaJuros,
                ContaId = conta.Id,
                TransacaoPrincipalId = principal.Id,
            });
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>Entrada (eu devo) ou saída (me devem) do valor emprestado na conta, na data do empréstimo.</summary>
    private static void AjustarMovimentoInicial(AppDbContext db, Divida divida, Transacao? atual, int categoria)
    {
        if (!divida.RegistrarMovimentoInicial)
        {
            // Já conferido com o extrato, fica (só perde o vínculo); senão, sai.
            if (atual is { ChaveImportacao: not null }) atual.DividaId = null;
            else if (atual is not null) db.Transacoes.Remove(atual);
            return;
        }

        var movimento = atual ?? new Transacao { DividaId = divida.Id };
        movimento.Data = divida.Data;
        movimento.Descricao = Limitar(divida.EuDevo ? $"Empréstimo recebido: {divida.Descricao}" : $"Empréstimo feito: {divida.Descricao}");
        movimento.Valor = divida.ValorEmprestado;
        movimento.Tipo = divida.EuDevo ? TipoTransacao.Receita : TipoTransacao.Despesa;
        movimento.CategoriaId = categoria;
        movimento.ContaId = divida.ContaId;
        movimento.Observacao = divida.Pessoa;
        if (atual is null)
        {
            movimento.Situacao = divida.Data > DateOnly.FromDateTime(DateTime.Today) ? SituacaoTransacao.Pendente : SituacaoTransacao.Efetivada;
            db.Transacoes.Add(movimento);
        }
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var lancamentos = await db.Transacoes.Where(t => t.DividaId == id).ToListAsync();
        var pendentes = lancamentos.Where(t => t.Parcela != null && t.Situacao == SituacaoTransacao.Pendente).Select(t => t.Id).ToList();

        // Parcelas pendentes saem (com os juros); as pagas e o movimento inicial ficam no histórico.
        await db.Transacoes.Where(t => t.TransacaoPrincipalId != null && pendentes.Contains(t.TransacaoPrincipalId.Value)).ExecuteDeleteAsync();
        await db.Transacoes.Where(t => pendentes.Contains(t.Id)).ExecuteDeleteAsync();
        await db.Transacoes.Where(t => t.DividaId == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.DividaId, (int?)null));
        await db.Dividas.Where(d => d.Id == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task PagarProximaAsync(int id, DateOnly data)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var proxima = await db.Transacoes
            .Where(t => t.DividaId == id && t.Parcela != null && t.TransacaoPrincipalId == null && t.Situacao == SituacaoTransacao.Pendente)
            .OrderBy(t => t.Parcela)
            .FirstOrDefaultAsync()
            ?? throw new RegraNegocioException("Não há parcela pendente: este empréstimo já está quitado.");

        foreach (var lancamento in await db.Transacoes.Where(t => t.Id == proxima.Id || t.TransacaoPrincipalId == proxima.Id).ToListAsync())
        {
            lancamento.Situacao = SituacaoTransacao.Efetivada;
            lancamento.Data = data;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Quanto devo (eu devo) ou tenho a receber (me devem) do valor emprestado, em cada data: parcelas ainda não pagas até ali.</summary>
    /// <remarks>Cada parcela conta desde a data do empréstimo até ser paga; as pagas antes do cadastro não entram.</remarks>
    internal static async Task<List<(DateOnly Inicio, SentidoDivida Sentido, decimal Amortizacao, DateOnly? PagaEm)>> ParcelasEmAbertoAsync(AppDbContext db)
    {
        var dividas = await db.Dividas.AsNoTracking().ToDictionaryAsync(d => d.Id);
        var parcelas = await db.Transacoes.AsNoTracking()
            .Where(t => t.DividaId != null && t.Parcela != null && t.TransacaoPrincipalId == null)
            .Select(t => new { DividaId = t.DividaId!.Value, t.Data, t.Valor, t.Situacao })
            .ToListAsync();

        return parcelas
            .Where(p => dividas.ContainsKey(p.DividaId))
            .Select(p => (dividas[p.DividaId].Data, dividas[p.DividaId].Sentido, p.Valor,
                p.Situacao == SituacaoTransacao.Pendente ? (DateOnly?)null : p.Data))
            .ToList();
    }

    private static void Validar(Divida d)
    {
        if (string.IsNullOrWhiteSpace(d.Descricao)) throw new RegraNegocioException("Informe uma descrição (ex.: Empréstimo do banco, Empréstimo para o João).");
        if (d.ValorEmprestado <= 0) throw new RegraNegocioException("Informe o valor emprestado.");
        if (d.Parcelas is < 1 or > 480) throw new RegraNegocioException("O número de parcelas deve estar entre 1 e 480.");
        if (d.ValorParcela <= 0) throw new RegraNegocioException("Informe o valor da parcela.");
        if (d.ParcelasPagasAntes < 0 || d.ParcelasPagasAntes >= d.Parcelas)
            throw new RegraNegocioException("As parcelas já pagas antes devem ser menos que o total de parcelas.");
        // Tolerância de 1 centavo por parcela, para o arredondamento (ex.: 100 em 3x de 33,33).
        if (d.ValorParcela * d.Parcelas < d.ValorEmprestado - 0.01m * d.Parcelas)
            throw new RegraNegocioException($"As parcelas somam {d.ValorParcela * d.Parcelas:C}, menos que o valor emprestado ({d.ValorEmprestado:C}).");
        if (d.PrimeiroVencimento < d.Data) throw new RegraNegocioException("O primeiro vencimento não pode ser antes da data do empréstimo.");
    }

    private static async Task<Dictionary<int, decimal>> SomaDasPartesAsync(AppDbContext db, IEnumerable<int> ids)
    {
        var lista = ids.ToList();
        return (await db.Transacoes.AsNoTracking()
                .Where(t => t.TransacaoPrincipalId != null && lista.Contains(t.TransacaoPrincipalId.Value))
                .Select(t => new { Id = t.TransacaoPrincipalId!.Value, t.Valor })
                .ToListAsync())
            .GroupBy(t => t.Id)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Valor));
    }

    /// <summary>Categoria pelo nome e tipo; criada na primeira vez (bancos antigos não têm as categorias de empréstimo).</summary>
    private static async Task<int> CategoriaAsync(AppDbContext db, string nome, TipoTransacao tipo, bool interna)
    {
        if (await db.Categorias.FirstOrDefaultAsync(c => c.Nome == nome && c.Tipo == tipo) is { } existente) return existente.Id;

        var nova = new Categoria { Nome = nome, Tipo = tipo, Cor = interna ? "#64748B" : "#B45309", MovimentacaoInterna = interna };
        db.Categorias.Add(nova);
        await db.SaveChangesAsync();
        return nova.Id;
    }

    private static string Limitar(string texto) => texto.Length <= 250 ? texto : texto[..250];
}
