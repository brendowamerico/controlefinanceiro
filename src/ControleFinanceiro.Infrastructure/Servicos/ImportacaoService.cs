using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Extratos;
using ControleFinanceiro.Core.Extratos.Ofx;
using ControleFinanceiro.Core.Extratos.Pdf;
using ControleFinanceiro.Core.Servicos;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Extratos;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Importação de extratos: leitura (<see cref="LeitorArquivoExtrato"/>), criação da conferência com sugestões de categoria,
/// regras automáticas e conciliação, e aplicação das decisões do usuário (<see cref="ConciliacaoExtrato"/>).
/// </summary>
public sealed partial class ImportacaoService(
    IDbContextFactory<AppDbContext> fabrica,
    IEnumerable<ILayoutExtratoPdf> layoutsPdf,
    IContaService contas,
    ICartaoService cartoes) : IImportacaoService
{
    private readonly LeitorArquivoExtrato _leitor = new(layoutsPdf);

    public Task<ArquivoLido> LerArquivoAsync(string caminho, string? senha = null) => _leitor.LerAsync(caminho, senha);

    public async Task<Conta?> LocalizarContaAsync(ExtratoImportado extrato)
    {
        var numero = SomenteDigitos(extrato.NumeroConta);
        if (numero.Length == 0) return null;

        var agencia = SomenteDigitos(extrato.Agencia);
        var todas = await contas.ListarAsync(somenteAtivas: false);

        return todas.FirstOrDefault(c =>
            SomenteDigitos(c.Numero) == numero &&
            (agencia.Length == 0 || SomenteDigitos(c.Agencia).Length == 0 || SomenteDigitos(c.Agencia) == agencia));
    }

    public async Task<Conta> CriarContaDoExtratoAsync(ExtratoImportado extrato, string nome)
    {
        var conta = new Conta
        {
            Nome = nome,
            Tipo = TipoConta.Corrente,
            Banco = extrato.Banco,
            Agencia = extrato.Agencia,
            Numero = extrato.NumeroConta,
            SaldoInicial = extrato.SaldoAnterior ?? 0,
        };

        await contas.SalvarAsync(conta);
        return conta;
    }

    public async Task<int> CriarImportacaoAsync(ArquivoLido arquivo, string nomeArquivo, int contaId)
    {
        var extrato = arquivo.Extrato;
        if (extrato.Lancamentos.Count == 0) throw new RegraNegocioException("O extrato não possui lançamentos para importar.");

        await using var db = await fabrica.CreateDbContextAsync();

        var inicio = extrato.PeriodoInicio ?? extrato.Lancamentos.Min(l => l.Data);
        var fim = extrato.PeriodoFim ?? extrato.Lancamentos.Max(l => l.Data);

        var existente = await db.Importacoes.AsNoTracking()
            .Where(i => i.ContaId == contaId && i.Status != StatusImportacao.Cancelada && i.PeriodoInicio == inicio && i.PeriodoFim == fim)
            .Select(i => (int?)i.Id)
            .FirstOrDefaultAsync();
        if (existente is not null)
            throw new RegraNegocioException($"Este período ({inicio:dd/MM/yyyy} a {fim:dd/MM/yyyy}) já foi importado para esta conta. Abra a importação existente no histórico.");

        var categorizador = new Categorizador(await db.Categorias.AsNoTracking().Include(c => c.Subcategorias).ToListAsync());
        var regras = new AplicadorRegras(await db.Regras.AsNoTracking().Where(r => r.Ativa).ToListAsync());

        var chavesExistentes = (await db.Transacoes.AsNoTracking()
                .Where(t => t.ContaId == contaId && t.ChaveImportacao != null)
                .Select(t => t.ChaveImportacao!)
                .ToListAsync())
            .ToHashSet();

        // Candidatas à conciliação: lançamentos pendentes e transferências ainda não confirmadas por extrato
        // (uma transferência costuma ser registrada já efetivada, no dia em que é feita).
        var pendentes = UnirPartesDaDivisao(await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId == contaId &&
                        (t.Situacao == SituacaoTransacao.Pendente || (t.TransferenciaId != null && t.ChaveImportacao == null)))
            .ToListAsync());
        var pendentesUsadas = new HashSet<int>();
        var recorrenciasVariaveis = await RecorrenciasVariaveisAsync(db);

        var importacao = new Importacao
        {
            Formato = arquivo.Formato,
            NomeArquivo = nomeArquivo,
            ContaId = contaId,
            Banco = extrato.Banco,
            Agencia = extrato.Agencia,
            NumeroConta = extrato.NumeroConta,
            PeriodoInicio = inicio,
            PeriodoFim = fim,
            SaldoAnterior = extrato.SaldoAnterior,
            SaldoFinal = extrato.SaldoFinal,
            TotalCreditos = extrato.TotalCreditos,
            TotalDebitos = extrato.TotalDebitos,
        };

        var ordem = 0;
        foreach (var lancamento in extrato.Lancamentos)
        {
            var chave = lancamento.GerarChave();
            var tipo = lancamento.Valor >= 0 ? TipoTransacao.Receita : TipoTransacao.Despesa;
            var duplicado = chavesExistentes.Contains(chave);

            var (regra, sugerida) = Sugerir(regras, categorizador, lancamento, tipo);
            var correspondente = duplicado
                ? null
                : ConciliacaoExtrato.LocalizarCorrespondente(pendentes, pendentesUsadas, recorrenciasVariaveis, lancamento, tipo, sugerida?.CategoriaId);
            if (correspondente is not null) pendentesUsadas.Add(correspondente.Id);

            // Lançamento manual correspondente já tem categoria definida pelo usuário: ela prevalece sobre a sugestão.
            var sugestao = correspondente?.CategoriaId is { } categoriaManual
                ? new SugestaoCategoria(categoriaManual, correspondente.SubcategoriaId)
                : sugerida;

            importacao.Itens.Add(new ItemImportacao
            {
                Ordem = ++ordem,
                Data = lancamento.Data,
                Descricao = Limitar(string.IsNullOrWhiteSpace(regra?.NovaDescricao) ? lancamento.Descricao : regra.NovaDescricao.Trim(), 250),
                DescricaoOriginal = Limitar(lancamento.TextoOriginal, 500),
                Complemento = lancamento.Complemento is null ? null : Limitar(lancamento.Complemento, 200),
                Documento = lancamento.Documento,
                Valor = lancamento.Valor,
                SaldoApos = lancamento.Saldo,
                Chave = chave,
                CategoriaId = sugestao?.CategoriaId,
                SubcategoriaId = sugestao?.SubcategoriaId,
                Duplicado = duplicado,
                Status = duplicado ? StatusItemImportacao.Ignorado : StatusItemImportacao.Pendente,
                TransacaoCorrespondenteId = correspondente?.Id,
            });
        }

        db.Importacoes.Add(importacao);
        await db.SaveChangesAsync();
        return importacao.Id;
    }

    public async Task<IReadOnlyList<Importacao>> ListarAsync()
    {
        await using var db = await fabrica.CreateDbContextAsync();
        return await db.Importacoes.AsNoTracking()
            .Include(i => i.Conta)
            .Include(i => i.CartaoCredito)
            .Include(i => i.Itens)
            .OrderByDescending(i => i.CriadoEm)
            .ToListAsync();
    }

    public async Task<Importacao?> ObterAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var importacao = await db.Importacoes.AsNoTracking()
            .Include(i => i.Conta)
            .Include(i => i.CartaoCredito)
            .Include(i => i.Itens).ThenInclude(i => i.Categoria)
            .Include(i => i.Itens).ThenInclude(i => i.Subcategoria)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (importacao is not null)
            importacao.Itens = importacao.Itens.OrderBy(i => i.Ordem).ToList();

        return importacao;
    }

    public async Task<IReadOnlyDictionary<int, Transacao>> ObterCorrespondentesAsync(int importacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var ids = await db.ItensImportacao.AsNoTracking()
            .Where(i => i.ImportacaoId == importacaoId && i.TransacaoCorrespondenteId != null)
            .Select(i => i.TransacaoCorrespondenteId!.Value)
            .ToListAsync();

        return await db.Transacoes.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
    }

    public async Task<ResultadoAprovacao> AplicarDecisoesAsync(int importacaoId, IReadOnlyList<DecisaoItem> decisoes)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var importacao = await db.Importacoes.Include(i => i.Itens).FirstOrDefaultAsync(i => i.Id == importacaoId)
                         ?? throw new RegraNegocioException("Importação não encontrada.");

        var categorias = await db.Categorias.Include(c => c.Subcategorias).ToListAsync();
        var categorizador = new Categorizador(categorias);
        var subcategorias = categorias.SelectMany(c => c.Subcategorias).ToDictionary(s => s.Id);
        var itens = importacao.Itens.ToDictionary(i => i.Id);
        var cartao = importacao.CartaoCreditoId is { } idCartao ? await db.Cartoes.AsNoTracking().FirstAsync(c => c.Id == idCartao) : null;
        var novas = new List<(ItemImportacao Item, Transacao Transacao)>();
        int criadas = 0, conciliadas = 0, ignoradas = 0, reabertas = 0;

        foreach (var decisao in decisoes)
        {
            if (!itens.TryGetValue(decisao.ItemId, out var item)) continue;

            // O pagamento da fatura anterior já saiu da conta que pagou: aprová-lo na fatura contaria duas vezes.
            if (item.PagamentoFatura)
            {
                item.Status = StatusItemImportacao.Ignorado;
                continue;
            }

            if (item.Status == StatusItemImportacao.Aprovado)
            {
                // Um item aprovado só sai dessa situação quando o usuário pede para reabri-lo ou ignorá-lo.
                if (decisao.Acao is not (AcaoItem.Reabrir or AcaoItem.Ignorar)) continue;
                await ConciliacaoExtrato.DesfazerAprovacaoAsync(db, item, categorias);
                reabertas++;
            }

            item.CategoriaId = decisao.CategoriaId;
            // A subcategoria só é aceita se pertencer à categoria escolhida.
            item.SubcategoriaId = decisao.SubcategoriaId is { } sub && subcategorias.TryGetValue(sub, out var s) && s.CategoriaId == decisao.CategoriaId
                ? sub
                : null;
            if (!string.IsNullOrWhiteSpace(decisao.Descricao)) item.Descricao = Limitar(decisao.Descricao.Trim(), 250);

            switch (decisao.Acao)
            {
                case AcaoItem.Ignorar:
                    item.Status = StatusItemImportacao.Ignorado;
                    ignoradas++;
                    break;

                case AcaoItem.Manter:
                case AcaoItem.Reabrir:
                    item.Status = StatusItemImportacao.Pendente;
                    break;

                case AcaoItem.Aprovar:
                    ConciliacaoExtrato.Aprender(categorias, categorizador, item);
                    item.Status = StatusItemImportacao.Aprovado;

                    var existente = item.TransacaoCorrespondenteId is not { } idCorrespondente ? null
                        : cartao is not null
                            ? await db.Transacoes.FirstOrDefaultAsync(t => t.Id == idCorrespondente && t.CartaoCreditoId == cartao.Id && t.ChaveImportacao == null)
                            : await db.Transacoes.FirstOrDefaultAsync(t => t.Id == idCorrespondente &&
                                (t.Situacao == SituacaoTransacao.Pendente || (t.TransferenciaId != null && t.ChaveImportacao == null)));

                    if (existente is not null)
                    {
                        if (cartao is not null) await ConciliacaoFatura.ConciliarAsync(db, existente, item, importacao);
                        else await ConciliacaoExtrato.ConciliarAsync(db, existente, item, importacao.Id);
                        conciliadas++;
                    }
                    else if (cartao is not null)
                    {
                        item.TransacaoCorrespondenteId = null;
                        var compra = ConciliacaoFatura.CriarTransacao(item, importacao, cartao);
                        db.Transacoes.Add(compra);
                        await ConciliacaoFatura.LancarParcelasFuturasAsync(db, compra, item, importacao);
                        novas.Add((item, compra));
                        criadas++;
                    }
                    else
                    {
                        item.TransacaoCorrespondenteId = null;
                        var transacao = new Transacao
                        {
                            Data = item.Data,
                            Descricao = item.Descricao,
                            Valor = Math.Abs(item.Valor),
                            Tipo = item.Tipo,
                            Situacao = SituacaoTransacao.Conciliada,
                            CategoriaId = item.CategoriaId,
                            SubcategoriaId = item.SubcategoriaId,
                            ContaId = importacao.ContaId,
                            Documento = item.Documento,
                            ChaveImportacao = item.Chave,
                            ImportacaoId = importacao.Id,
                        };
                        db.Transacoes.Add(transacao);
                        novas.Add((item, transacao));
                        criadas++;
                    }

                    break;
            }
        }

        await db.SaveChangesAsync();

        foreach (var (item, transacao) in novas) item.TransacaoId = transacao.Id;

        var concluida = importacao.Itens.All(i => i.Status != StatusItemImportacao.Pendente);
        importacao.Status = concluida ? StatusImportacao.Concluida : StatusImportacao.EmConferencia;
        importacao.ConcluidaEm = concluida ? DateTime.Now : null;

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return new ResultadoAprovacao(criadas, conciliadas, ignoradas, concluida, reabertas);
    }

    public async Task<ConferenciaSaldo> ConferirSaldoAsync(int importacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var importacao = await db.Importacoes.AsNoTracking().FirstAsync(i => i.Id == importacaoId);

        // Fatura: o total da fatura no sistema (compras menos estornos do mês) contra o total a pagar do documento.
        if (importacao is { CartaoCreditoId: { } cartaoId, MesFatura: { } mes })
        {
            var lancamentos = await db.Transacoes.AsNoTracking()
                .Where(t => t.CartaoCreditoId == cartaoId && t.MesFatura == mes)
                .Select(t => new { t.Valor, t.Tipo })
                .ToListAsync();
            var totalSistema = lancamentos.Sum(t => t.Tipo == TipoTransacao.Despesa ? t.Valor : -t.Valor);
            return new ConferenciaSaldo(totalSistema, importacao.TotalFatura);
        }

        var dataFinal = importacao.PeriodoFim ?? DateOnly.FromDateTime(DateTime.Today);
        var saldoSistema = await contas.SaldoAteAsync(importacao.ContaId!.Value, dataFinal);
        return new ConferenciaSaldo(saldoSistema, importacao.SaldoFinal);
    }

    public async Task ExcluirAsync(int importacaoId, bool desfazerTransacoes)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var importacao = await db.Importacoes.Include(i => i.Itens).FirstOrDefaultAsync(i => i.Id == importacaoId);
        if (importacao is null) return;

        var transacoes = await db.Transacoes.Where(t => t.ImportacaoId == importacaoId).ToListAsync();
        var conciliadasDeManuais = importacao.Itens
            .Where(i => i.TransacaoCorrespondenteId is not null && i.TransacaoCorrespondenteId == i.TransacaoId)
            .ToDictionary(i => i.TransacaoId!.Value);

        foreach (var t in transacoes)
        {
            if (desfazerTransacoes && conciliadasDeManuais.TryGetValue(t.Id, out var itemConciliado))
            {
                // Volta como o lançamento estava antes de ser conciliado (data, valor, situação e, no cartão, mês da fatura).
                t.Situacao = itemConciliado.SituacaoAntesDaConciliacao ?? SituacaoTransacao.Pendente;
                t.ChaveImportacao = null;
                t.ImportacaoId = null;
                if (itemConciliado.DataAntesDaConciliacao is { } data) t.Data = data;
                if (itemConciliado.ValorAntesDaConciliacao is { } valor) t.Valor = valor;
                if (itemConciliado.MesFaturaAntesDaConciliacao is { } mes) t.MesFatura = mes;
            }
            else if (desfazerTransacoes)
            {
                db.Transacoes.Remove(t);
            }
            else
            {
                t.ImportacaoId = null; // mantém a chave para continuar evitando duplicidade
            }
        }

        db.Importacoes.Remove(importacao);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    private static string SomenteDigitos(string? valor) => new((valor ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string Limitar(string valor, int tamanho) => valor.Length <= tamanho ? valor : valor[..tamanho];
}
