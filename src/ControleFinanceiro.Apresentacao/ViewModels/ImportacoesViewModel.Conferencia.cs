using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Apresentacao.ViewModels;

/// <summary>Etapa de conferência e aprovação dos lançamentos do extrato.</summary>
public partial class ImportacoesViewModel
{
    [RelayCommand]
    private Task Abrir(ResumoImportacao? resumo)
    {
        if (resumo is null) return Task.CompletedTask;
        FiltroStatus = resumo.Pendentes > 0 ? "Pendentes" : "Todos";
        return AbrirConferenciaAsync(resumo.Importacao.Id);
    }

    private Task AbrirConferenciaAsync(int id) => ExecutarAsync(async () =>
    {
        var importacao = await importacoes.ObterAsync(id) ?? throw new Core.RegraNegocioException("Importação não encontrada.");
        var correspondentes = await importacoes.ObterCorrespondentesAsync(id);
        var todasCategorias = await categorias.ListarAsync();
        var receitas = todasCategorias.Where(c => c.Tipo == TipoTransacao.Receita && !c.Sistema).ToList();
        var despesas = todasCategorias.Where(c => c.Tipo == TipoTransacao.Despesa && !c.Sistema).ToList();

        foreach (var item in Itens) item.PropertyChanged -= AoAlterarItem;
        Itens.Clear();

        foreach (var item in importacao.Itens)
        {
            var vm = new ItemConferenciaViewModel(item,
                item.Tipo == TipoTransacao.Receita ? receitas : despesas,
                item.TransacaoCorrespondenteId is { } c && correspondentes.TryGetValue(c, out var t) ? t : null);
            vm.PropertyChanged += AoAlterarItem;
            Itens.Add(vm);
        }

        Importacao = importacao;
        ExtratoConsistente = importacao.SaldoAnterior is null || importacao.SaldoFinal is null ||
                             importacao.SaldoAnterior + importacao.TotalCreditos + importacao.TotalDebitos == importacao.SaldoFinal;
        ConferenciaSaldo = await importacoes.ConferirSaldoAsync(id);
        AtualizarContadores();
        AtualizarVisiveis();
        Etapa = EtapaImportacao.Conferencia;
    });

    /// <summary>Refaz a lista visível pelo filtro (como antes, só ao carregar e ao trocar o filtro).</summary>
    private void AtualizarVisiveis()
    {
        ItensVisiveis.Clear();
        foreach (var item in Itens.Where(item => FiltroStatus switch
                 {
                     "Pendentes" => item.Status == StatusItemImportacao.Pendente,
                     "Aprovados" => item.Status == StatusItemImportacao.Aprovado,
                     "Ignorados" => item.Status == StatusItemImportacao.Ignorado,
                     _ => true,
                 }))
        {
            ItensVisiveis.Add(item);
        }
    }

    partial void OnFiltroStatusChanged(string value)
    {
        foreach (var item in Itens) item.Selecionado = false;
        AtualizarVisiveis();
    }

    private void AoAlterarItem(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ItemConferenciaViewModel.Selecionado))
            QtdSelecionados = Itens.Count(i => i.Selecionado);
    }

    private void AtualizarContadores()
    {
        QtdPendentes = Itens.Count(i => i.Status == StatusItemImportacao.Pendente);
        QtdAprovados = Itens.Count(i => i.Status == StatusItemImportacao.Aprovado);
        QtdIgnorados = Itens.Count(i => i.Status == StatusItemImportacao.Ignorado);
        QtdSelecionados = Itens.Count(i => i.Selecionado);
    }

    [RelayCommand]
    private void SelecionarTodos()
    {
        var visiveis = ItensVisiveis.ToList();
        var marcar = visiveis.Any(i => !i.Selecionado);
        foreach (var item in visiveis) item.Selecionado = marcar;
    }

    [RelayCommand]
    private Task AprovarSelecionados() => AplicarAsync(AcaoItem.Aprovar);

    [RelayCommand]
    private Task IgnorarSelecionados() => AplicarAsync(AcaoItem.Ignorar);

    [RelayCommand]
    private Task VoltarParaPendente() => AplicarAsync(AcaoItem.Reabrir);

    [RelayCommand]
    private Task SalvarConferencia() => AplicarAsync(null);

    [RelayCommand]
    private async Task AprovarItem(ItemConferenciaViewModel? item)
    {
        if (item is null) return;
        foreach (var i in Itens) i.Selecionado = ReferenceEquals(i, item);
        await AplicarAsync(AcaoItem.Aprovar);
    }

    /// <summary>
    /// Aplica a ação aos itens selecionados e grava as edições (categoria/descrição) dos demais,
    /// preservando o status atual de cada um. Itens aprovados só mudam quando selecionados para
    /// voltar a pendente ou ser ignorados — nesse caso a transação gerada por eles é desfeita.
    /// </summary>
    private async Task AplicarAsync(AcaoItem? acaoSelecionados)
    {
        if (Importacao is null) return;

        var selecionados = Itens.Where(i => i.Selecionado && !i.PagamentoFatura).ToList();
        if (acaoSelecionados == AcaoItem.Aprovar)
            selecionados = selecionados.Where(i => i.Editavel).ToList();

        if (acaoSelecionados is not null && selecionados.Count == 0)
        {
            Notificacao.Aviso(acaoSelecionados == AcaoItem.Aprovar && Itens.Any(i => i.Selecionado)
                ? "Os lançamentos selecionados já estão aprovados."
                : "Marque os lançamentos que deseja processar.");
            return;
        }

        var aprovadosAReabrir = acaoSelecionados is AcaoItem.Reabrir or AcaoItem.Ignorar
            ? selecionados.Count(i => i.Status == StatusItemImportacao.Aprovado)
            : 0;
        if (aprovadosAReabrir > 0)
        {
            var destino = acaoSelecionados == AcaoItem.Ignorar ? "ser ignorado(s)" : "voltar para pendente";
            if (!await dialogos.ConfirmarAsync("Desfazer aprovação",
                    $"{aprovadosAReabrir} lançamento(s) já aprovado(s) vão {destino}.\n\n" +
                    "Os lançamentos que a importação criou em Transações serão excluídos (alterações feitas neles serão perdidas), " +
                    "inclusive as parcelas futuras lançadas por eles. Lançamentos manuais que tinham sido conciliados voltam a ser como eram antes.",
                    "Desfazer aprovação"))
                return;
        }

        if (acaoSelecionados == AcaoItem.Aprovar && selecionados.Any(i => i.Duplicado))
        {
            if (!await dialogos.ConfirmarAsync("Lançamentos já importados",
                    "Alguns lançamentos selecionados já existem no sistema e podem ficar duplicados. Deseja aprovar mesmo assim?",
                    "Aprovar mesmo assim"))
                return;
        }

        var decisoes = Itens.Where(i => i.Editavel || selecionados.Contains(i)).Select(i => new DecisaoItem(
                i.Id,
                selecionados.Contains(i) && acaoSelecionados is { } acao
                    ? acao
                    : i.Status == StatusItemImportacao.Ignorado ? AcaoItem.Ignorar : AcaoItem.Manter,
                i.Categoria?.Id,
                i.Descricao,
                i.Subcategoria?.Id))
            .ToList();

        ResultadoAprovacao? resultado = null;
        var id = Importacao.Id;
        if (!await ExecutarAsync(async () => resultado = await importacoes.AplicarDecisoesAsync(id, decisoes))) return;

        var mensagem = acaoSelecionados switch
        {
            AcaoItem.Aprovar => $"{resultado!.Criadas} lançamento(s) criado(s)" +
                                (resultado.Conciliadas > 0 ? $" e {resultado.Conciliadas} conciliado(s) com lançamentos existentes." : "."),
            AcaoItem.Ignorar => $"{selecionados.Count} lançamento(s) ignorado(s).",
            AcaoItem.Reabrir => $"{selecionados.Count} lançamento(s) voltaram para pendente." +
                                (resultado!.Reabertas > 0 ? $" {resultado.Reabertas} aprovação(ões) desfeita(s)." : ""),
            _ => "Conferência salva. Você pode continuar depois.",
        };

        if (resultado!.ImportacaoConcluida) mensagem += " Importação concluída!";
        Notificacao.Sucesso(mensagem);
        await AbrirConferenciaAsync(id);
    }
}
