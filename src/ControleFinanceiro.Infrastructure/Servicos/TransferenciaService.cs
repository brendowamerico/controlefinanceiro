using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Transferências de dinheiro próprio. Cada uma gera até duas transações em categorias de movimentação interna:
/// a saída (despesa) e a entrada (receita). Conforme o tipo:
/// <list type="bullet">
/// <item>Entre contas: sai da origem e entra no destino.</item>
/// <item>Pagamento antecipado: sai da conta e entra como crédito na fatura do cartão (abate o valor e libera limite).</item>
/// <item>Aumento de limite: sai da conta e fica como garantia; o limite total do cartão sobe.</item>
/// <item>Resgate de limite: a garantia volta para a conta; o limite total do cartão desce.</item>
/// </list>
/// </summary>
public sealed class TransferenciaService(IDbContextFactory<AppDbContext> fabrica) : ITransferenciaService
{
    public async Task<Transferencia?> ObterAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Transferencias.AsNoTracking()
            .Include(t => t.ContaOrigem)
            .Include(t => t.ContaDestino)
            .Include(t => t.CartaoCredito)
            .FirstOrDefaultAsync(t => t.Id == id);
    }

    public async Task<Transferencia?> ObterPorTransacaoAsync(int transacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var id = await db.Transacoes.Where(t => t.Id == transacaoId).Select(t => t.TransferenciaId).FirstOrDefaultAsync();
        return id is { } transferenciaId ? await ObterAsync(transferenciaId) : null;
    }

    public async Task SalvarAsync(Transferencia transferencia)
    {
        Normalizar(transferencia);

        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var contas = await db.Contas.AsNoTracking().ToDictionaryAsync(c => c.Id);
        Validar(transferencia, contas);

        var anterior = transferencia.Id == 0
            ? null
            : await db.Transferencias.AsNoTracking().FirstOrDefaultAsync(t => t.Id == transferencia.Id)
              ?? throw new RegraNegocioException("Transferência não encontrada.");

        var cartao = transferencia.CartaoCreditoId is { } cartaoId
            ? await db.Cartoes.FirstOrDefaultAsync(c => c.Id == cartaoId) ?? throw new RegraNegocioException("Cartão não encontrado.")
            : null;

        // Limite garantido: desfaz o efeito anterior (numa alteração) e aplica o novo.
        if (anterior is { EfeitoNoLimite: not 0m, CartaoCreditoId: { } cartaoAnteriorId })
        {
            var cartaoAnterior = cartaoAnteriorId == cartao?.Id ? cartao : await db.Cartoes.FirstAsync(c => c.Id == cartaoAnteriorId);
            cartaoAnterior.Limite = Math.Max(0, cartaoAnterior.Limite - anterior.EfeitoNoLimite);
        }

        if (cartao is not null)
        {
            if (cartao.Limite + transferencia.EfeitoNoLimite < 0)
                throw new RegraNegocioException($"O resgate ({transferencia.Valor:C}) é maior que o limite do cartão ({cartao.Limite:C}).");
            cartao.Limite += transferencia.EfeitoNoLimite;

            if (transferencia.Tipo == TipoTransferencia.PagamentoAntecipado)
                transferencia.MesFatura ??= cartao.CalcularMesFatura(transferencia.Data);
        }

        transferencia.ContaOrigem = null;
        transferencia.ContaDestino = null;
        transferencia.CartaoCredito = null;
        if (anterior is null)
        {
            db.Transferencias.Add(transferencia);
        }
        else
        {
            transferencia.CriadoEm = anterior.CriadoEm;
            db.Entry(transferencia).State = EntityState.Modified;
        }

        await db.SaveChangesAsync();

        var (despesa, receita) = await CategoriasInternasAsync(db);
        var desejadas = Montar(transferencia, contas, cartao, despesa, receita);
        var atuais = await db.Transacoes.Where(t => t.TransferenciaId == transferencia.Id).ToListAsync();

        foreach (var nova in desejadas)
        {
            // Atualiza no lugar a saída/entrada que já existe: preserva a conciliação com extrato e o vínculo com a importação.
            var existente = atuais.FirstOrDefault(a => a.Tipo == nova.Tipo);
            if (existente is null)
            {
                db.Transacoes.Add(nova);
                continue;
            }

            atuais.Remove(existente);
            existente.Data = nova.Data;
            existente.Descricao = nova.Descricao;
            existente.Valor = nova.Valor;
            existente.ContaId = nova.ContaId;
            existente.CartaoCreditoId = nova.CartaoCreditoId;
            existente.MesFatura = nova.MesFatura;
            existente.CategoriaId = nova.CategoriaId;
            existente.SubcategoriaId = null;
            existente.Observacao = nova.Observacao;
            if (existente.ChaveImportacao is null) existente.Situacao = nova.Situacao;
        }

        // Tipo mudou (ex.: entre contas → aumento de limite): a ponta que deixou de existir sai.
        await ReabrirItensImportacaoAsync(db, atuais.Select(t => t.Id));
        db.Transacoes.RemoveRange(atuais);

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task ExcluirAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        await ExcluirAsync(db, id);
        await tx.CommitAsync();
    }

    public async Task<IReadOnlyDictionary<int, decimal>> LimiteGarantidoAsync(DateOnly? ate = null)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await LimiteGarantidoAsync(db, ate);
    }

    /// <summary>Saldo em garantia por cartão: aumentos menos resgates de limite até a data.</summary>
    internal static async Task<Dictionary<int, decimal>> LimiteGarantidoAsync(AppDbContext db, DateOnly? ate)
    {
        var movimentos = await db.Transferencias.AsNoTracking()
            .Where(t => t.CartaoCreditoId != null &&
                        (t.Tipo == TipoTransferencia.AumentoDeLimite || t.Tipo == TipoTransferencia.ResgateDeLimite) &&
                        (ate == null || t.Data <= ate))
            .Select(t => new { CartaoId = t.CartaoCreditoId!.Value, t.Tipo, t.Valor })
            .ToListAsync();

        return movimentos
            .GroupBy(m => m.CartaoId)
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Tipo == TipoTransferencia.AumentoDeLimite ? m.Valor : -m.Valor));
    }

    /// <summary>Exclui a transferência com as transações dela, devolvendo o limite do cartão ao que era (usado também ao excluir uma das pontas).</summary>
    internal static async Task ExcluirAsync(AppDbContext db, int id)
    {
        var transferencia = await db.Transferencias.FirstOrDefaultAsync(t => t.Id == id);
        if (transferencia is null) return;

        if (transferencia is { EfeitoNoLimite: not 0m, CartaoCreditoId: { } cartaoId } &&
            await db.Cartoes.FirstOrDefaultAsync(c => c.Id == cartaoId) is { } cartao)
            cartao.Limite = Math.Max(0, cartao.Limite - transferencia.EfeitoNoLimite);

        var pontas = await db.Transacoes.Where(t => t.TransferenciaId == id).ToListAsync();
        await ReabrirItensImportacaoAsync(db, pontas.Select(t => t.Id));
        db.Transacoes.RemoveRange(pontas);
        db.Transferencias.Remove(transferencia);
        await db.SaveChangesAsync();
    }

    /// <summary>Itens de extrato aprovados que apontam para transações excluídas voltam a ficar pendentes de conferência.</summary>
    internal static async Task ReabrirItensImportacaoAsync(AppDbContext db, IEnumerable<int> transacaoIds)
    {
        var ids = transacaoIds.ToList();
        if (ids.Count == 0) return;

        var itens = await db.ItensImportacao.Include(i => i.Importacao)
            .Where(i => i.TransacaoId != null && ids.Contains(i.TransacaoId.Value))
            .ToListAsync();
        foreach (var item in itens)
        {
            item.TransacaoId = null;
            item.Status = StatusItemImportacao.Pendente;
            if (item.Importacao is { } importacao)
            {
                importacao.Status = StatusImportacao.EmConferencia;
                importacao.ConcluidaEm = null;
            }
        }
    }

    /// <summary>Limpa o que não se aplica ao tipo, para não sobrar conta/cartão de uma escolha anterior na tela.</summary>
    private static void Normalizar(Transferencia t)
    {
        t.Descricao = string.IsNullOrWhiteSpace(t.Descricao) ? null : t.Descricao.Trim();
        t.Observacao = string.IsNullOrWhiteSpace(t.Observacao) ? null : t.Observacao.Trim();

        switch (t.Tipo)
        {
            case TipoTransferencia.EntreContas:
                t.CartaoCreditoId = null;
                t.MesFatura = null;
                break;
            case TipoTransferencia.PagamentoAntecipado:
            case TipoTransferencia.AumentoDeLimite:
                t.ContaDestinoId = null;
                if (t.Tipo == TipoTransferencia.AumentoDeLimite) t.MesFatura = null;
                break;
            case TipoTransferencia.ResgateDeLimite:
                t.ContaOrigemId = null;
                t.MesFatura = null;
                break;
        }

        if (t.MesFatura is { } mes) t.MesFatura = new DateOnly(mes.Year, mes.Month, 1);
        // Só a transferência entre contas pode ficar agendada: com o cartão, o efeito (crédito ou limite) é imediato.
        if (t.EnvolveCartao || t.Situacao == SituacaoTransacao.Conciliada) t.Situacao = SituacaoTransacao.Efetivada;
    }

    private static void Validar(Transferencia t, IReadOnlyDictionary<int, Conta> contas)
    {
        if (t.Valor <= 0) throw new RegraNegocioException("O valor deve ser maior que zero.");
        if (t.Data == default) throw new RegraNegocioException("Informe a data.");

        var precisaOrigem = t.Tipo != TipoTransferencia.ResgateDeLimite;
        var precisaDestino = t.Tipo is TipoTransferencia.EntreContas or TipoTransferencia.ResgateDeLimite;

        if (precisaOrigem && (t.ContaOrigemId is not { } origem || !contas.ContainsKey(origem)))
            throw new RegraNegocioException("Selecione a conta de onde o dinheiro sai.");
        if (precisaDestino && (t.ContaDestinoId is not { } destino || !contas.ContainsKey(destino)))
            throw new RegraNegocioException("Selecione a conta para onde o dinheiro vai.");
        if (t.Tipo == TipoTransferencia.EntreContas && t.ContaOrigemId == t.ContaDestinoId)
            throw new RegraNegocioException("Escolha contas diferentes para a origem e o destino.");
        if (t.EnvolveCartao && t.CartaoCreditoId is null)
            throw new RegraNegocioException("Selecione o cartão de crédito.");
    }

    /// <summary>As transações da transferência: saída (despesa) e/ou entrada (receita), conforme o tipo.</summary>
    private static List<Transacao> Montar(Transferencia t, IReadOnlyDictionary<int, Conta> contas, CartaoCredito? cartao, int despesa, int receita)
    {
        string Conta(int? id) => id is { } c && contas.TryGetValue(c, out var conta) ? conta.Nome : "conta";
        var nomeCartao = cartao?.Nome ?? "cartão";

        var (saida, entrada) = t.Tipo switch
        {
            TipoTransferencia.EntreContas => ($"Transferência para {Conta(t.ContaDestinoId)}", $"Transferência de {Conta(t.ContaOrigemId)}"),
            TipoTransferencia.PagamentoAntecipado => ($"Pagamento antecipado {nomeCartao} (fatura {t.MesFatura:MM/yyyy})",
                $"Pagamento antecipado de {Conta(t.ContaOrigemId)}"),
            TipoTransferencia.AumentoDeLimite => ($"Aumento de limite {nomeCartao}", null),
            _ => ((string?)null, $"Resgate de limite {nomeCartao}"),
        };

        var lista = new List<Transacao>();
        if (saida is not null)
        {
            lista.Add(Nova(TipoTransacao.Despesa, t.Descricao ?? saida, despesa, contaId: t.ContaOrigemId, cartaoId: null, mesFatura: null, t.Situacao));
        }

        if (entrada is not null)
        {
            lista.Add(t.Tipo == TipoTransferencia.PagamentoAntecipado
                // Crédito no cartão: entra na fatura escolhida e abate o valor dela.
                ? Nova(TipoTransacao.Receita, t.Descricao ?? entrada, receita, contaId: null, cartaoId: t.CartaoCreditoId, mesFatura: t.MesFatura,
                    SituacaoTransacao.Efetivada)
                : Nova(TipoTransacao.Receita, t.Descricao ?? entrada, receita, contaId: t.ContaDestinoId, cartaoId: null, mesFatura: null, t.Situacao));
        }

        return lista;

        Transacao Nova(TipoTransacao tipo, string descricao, int categoriaId, int? contaId, int? cartaoId, DateOnly? mesFatura, SituacaoTransacao situacao) => new()
        {
            Data = t.Data,
            Descricao = descricao.Length <= 250 ? descricao : descricao[..250],
            Valor = t.Valor,
            Tipo = tipo,
            Situacao = situacao,
            CategoriaId = categoriaId,
            ContaId = contaId,
            CartaoCreditoId = cartaoId,
            MesFatura = mesFatura,
            Observacao = t.Observacao,
            TransferenciaId = t.Id,
        };
    }

    /// <summary>
    /// Categorias "Transferência entre Contas" (despesa e receita, movimentação interna) para a saída e a entrada.
    /// Bancos criados antes delas, ou em que foram excluídas, ganham as categorias na primeira transferência —
    /// não se usa outra categoria interna (ex.: aplicações em investimento), para não misturar nos relatórios.
    /// </summary>
    private static async Task<(int Despesa, int Receita)> CategoriasInternasAsync(AppDbContext db)
    {
        var categorias = await db.Categorias.Where(c => c.Nome == InicializadorBanco.NomeTransferenciaEntreContas).ToListAsync();

        async Task<int> ObterAsync(TipoTransacao tipo)
        {
            if (categorias.FirstOrDefault(c => c.Tipo == tipo) is { } existente) return existente.Id;

            var nova = new Categoria { Nome = InicializadorBanco.NomeTransferenciaEntreContas, Tipo = tipo, Cor = "#64748B", MovimentacaoInterna = true };
            db.Categorias.Add(nova);
            await db.SaveChangesAsync();
            return nova.Id;
        }

        return (await ObterAsync(TipoTransacao.Despesa), await ObterAsync(TipoTransacao.Receita));
    }
}
