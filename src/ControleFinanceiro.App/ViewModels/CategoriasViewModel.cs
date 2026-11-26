using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

public partial class CategoriasViewModel(INotificacao notificacao, IDialogos dialogos, ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private IReadOnlyList<Categoria> _despesas = [];
    [ObservableProperty] private IReadOnlyList<Categoria> _receitas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(PodeExcluirEmEdicao))]
    private Categoria? _emEdicao;

    public bool Editando => EmEdicao is not null;
    public bool PodeExcluirEmEdicao => EmEdicao is { Id: > 0, Sistema: false };
    public string TituloEditor => EmEdicao?.Id > 0 ? "Editar categoria" : "Nova categoria";
    public IReadOnlyList<OpcaoEnum<TipoTransacao>> Tipos => OpcaoEnum<TipoTransacao>.Todas;
    public IReadOnlyList<string> Cores => Paleta.Cores;

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var todas = await categorias.ListarAsync();
        Despesas = todas.Where(c => c.Tipo == TipoTransacao.Despesa).ToList();
        Receitas = todas.Where(c => c.Tipo == TipoTransacao.Receita).ToList();
    });

    [RelayCommand]
    private void Nova(string? tipo) => EmEdicao = new Categoria
    {
        Tipo = tipo == "Receita" ? TipoTransacao.Receita : TipoTransacao.Despesa,
        Cor = Paleta.Cores[Random.Shared.Next(Paleta.Cores.Count)],
    };

    [RelayCommand]
    private void Editar(Categoria? c)
    {
        if (c is null) return;
        EmEdicao = new Categoria
        {
            Id = c.Id, CriadoEm = c.CriadoEm, Nome = c.Nome, Tipo = c.Tipo, Cor = c.Cor,
            PalavrasChave = c.PalavrasChave, Sistema = c.Sistema,
        };
    }

    [RelayCommand]
    private void Cancelar() => EmEdicao = null;

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Despesas.Concat(Receitas).FirstOrDefault(c => c.Id == EmEdicao?.Id));

    [RelayCommand]
    private void DefinirCor(string cor)
    {
        if (EmEdicao is null) return;
        EmEdicao.Cor = cor;
        OnPropertyChanged(nameof(EmEdicao));
    }

    [RelayCommand]
    private async Task Salvar()
    {
        if (EmEdicao is null) return;
        if (await ExecutarAsync(() => categorias.SalvarAsync(EmEdicao)))
        {
            Notificacao.Sucesso("Categoria salva.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task Excluir(Categoria? c)
    {
        if (c is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir categoria",
                $"Deseja excluir \"{c.Nome}\"? As transações desta categoria ficarão sem categoria.", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => categorias.ExcluirAsync(c.Id)))
        {
            Notificacao.Sucesso("Categoria excluída.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }
}
