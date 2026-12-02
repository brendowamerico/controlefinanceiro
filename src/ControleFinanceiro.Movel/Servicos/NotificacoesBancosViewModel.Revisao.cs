using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Servicos;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>
/// Uma lançada sozinha esperando revisão: confirma ou troca a categoria e, se quiser, ensina o app a usar essa
/// categoria sempre para esse lugar (a descrição vira palavra-chave da categoria).
/// </summary>
public sealed partial class ItemRevisao(NotificacaoBancaria notificacao, IReadOnlyList<Categoria> categorias, Transacao? transacao)
    : ObservableObject
{
    public ItemNotificacao Item { get; } = new(notificacao);
    public NotificacaoBancaria Notificacao => notificacao;
    public Transacao? Transacao => transacao;
    public IReadOnlyList<Categoria> Categorias => categorias;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TextoAprender))]
    private Categoria? _categoria = categorias.FirstOrDefault(c => c.Id == transacao?.CategoriaId);

    [ObservableProperty] private bool _aprender;

    /// <summary>Só dá para aprender com o nome do lugar ou da pessoa (não com "Pix recebido - Next").</summary>
    public bool PodeAprender => notificacao.Descricao.Trim().Length >= 3;

    public string TextoAprender => Categoria is { } c
        ? $"Sempre usar \"{c.Nome}\" para \"{notificacao.Descricao.Trim()}\""
        : "Escolha a categoria para o app aprender";
}

public sealed partial class NotificacoesBancosViewModel
{
    /// <summary>Lançadas sozinhas ainda não revisadas.</summary>
    public ObservableCollection<ItemRevisao> ParaRevisar { get; } = [];

    [ObservableProperty] private bool _temParaRevisar;

    private async Task CarregarRevisaoAsync()
    {
        var pendentes = CaixaNotificacoes.ParaRevisar(App.PastaDados);
        var itens = new List<ItemRevisao>();
        if (pendentes.Count > 0)
        {
            try
            {
                var todas = await _categorias.ListarAsync();
                var inicio = DateOnly.FromDateTime(pendentes.Min(p => p.RecebidaEm));
                var fim = DateOnly.FromDateTime(pendentes.Max(p => p.RecebidaEm));
                var lancadas = (await _transacoes.ListarAsync(new FiltroTransacoes(inicio, fim))).ToDictionary(t => t.Id);

                foreach (var p in pendentes)
                {
                    var transacao = p.TransacaoId is { } id ? lancadas.GetValueOrDefault(id) : null;
                    var doTipo = todas.Where(c => c.Tipo == p.Tipo && !c.Sistema).ToList();
                    itens.Add(new ItemRevisao(p, doTipo, transacao));
                }
            }
            catch (Exception ex)
            {
                RegistroErros.Registrar(ex);
            }
        }

        ParaRevisar.Clear();
        foreach (var item in itens) ParaRevisar.Add(item);
        TemParaRevisar = ParaRevisar.Count > 0;
    }

    /// <summary>Confirma a revisão: grava a categoria escolhida e, se marcado, ensina a palavra-chave.</summary>
    [RelayCommand]
    private async Task ConfirmarRevisao(ItemRevisao? item)
    {
        if (item is null) return;
        var ok = await ExecutarAsync(async () =>
        {
            if (item.Transacao is { } transacao && item.Categoria?.Id != transacao.CategoriaId)
            {
                transacao.CategoriaId = item.Categoria?.Id;
                transacao.SubcategoriaId = null;
                await _transacoes.SalvarAsync(transacao);
            }

            if (item is { Aprender: true, PodeAprender: true, Categoria: { } escolhida })
                await AprenderAsync(item.Notificacao.Descricao.Trim(), escolhida);
        });
        if (!ok) return;

        CaixaNotificacoes.MarcarRevisada(App.PastaDados, item.Notificacao.Chave);
        Notificacao.Sucesso(item.Aprender && item.PodeAprender && item.Categoria is not null
            ? $"Revisada. Da próxima vez, \"{item.Notificacao.Descricao.Trim()}\" já vai para {item.Categoria.Nome}."
            : "Revisada.");
        await CarregarAsync();
    }

    /// <summary>Tudo certo com as lançadas sozinhas: marca todas como revisadas, sem mudar nada.</summary>
    [RelayCommand]
    private async Task RevisarTodas()
    {
        foreach (var item in ParaRevisar.ToList()) CaixaNotificacoes.MarcarRevisada(App.PastaDados, item.Notificacao.Chave);
        Notificacao.Sucesso("Todas marcadas como revisadas.");
        await CarregarAsync();
    }

    /// <summary>A descrição vira palavra-chave da categoria escolhida (e sai das outras do mesmo tipo, para não disputar).</summary>
    private async Task AprenderAsync(string termo, Categoria escolhida)
    {
        foreach (var categoria in await _categorias.ListarAsync(escolhida.Tipo))
        {
            var antes = categoria.PalavrasChave ?? string.Empty;
            var depois = categoria.Id == escolhida.Id
                ? Categorizador.AdicionarTermo(antes, termo)
                : Categorizador.RemoverTermo(antes, termo);
            if (depois == antes || (categoria.Id != escolhida.Id && !Categorizador.ContemTermo(antes, termo))) continue;

            categoria.PalavrasChave = depois;
            await _categorias.SalvarAsync(categoria);
        }
    }
}
