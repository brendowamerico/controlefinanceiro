using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Apresentacao.ViewModels;

public partial class CartoesViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    ICartaoService cartoes,
    IContaService contas,
    IServiceProvider servicos) : PaginaViewModel(notificacao)
{
    /// <summary>Abre Transações com a transferência para o cartão selecionado (abater a fatura ou aumentar o limite).</summary>
    [RelayCommand]
    private void TransferirParaCartao()
    {
        if (Selecionado is null) return;
        servicos.GetRequiredService<TransacoesViewModel>().TransferirParaCartaoAoCarregar(Selecionado.Cartao.Id);
        servicos.GetRequiredService<INavegacao>().NavegarPara<TransacoesViewModel>();
    }

    [ObservableProperty] private IReadOnlyList<CartaoResumo> _cartoes = [];
    [ObservableProperty] private IReadOnlyList<Conta> _contas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSelecionado))]
    private CartaoResumo? _selecionado;

    [ObservableProperty] private IReadOnlyList<FaturaResumo> _faturas = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodePagar), nameof(TemFaturaAnterior), nameof(TemProximaFatura))]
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

    private int? _cartaoAoAbrir;
    private DateOnly? _faturaAoAbrir;

    /// <summary>Faz a próxima abertura da página mostrar este cartão e esta fatura (ex.: vindo do alerta do Dashboard).</summary>
    public void AbrirAoCarregar(int cartaoId, DateOnly? mesFatura)
    {
        _cartaoAoAbrir = cartaoId;
        _faturaAoAbrir = mesFatura;
    }

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        var idSelecionado = _cartaoAoAbrir ?? Selecionado?.Cartao.Id;
        _cartaoAoAbrir = null;
        Contas = await contas.ListarAsync();
        Cartoes = await cartoes.ListarComResumoAsync();
        Selecionado = Cartoes.FirstOrDefault(c => c.Cartao.Id == idSelecionado) ?? Cartoes.FirstOrDefault();
    });

    partial void OnSelecionadoChanged(CartaoResumo? value) => _ = CarregarUltimoAsync(CarregarFaturasAsync);

    partial void OnFaturaSelecionadaChanged(FaturaResumo? value)
    {
        Pagando = false;
        _ = CarregarUltimoAsync(CarregarLancamentosAsync);
    }

    private async Task CarregarFaturasAsync(CancellationToken ct)
    {
        if (Selecionado is null)
        {
            Faturas = [];
            FaturaSelecionada = null;
            return;
        }

        var mesAnterior = _faturaAoAbrir ?? FaturaSelecionada?.MesReferencia;
        _faturaAoAbrir = null;
        var faturas = await cartoes.ListarFaturasAsync(Selecionado.Cartao.Id);
        ct.ThrowIfCancellationRequested();
        Faturas = faturas;
        FaturaSelecionada = Faturas.FirstOrDefault(f => f.MesReferencia == mesAnterior)
                            ?? Faturas.FirstOrDefault(f => f.MesReferencia == Selecionado.MesFaturaAtual)
                            ?? Faturas.FirstOrDefault();
    }

    private async Task CarregarLancamentosAsync(CancellationToken ct)
    {
        var lancamentos = Selecionado is null || FaturaSelecionada is null
            ? []
            : await cartoes.ListarLancamentosFaturaAsync(Selecionado.Cartao.Id, FaturaSelecionada.MesReferencia);
        ct.ThrowIfCancellationRequested();
        Lancamentos = lancamentos;
    }

    /// <summary>Escolhe o cartão tocando nele (celular, sem lista com seleção).</summary>
    [RelayCommand]
    private void Selecionar(CartaoResumo? resumo)
    {
        if (resumo is not null) Selecionado = resumo;
    }

    public bool TemFaturaAnterior => FaturaSelecionada is { } atual && Faturas.Any(f => f.MesReferencia < atual.MesReferencia);
    public bool TemProximaFatura => FaturaSelecionada is { } atual && Faturas.Any(f => f.MesReferencia > atual.MesReferencia);

    [RelayCommand]
    private void FaturaAnterior()
    {
        if (FaturaSelecionada is { } atual &&
            Faturas.Where(f => f.MesReferencia < atual.MesReferencia).MaxBy(f => f.MesReferencia) is { } anterior)
            FaturaSelecionada = anterior;
    }

    [RelayCommand]
    private void ProximaFatura()
    {
        if (FaturaSelecionada is { } atual &&
            Faturas.Where(f => f.MesReferencia > atual.MesReferencia).MinBy(f => f.MesReferencia) is { } proxima)
            FaturaSelecionada = proxima;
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
            Cor = c.Cor, Ativo = c.Ativo, Final = c.Final,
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
