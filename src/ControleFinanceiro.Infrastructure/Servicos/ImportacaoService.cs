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

public sealed class ImportacaoService(
    IDbContextFactory<AppDbContext> fabrica,
    IEnumerable<ILayoutExtratoPdf> layoutsPdf,
    IContaService contas) : IImportacaoService
{
    /// <summary>Diferença máxima de dias para considerar um lançamento manual pendente como o mesmo do extrato.</summary>
    private const int JanelaConciliacaoDias = 5;

    public async Task<ArquivoLido> LerArquivoAsync(string caminho)
    {
        if (!File.Exists(caminho)) throw new RegraNegocioException("Arquivo não encontrado.");

        var extensao = Path.GetExtension(caminho).ToLowerInvariant();
        return extensao switch
        {
            ".pdf" => await Task.Run(() => LerPdf(caminho)),
            ".ofx" => await Task.Run(() => LerOfx(caminho)),
            _ => throw new RegraNegocioException("Formato não suportado. Selecione um extrato em PDF ou OFX."),
        };
    }

    private ArquivoLido LerPdf(string caminho)
    {
        DocumentoPdf documento;
        try
        {
            documento = LeitorPdf.Ler(caminho);
        }
        catch (Exception ex)
        {
            throw new RegraNegocioException($"Não foi possível abrir o PDF: {ex.Message}");
        }

        var layout = layoutsPdf.FirstOrDefault(l => l.Reconhece(documento))
                     ?? throw new RegraNegocioException("O layout deste PDF não foi reconhecido. Modelos suportados: " +
                                                       string.Join(", ", layoutsPdf.Select(l => l.Nome)) + ".");

        var extrato = layout.Interpretar(documento);
        return new ArquivoLido(extrato, FormatoImportacao.Pdf, layout.Nome, extrato.Validar());
    }

    private static ArquivoLido LerOfx(string caminho)
    {
        var extrato = OfxParser.Ler(File.ReadAllBytes(caminho));
        return new ArquivoLido(extrato, FormatoImportacao.Ofx, "OFX", extrato.Validar());
    }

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

        var chavesExistentes = (await db.Transacoes.AsNoTracking()
                .Where(t => t.ContaId == contaId && t.ChaveImportacao != null)
                .Select(t => t.ChaveImportacao!)
                .ToListAsync())
            .ToHashSet();

        var pendentes = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId == contaId && t.Situacao == SituacaoTransacao.Pendente)
            .ToListAsync();
        var pendentesUsadas = new HashSet<int>();
        var recorrenciasVariaveis = (await db.Recorrencias.AsNoTracking()
                .Where(r => r.ValorVariavel)
                .Select(r => r.Id)
                .ToListAsync())
            .ToHashSet();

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

            var sugerida = categorizador.Sugerir(lancamento.TextoCategorizacao, tipo);
            var correspondente = duplicado ? null : LocalizarCorrespondente(pendentes, pendentesUsadas, recorrenciasVariaveis, lancamento, tipo, sugerida);
            if (correspondente is not null) pendentesUsadas.Add(correspondente.Id);

            // Lançamento manual correspondente já tem categoria definida pelo usuário: ela prevalece sobre a sugestão.
            var sugestao = correspondente?.CategoriaId is { } categoriaManual
                ? new SugestaoCategoria(categoriaManual, correspondente.SubcategoriaId)
                : sugerida;

            importacao.Itens.Add(new ItemImportacao
            {
                Ordem = ++ordem,
                Data = lancamento.Data,
                Descricao = Limitar(lancamento.Descricao, 250),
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
            .Include(i => i.Itens)
            .OrderByDescending(i => i.CriadoEm)
            .ToListAsync();
    }

    public async Task<Importacao?> ObterAsync(int id)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var importacao = await db.Importacoes.AsNoTracking()
            .Include(i => i.Conta)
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
        var novas = new List<(ItemImportacao Item, Transacao Transacao)>();
        int criadas = 0, conciliadas = 0, ignoradas = 0, reabertas = 0;

        foreach (var decisao in decisoes)
        {
            if (!itens.TryGetValue(decisao.ItemId, out var item)) continue;

            if (item.Status == StatusItemImportacao.Aprovado)
            {
                // Um item aprovado só sai dessa situação quando o usuário pede para reabri-lo ou ignorá-lo.
                if (decisao.Acao is not (AcaoItem.Reabrir or AcaoItem.Ignorar)) continue;
                await DesfazerAprovacaoAsync(db, item);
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
                    Aprender(categorias, categorizador, item);
                    item.Status = StatusItemImportacao.Aprovado;

                    var existente = item.TransacaoCorrespondenteId is { } idCorrespondente
                        ? await db.Transacoes.FirstOrDefaultAsync(t => t.Id == idCorrespondente && t.Situacao == SituacaoTransacao.Pendente)
                        : null;

                    if (existente is not null)
                    {
                        existente.Situacao = SituacaoTransacao.Conciliada;
                        existente.Data = item.Data;
                        existente.Valor = Math.Abs(item.Valor); // recorrência de valor variável: vale o valor do extrato
                        existente.Documento ??= item.Documento;
                        existente.ChaveImportacao = item.Chave;
                        existente.ImportacaoId = importacao.Id;
                        if (existente.CategoriaId is null)
                        {
                            existente.CategoriaId = item.CategoriaId;
                            existente.SubcategoriaId = item.SubcategoriaId;
                        }
                        item.TransacaoId = existente.Id;
                        conciliadas++;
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

    /// <summary>
    /// Desfaz a aprovação de um item: a transação criada pela importação é excluída; um lançamento manual que tinha sido
    /// conciliado volta a ficar pendente (e continua vinculado ao item, para ser conciliado de novo na próxima aprovação).
    /// </summary>
    private static async Task DesfazerAprovacaoAsync(AppDbContext db, ItemImportacao item)
    {
        if (item.TransacaoId is { } transacaoId &&
            await db.Transacoes.FirstOrDefaultAsync(t => t.Id == transacaoId) is { } transacao)
        {
            if (item.TransacaoCorrespondenteId == transacao.Id)
            {
                transacao.Situacao = SituacaoTransacao.Pendente;
                transacao.ChaveImportacao = null;
                transacao.ImportacaoId = null;
            }
            else
            {
                db.Transacoes.Remove(transacao);
            }
        }

        item.TransacaoId = null;
        item.Status = StatusItemImportacao.Pendente;
    }

    /// <summary>
    /// Se o usuário escolheu uma categoria/subcategoria diferente da sugerida, o favorecido/estabelecimento
    /// passa a ser palavra-chave dela (da subcategoria, quando escolhida) — as próximas importações já virão classificadas.
    /// </summary>
    private static void Aprender(List<Categoria> categorias, Categorizador categorizador, ItemImportacao item)
    {
        if (item.CategoriaId is not { } categoriaId || string.IsNullOrWhiteSpace(item.Complemento)) return;

        var sugestao = categorizador.Sugerir(string.IsNullOrWhiteSpace(item.DescricaoOriginal) ? item.Descricao : item.DescricaoOriginal, item.Tipo);
        if (sugestao?.CategoriaId == categoriaId && sugestao.SubcategoriaId == item.SubcategoriaId) return;

        var categoria = categorias.FirstOrDefault(c => c.Id == categoriaId);
        if (categoria is null || categoria.Sistema) return;

        var subcategoria = item.SubcategoriaId is { } subId ? categoria.Subcategorias.FirstOrDefault(s => s.Id == subId) : null;
        if (subcategoria is not null)
            subcategoria.PalavrasChave = Categorizador.AdicionarTermo(subcategoria.PalavrasChave, item.Complemento);
        else if (sugestao?.CategoriaId != categoriaId)
            categoria.PalavrasChave = Categorizador.AdicionarTermo(categoria.PalavrasChave, item.Complemento);
    }

    public async Task<ConferenciaSaldo> ConferirSaldoAsync(int importacaoId)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var importacao = await db.Importacoes.AsNoTracking().FirstAsync(i => i.Id == importacaoId);
        var dataFinal = importacao.PeriodoFim ?? DateOnly.FromDateTime(DateTime.Today);

        var saldoSistema = await contas.SaldoAteAsync(importacao.ContaId, dataFinal);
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
            .Select(i => i.TransacaoId!.Value)
            .ToHashSet();

        foreach (var t in transacoes)
        {
            if (desfazerTransacoes && conciliadasDeManuais.Contains(t.Id))
            {
                t.Situacao = SituacaoTransacao.Pendente;
                t.ChaveImportacao = null;
                t.ImportacaoId = null;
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

    /// <summary>
    /// Procura o lançamento pendente (manual ou de recorrência) que corresponde ao do extrato, na janela de dias:
    /// primeiro pelo mesmo valor; depois, entre as recorrências de valor variável, pela mesma categoria sugerida.
    /// </summary>
    private static Transacao? LocalizarCorrespondente(List<Transacao> pendentes, HashSet<int> usadas, HashSet<int> recorrenciasVariaveis,
        LancamentoExtrato lancamento, TipoTransacao tipo, SugestaoCategoria? sugerida)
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
                   p.CategoriaId is not null && p.CategoriaId == sugerida?.CategoriaId);
    }

    private static string SomenteDigitos(string? valor) => new((valor ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string Limitar(string valor, int tamanho) => valor.Length <= tamanho ? valor : valor[..tamanho];
}
