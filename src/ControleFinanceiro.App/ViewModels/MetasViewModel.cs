using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Cartão de uma meta com os textos prontos para exibição.</summary>
public sealed record CartaoMeta(SituacaoMeta Situacao)
{
    public Meta Meta => Situacao.Meta;
    public string Progresso => $"{Situacao.ValorAtual:C} de {Meta.ValorAlvo:C}";
    public string Origem => Meta.Conta is { } conta ? $"Saldo da conta {conta.Nome}" : "Valor informado manualmente";

    public string Andamento => Situacao switch
    {
        { Concluida: true } => "Meta alcançada! 🎉",
        { Atrasada: true } => $"Prazo passou ({Meta.DataAlvo:dd/MM/yyyy}). Faltam {Situacao.Falta:C}.",
        { PorMes: { } porMes } => $"Guarde {porMes:C} por mês até {Meta.DataAlvo:MM/yyyy} (faltam {Situacao.Falta:C}).",
        _ => $"Faltam {Situacao.Falta:C}.",
    };
}

/// <summary>Metas de economia: cadastro e acompanhamento.</summary>
public partial class MetasViewModel(INotificacao notificacao, IDialogos dialogos, IMetaService metas, IContaService contas) : PaginaViewModel(notificacao)
{
    private static readonly Conta SemConta = new() { Id = 0, Nome = "Nenhuma — informo o valor guardado" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMetas), nameof(TotalGuardado), nameof(TotalAlvo))]
    private IReadOnlyList<CartaoMeta> _lista = [];

    [ObservableProperty] private IReadOnlyList<Conta> _contas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(EditandoExistente), nameof(ValorManual))]
    private Meta? _emEdicao;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValorManual))]
    private Conta? _contaEdicao;

    [ObservableProperty] private DateTime? _dataAlvoEdicao;

    public bool TemMetas => Lista.Count > 0;
    public decimal TotalGuardado => Lista.Sum(m => Math.Min(m.Situacao.ValorAtual, m.Meta.ValorAlvo));
    public decimal TotalAlvo => Lista.Sum(m => m.Meta.ValorAlvo);
    public bool Editando => EmEdicao is not null;
    public bool EditandoExistente => EmEdicao?.Id > 0;
    public string TituloEditor => EditandoExistente ? "Editar meta" : "Nova meta";
    public bool ValorManual => ContaEdicao is null || ContaEdicao.Id == 0;
    public IReadOnlyList<string> Cores => Paleta.Cores;

    public override Task CarregarAsync() => CarregarUltimoAsync(async ct =>
    {
        var lista = await metas.ListarAsync();
        var listaContas = await contas.ListarAsync();
        ct.ThrowIfCancellationRequested();
        Lista = lista.Select(s => new CartaoMeta(s)).ToList();
        Contas = new[] { SemConta }.Concat(listaContas).ToList();
    });

    [RelayCommand]
    private void Nova() => Editar(new Meta());

    [RelayCommand]
    private void EditarMeta(CartaoMeta? cartao)
    {
        if (cartao is null) return;
        var m = cartao.Meta;
        Editar(new Meta
        {
            Id = m.Id, CriadoEm = m.CriadoEm, Nome = m.Nome, ValorAlvo = m.ValorAlvo, DataAlvo = m.DataAlvo,
            ContaId = m.ContaId, ValorGuardado = m.ValorGuardado, Cor = m.Cor, Observacao = m.Observacao,
        });
    }

    private void Editar(Meta meta)
    {
        EmEdicao = meta;
        ContaEdicao = Contas.FirstOrDefault(c => c.Id == (meta.ContaId ?? 0)) ?? SemConta;
        DataAlvoEdicao = meta.DataAlvo?.ToDateTime(TimeOnly.MinValue);
    }

    [RelayCommand]
    private void Cancelar() => EmEdicao = null;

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
        EmEdicao.ContaId = ValorManual ? null : ContaEdicao!.Id;
        EmEdicao.DataAlvo = DataAlvoEdicao is { } data ? DateOnly.FromDateTime(data) : null;
        if (await ExecutarAsync(() => metas.SalvarAsync(EmEdicao)))
        {
            Notificacao.Sucesso("Meta salva.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Lista.FirstOrDefault(m => m.Meta.Id == EmEdicao?.Id));

    [RelayCommand]
    private async Task Excluir(CartaoMeta? cartao)
    {
        if (cartao is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir meta", $"Deseja excluir a meta \"{cartao.Meta.Nome}\"? O dinheiro nas contas não é alterado.",
                "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => metas.ExcluirAsync(cartao.Meta.Id)))
        {
            Notificacao.Sucesso("Meta excluída.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }
}
