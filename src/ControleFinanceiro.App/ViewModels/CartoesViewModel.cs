using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;

namespace ControleFinanceiro.App.ViewModels;

public partial class CartoesViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    ICartaoService cartoes,
    IContaService contas) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private IReadOnlyList<CartaoResumo> _cartoes = [];
    [ObservableProperty] private IReadOnlyList<Conta> _contas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSelecionado))]
    private CartaoResumo? _selecionado;

    [ObservableProperty] private IReadOnlyList<FaturaResumo> _faturas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodePagar))]
    private FaturaResumo? _faturaSelecionada;

    [ObservableProperty] private IReadOnlyList<Transacao> _lancamentos = [];

    // Pagamento de fatura
    [ObservableProperty] private bool _pagando;
    [ObservableProperty] private Conta? _contaPagamento;
    [ObservableProperty] private DateTime? _dataPagamento = DateTime.Today;

    // Cadastro
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(EditandoExistente))]
    private CartaoCredito? _emEdicao;

    [ObservableProperty] private Conta? _contaPagamentoEdicao;

    public bool TemSelecionado => Selecionado is not null;
    public bool Editando => EmEdicao is not null;
    public bool EditandoExistente => EmEdicao?.Id > 0;
    public string TituloEditor => EmEdicao?.Id > 0 ? "Editar cartão" : "Novo cartão";
    public bool PodePagar => FaturaSelecionada is { Paga: false, Total: > 0 };
    public IReadOnlyList<string> Cores => Paleta.Cores;
    public IReadOnlyList<string> Bandeiras { get; } = ["Visa", "Mastercard", "Elo", "American Express", "Hipercard", "Outra"];

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var idSelecionado = Selecionado?.Cartao.Id;
        Contas = await contas.ListarAsync();
        Cartoes = await cartoes.ListarComResumoAsync();
        Selecionado = Cartoes.FirstOrDefault(c => c.Cartao.Id == idSelecionado) ?? Cartoes.FirstOrDefault();
    });

    partial void OnSelecionadoChanged(CartaoResumo? value) => _ = ExecutarAsync(CarregarFaturasAsync);

    partial void OnFaturaSelecionadaChanged(FaturaResumo? value)
    {
        Pagando = false;
        _ = ExecutarAsync(CarregarLancamentosAsync);
    }

    private async Task CarregarFaturasAsync()
    {
        if (Selecionado is null)
        {
            Faturas = [];
            FaturaSelecionada = null;
            return;
        }

        var mesAnterior = FaturaSelecionada?.MesReferencia;
        Faturas = await cartoes.ListarFaturasAsync(Selecionado.Cartao.Id);
        FaturaSelecionada = Faturas.FirstOrDefault(f => f.MesReferencia == mesAnterior)
                            ?? Faturas.FirstOrDefault(f => f.MesReferencia == Selecionado.MesFaturaAtual)
                            ?? Faturas.FirstOrDefault();
    }

    private async Task CarregarLancamentosAsync()
    {
        Lancamentos = Selecionado is null || FaturaSelecionada is null
            ? []
            : await cartoes.ListarLancamentosFaturaAsync(Selecionado.Cartao.Id, FaturaSelecionada.MesReferencia);
    }

    [RelayCommand]
    private void IniciarPagamento()
    {
        if (!PodePagar || Selecionado is null) return;
        ContaPagamento = Contas.FirstOrDefault(c => c.Id == Selecionado.Cartao.ContaPagamentoId) ?? Contas.FirstOrDefault();
        DataPagamento = FaturaSelecionada!.Vencimento.ToDateTime(TimeOnly.MinValue) < DateTime.Today
            ? DateTime.Today
            : FaturaSelecionada.Vencimento.ToDateTime(TimeOnly.MinValue);
        Pagando = true;
    }

    [RelayCommand]
    private void CancelarPagamento() => Pagando = false;

    [RelayCommand]
    private async Task ConfirmarPagamento()
    {
        if (Selecionado is null || FaturaSelecionada is null) return;
        if (ContaPagamento is null)
        {
            Notificacao.Aviso("Selecione a conta de pagamento.");
            return;
        }

        var cartao = Selecionado.Cartao;
        var fatura = FaturaSelecionada;
        if (await ExecutarAsync(() => cartoes.PagarFaturaAsync(cartao.Id, fatura.MesReferencia, ContaPagamento.Id,
                DateOnly.FromDateTime(DataPagamento ?? DateTime.Today))))
        {
            Notificacao.Sucesso($"Fatura de {fatura.Descricao} paga com {ContaPagamento.Nome}.");
            Pagando = false;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private void Novo()
    {
        EmEdicao = new CartaoCredito { DiaFechamento = 1, DiaVencimento = 10, Bandeira = "Visa" };
        ContaPagamentoEdicao = Contas.FirstOrDefault();
    }

    [RelayCommand]
    private void Editar(CartaoResumo? resumo)
    {
        if (resumo is null) return;
        var c = resumo.Cartao;
        EmEdicao = new CartaoCredito
        {
            Id = c.Id, CriadoEm = c.CriadoEm, Nome = c.Nome, Bandeira = c.Bandeira, Limite = c.Limite,
            DiaFechamento = c.DiaFechamento, DiaVencimento = c.DiaVencimento, ContaPagamentoId = c.ContaPagamentoId,
            Cor = c.Cor, Ativo = c.Ativo,
        };
        ContaPagamentoEdicao = Contas.FirstOrDefault(x => x.Id == c.ContaPagamentoId);
    }

    [RelayCommand]
    private void Cancelar() => EmEdicao = null;

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Cartoes.FirstOrDefault(c => c.Cartao.Id == EmEdicao?.Id));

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
        EmEdicao.ContaPagamentoId = ContaPagamentoEdicao?.Id;
        if (await ExecutarAsync(() => cartoes.SalvarAsync(EmEdicao)))
        {
            Notificacao.Sucesso("Cartão salvo.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task Excluir(CartaoResumo? resumo)
    {
        if (resumo is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir cartão", $"Deseja excluir o cartão \"{resumo.Cartao.Nome}\"?", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => cartoes.ExcluirAsync(resumo.Cartao.Id)))
        {
            Notificacao.Sucesso("Cartão excluído.");
            EmEdicao = null;
            Selecionado = null;
            await CarregarAsync();
        }
    }
}
