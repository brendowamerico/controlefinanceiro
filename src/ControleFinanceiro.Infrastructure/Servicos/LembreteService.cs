using System.Globalization;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Infrastructure.Servicos;

/// <summary>
/// Calcula os lembretes do dia a partir do que já existe no aplicativo (contas a vencer, faturas, orçamentos e
/// importações). Não grava nada: a tela e a bandeja decidem o que notificar.
/// </summary>
public sealed class LembreteService(
    IDbContextFactory<AppDbContext> fabrica,
    IRelatorioService relatorios,
    IOrcamentoService orcamentos,
    ICartaoService cartoes,
    TimeProvider relogio) : ILembreteService
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A fatura "fechando" é avisada a partir de 2 dias antes do fechamento.</summary>
    private const int DiasAntesDoFechamento = 2;

    public async Task<IReadOnlyList<Lembrete>> CalcularAsync(OpcoesLembretes opcoes)
    {
        var hoje = DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);
        var lista = new List<Lembrete>();

        await ContasAVencerAsync(opcoes, hoje, lista);
        await CobrancasAsync(hoje, lista);
        if (opcoes.FaturaFechando) await FaturasFechandoAsync(hoje, lista);
        if (opcoes.Orcamentos) await OrcamentosAsync(hoje, lista);
        if (opcoes.ImportarExtrato && hoje.Day >= opcoes.DiaParaImportar) await ImportacoesAsync(hoje, lista);

        return lista
            .OrderByDescending(l => l.Urgente)
            .ThenBy(l => l.Tipo)
            .ToList();
    }

    /// <summary>Contas pendentes e faturas em aberto: ao entrar na janela de aviso, no dia do vencimento e, atrasadas, uma vez por dia.</summary>
    private async Task ContasAVencerAsync(OpcoesLembretes opcoes, DateOnly hoje, List<Lembrete> lista)
    {
        foreach (var conta in await relatorios.ContasAVencerAsync(Math.Max(0, opcoes.DiasAntesDoVencimento)))
        {
            if (conta.EhReceita) continue; // só o que é pago

            var dias = conta.DiasParaVencer(hoje);
            var valor = Math.Abs(conta.Valor).ToString("C", PtBr);
            var id = conta.EhFatura ? $"fatura:{conta.CartaoId}:{conta.MesFatura:yyyyMM}" : $"conta:{conta.TransacaoId}";
            var (momento, etapa) = dias switch
            {
                < 0 => ($"venceu há {-dias} dia(s)", $"atrasada:{hoje:yyyyMMdd}"),
                0 => ("vence hoje", "hoje"),
                1 => ("vence amanhã", "antes"),
                _ => ($"vence em {dias} dias ({conta.Vencimento:dd/MM})", "antes"),
            };

            var tipo = dias < 0 ? TipoLembrete.ContaAtrasada : conta.EhFatura ? TipoLembrete.FaturaVencendo : TipoLembrete.ContaAVencer;
            var titulo = dias < 0 ? $"Conta atrasada: {conta.Descricao}" : conta.EhFatura ? conta.Descricao : $"Conta a pagar: {conta.Descricao}";
            lista.Add(new Lembrete(tipo, $"{id}:{etapa}", titulo, $"{valor} — {momento}.", Urgente: dias <= 0));
        }
    }

    /// <summary>Parcelas de empréstimos feitos (me devem) que venceram e não foram recebidas: no dia e, atrasadas, uma vez por dia.</summary>
    private async Task CobrancasAsync(DateOnly hoje, List<Lembrete> lista)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var vencidas = await db.Transacoes.AsNoTracking()
            .Where(t => t.DividaId != null && t.Parcela != null && t.TransacaoPrincipalId == null && t.Tipo == TipoTransacao.Receita &&
                        t.Situacao == SituacaoTransacao.Pendente && t.Data <= hoje)
            .Select(t => new { t.Id, t.DividaId, t.Data, t.Valor, t.Parcela, t.TotalParcelas })
            .ToListAsync();
        if (vencidas.Count == 0) return;

        var ids = vencidas.Select(v => v.Id).ToList();
        var juros = (await db.Transacoes.AsNoTracking()
                .Where(t => t.TransacaoPrincipalId != null && ids.Contains(t.TransacaoPrincipalId.Value))
                .Select(t => new { Id = t.TransacaoPrincipalId!.Value, t.Valor })
                .ToListAsync())
            .GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Valor));
        var dividas = await db.Dividas.AsNoTracking().ToDictionaryAsync(d => d.Id);

        foreach (var parcela in vencidas.Where(v => dividas.ContainsKey(v.DividaId!.Value)))
        {
            var divida = dividas[parcela.DividaId!.Value];
            var dias = hoje.DayNumber - parcela.Data.DayNumber;
            var valor = (parcela.Valor + juros.GetValueOrDefault(parcela.Id)).ToString("C", PtBr);
            lista.Add(new Lembrete(TipoLembrete.Cobranca,
                $"cobranca:{parcela.Id}:{(dias == 0 ? "hoje" : $"atrasada:{hoje:yyyyMMdd}")}",
                $"Receber de {divida.Pessoa ?? divida.Descricao}",
                $"Parcela {parcela.Parcela}/{parcela.TotalParcelas} de {valor} — {(dias == 0 ? "vence hoje" : $"venceu há {dias} dia(s)")}.",
                Urgente: dias > 0));
        }
    }

    /// <summary>Faturas com compras que fecham nos próximos dias (para conferir antes do fechamento).</summary>
    private async Task FaturasFechandoAsync(DateOnly hoje, List<Lembrete> lista)
    {
        foreach (var cartao in await cartoes.ListarAsync())
        {
            var fechamento = ProximoFechamento(cartao.DiaFechamento, hoje);
            var dias = fechamento.DayNumber - hoje.DayNumber;
            if (dias > DiasAntesDoFechamento) continue;

            var mes = cartao.CalcularMesFatura(hoje);
            var total = (await cartoes.ListarFaturasAsync(cartao.Id)).FirstOrDefault(f => f.MesReferencia == mes)?.Total ?? 0m;
            if (total <= 0) continue;

            var quando = dias switch { 0 => "fecha hoje", 1 => "fecha amanhã", _ => $"fecha em {dias} dias" };
            lista.Add(new Lembrete(TipoLembrete.FaturaFechando, $"fechamento:{cartao.Id}:{mes:yyyyMM}",
                $"Fatura {cartao.Nome} {quando}",
                $"Até agora: {total.ToString("C", PtBr)}. Vence em {cartao.CalcularVencimento(mes):dd/MM}."));
        }
    }

    /// <summary>Próximo dia de fechamento a partir de hoje (o dia é limitado ao tamanho do mês).</summary>
    private static DateOnly ProximoFechamento(int dia, DateOnly hoje)
    {
        DateOnly NoMes(DateOnly mes) => new(mes.Year, mes.Month, Math.Min(dia, DateTime.DaysInMonth(mes.Year, mes.Month)));
        var esteMes = NoMes(hoje);
        return esteMes >= hoje ? esteMes : NoMes(hoje.AddMonths(1));
    }

    private async Task OrcamentosAsync(DateOnly hoje, List<Lembrete> lista)
    {
        var mes = new DateOnly(hoje.Year, hoje.Month, 1);
        foreach (var situacao in await orcamentos.AcompanharAsync(mes))
        {
            var chave = $"orcamento:{situacao.Orcamento.Id}:{mes:yyyyMM}:{situacao.Nivel}";
            if (situacao.Nivel == NivelOrcamento.Estourado)
            {
                lista.Add(new Lembrete(TipoLembrete.Orcamento, chave, $"Orçamento estourado: {situacao.Nome}",
                    $"Gasto {situacao.Gasto.ToString("C", PtBr)} de {situacao.Limite.ToString("C", PtBr)} " +
                    $"({situacao.Excedente.ToString("C", PtBr)} acima).", Urgente: true));
            }
            else if (situacao.Nivel == NivelOrcamento.Atencao)
            {
                lista.Add(new Lembrete(TipoLembrete.Orcamento, chave, $"Orçamento perto do limite: {situacao.Nome}",
                    $"Gasto {situacao.Gasto.ToString("C", PtBr)} de {situacao.Limite.ToString("C", PtBr)} " +
                    $"({situacao.Percentual:P0}); restam {situacao.Restante.ToString("C", PtBr)}."));
            }
        }
    }

    /// <summary>
    /// Contas e cartões que já tiveram extrato/fatura importados, mas não o do último mês: extrato do mês anterior
    /// ainda não importado, ou fatura já vencida que não foi importada.
    /// </summary>
    private async Task ImportacoesAsync(DateOnly hoje, List<Lembrete> lista)
    {
        await using var db = await fabrica.CreateDbContextAsync();
        var importacoes = await db.Importacoes.AsNoTracking()
            .Where(i => i.Status != StatusImportacao.Cancelada)
            .Select(i => new { i.ContaId, ContaNome = i.Conta != null ? i.Conta.Nome : null, ContaAtiva = i.Conta != null && i.Conta.Ativa,
                i.CartaoCreditoId, i.PeriodoFim, i.MesFatura })
            .ToListAsync();

        var fimMesAnterior = new DateOnly(hoje.Year, hoje.Month, 1).AddDays(-1);
        foreach (var conta in importacoes.Where(i => i.ContaId != null && i.ContaAtiva).GroupBy(i => i.ContaId!.Value))
        {
            if (conta.Max(i => i.PeriodoFim) is not { } ultimo || ultimo >= fimMesAnterior) continue;
            lista.Add(new Lembrete(TipoLembrete.ImportarExtrato, $"importar:conta:{conta.Key}:{fimMesAnterior:yyyyMM}",
                $"Importe o extrato de {conta.First().ContaNome}",
                $"O último extrato importado vai até {ultimo.ToString("dd/MM/yyyy", PtBr)}; falta o de {fimMesAnterior.ToString("MM/yyyy", PtBr)}."));
        }

        var cartoesAtivos = (await cartoes.ListarAsync()).ToDictionary(c => c.Id);
        foreach (var cartao in importacoes.Where(i => i.CartaoCreditoId != null).GroupBy(i => i.CartaoCreditoId!.Value))
        {
            if (!cartoesAtivos.TryGetValue(cartao.Key, out var dados)) continue;

            // Última fatura já vencida: a anterior à aberta, se o vencimento dela já passou; senão, a de antes.
            var anterior = dados.CalcularMesFatura(hoje).AddMonths(-1);
            var vencida = dados.CalcularVencimento(anterior) <= hoje ? anterior : anterior.AddMonths(-1);
            var ultimaImportada = cartao.Max(i => i.MesFatura) ?? DateOnly.MinValue;
            if (ultimaImportada >= vencida) continue;

            lista.Add(new Lembrete(TipoLembrete.ImportarExtrato, $"importar:cartao:{cartao.Key}:{vencida:yyyyMM}",
                $"Importe a fatura {vencida:MM/yyyy} do {dados.Nome}",
                $"Ela venceu em {dados.CalcularVencimento(vencida):dd/MM} e ainda não foi importada."));
        }
    }
}
