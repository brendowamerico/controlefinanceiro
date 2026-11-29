using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Core.Util;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Um empréstimo na lista, com os textos já prontos para a tela.</summary>
public sealed record LinhaDivida(SituacaoDivida Situacao, DateOnly Hoje)
{
    public Divida Divida => Situacao.Divida;
    public bool EuDevo => Divida.EuDevo;
    public string Titulo => Divida.Pessoa is { } pessoa ? $"{Divida.Descricao} · {pessoa}" : Divida.Descricao;
    public string Andamento => $"{Situacao.ParcelasPagas} de {Divida.Parcelas} {(EuDevo ? "pagas" : "recebidas")} · " +
                               $"{Situacao.ValorPago:C} {(EuDevo ? "pagos" : "recebidos")} · faltam {Situacao.SaldoRestante:C}";
    public string? Proxima => Situacao.Proxima is { } p
        ? $"Próxima: {p.Parcela}/{Divida.Parcelas} em {p.Data:dd/MM/yyyy} · {p.Valor:C}"
        : null;
    public bool ProximaAtrasada => Situacao.Proxima is { } p && p.Data < Hoje;
    public string? Taxa => Situacao.TaxaMensal is { } taxa ? $"Juros: {Divida.Juros:C} no total (≈ {taxa:P2} ao mês)" : null;
    public string TextoBotao => EuDevo ? "Pagar parcela" : "Receber parcela";
}

/// <summary>Tela Empréstimos: o que você deve e o que te devem, parcelas, pagamentos e o editor.</summary>
public partial class EmprestimosViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    IDividaService dividas,
    IContaService contas) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private IReadOnlyList<LinhaDivida> _lista = [];
    [ObservableProperty] private IReadOnlyList<LinhaDivida> _todas = [];
    [ObservableProperty] private string _filtro = "Em aberto";
    [ObservableProperty] private decimal _totalDevo;
    [ObservableProperty] private decimal _totalAReceber;
    [ObservableProperty] private string? _proximoVencimento;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando))]
    private EditorDividaViewModel? _editor;

    public bool Editando => Editor is not null;
    public bool Vazia => Lista.Count == 0;
    private IReadOnlyList<Conta> _contas = [];

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        _contas = await contas.ListarAsync();
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        Todas = (await dividas.ListarAsync()).Select(s => new LinhaDivida(s, hoje)).ToList();

        var abertas = Todas.Where(l => !l.Situacao.Quitada).ToList();
        TotalDevo = abertas.Where(l => l.EuDevo).Sum(l => l.Situacao.SaldoRestante);
        TotalAReceber = abertas.Where(l => !l.EuDevo).Sum(l => l.Situacao.SaldoRestante);
        ProximoVencimento = abertas.Where(l => l.Situacao.Proxima is not null).MinBy(l => l.Situacao.Proxima!.Data) is { } proxima
            ? $"{proxima.Situacao.Proxima!.Data:dd/MM} · {proxima.Divida.Descricao}"
            : null;
        Filtrar();
    });

    partial void OnFiltroChanged(string value) => Filtrar();

    private void Filtrar()
    {
        Lista = Filtro switch
        {
            "Quitados" => Todas.Where(l => l.Situacao.Quitada).ToList(),
            "Todos" => Todas,
            _ => Todas.Where(l => !l.Situacao.Quitada).ToList(),
        };
        OnPropertyChanged(nameof(Vazia));
    }

    [RelayCommand]
    private void Novo(string? sentido)
    {
        if (_contas.Count == 0)
        {
            Notificacao.Aviso("Cadastre uma conta antes: as parcelas são pagas ou recebidas numa conta.");
            return;
        }

        var hoje = DateOnly.FromDateTime(DateTime.Today);
        Editor = new EditorDividaViewModel(new Divida
        {
            Sentido = sentido == "MeDevem" ? SentidoDivida.MeDevem : SentidoDivida.EuDevo,
            Data = hoje,
            PrimeiroVencimento = hoje.AddMonths(1),
            ContaId = _contas[0].Id,
        }, _contas);
    }

    [RelayCommand]
    private async Task Editar(LinhaDivida? linha)
    {
        if (linha is null) return;
        Divida? divida = null;
        if (await ExecutarAsync(async () => divida = await dividas.ObterAsync(linha.Divida.Id)) && divida is not null)
            Editor = new EditorDividaViewModel(divida, _contas);
    }

    [RelayCommand]
    private void Cancelar() => Editor = null;

    [RelayCommand]
    private async Task Salvar()
    {
        if (Editor is null) return;
        var divida = Editor.Montar();
        if (await ExecutarAsync(() => dividas.SalvarAsync(divida)))
        {
            Notificacao.Sucesso(Editor.Novo
                ? $"Cadastrado: {divida.Parcelas - divida.ParcelasPagasAntes} parcela(s) lançada(s) como pendentes na conta."
                : "Alterações salvas. As parcelas pendentes foram refeitas.");
            Editor = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task Excluir(LinhaDivida? linha)
    {
        linha ??= Todas.FirstOrDefault(l => l.Divida.Id == Editor?.Id);
        if (linha is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir empréstimo",
                $"Excluir \"{linha.Divida.Descricao}\"?\n\nAs parcelas pendentes saem das transações. As já pagas (ou recebidas) e a entrada inicial continuam no histórico.",
                "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => dividas.ExcluirAsync(linha.Divida.Id)))
        {
            Notificacao.Sucesso("Empréstimo excluído.");
            Editor = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task PagarProxima(LinhaDivida? linha)
    {
        if (linha?.Situacao.Proxima is not { } proxima) return;
        var acao = linha.EuDevo ? "pagamento" : "recebimento";
        if (!await dialogos.ConfirmarAsync(linha.EuDevo ? "Pagar parcela" : "Receber parcela",
                $"Registrar o {acao} da parcela {proxima.Parcela}/{linha.Divida.Parcelas} de \"{linha.Divida.Descricao}\" " +
                $"({proxima.Valor:C}) hoje, na conta {linha.Divida.Conta?.Nome}?",
                linha.EuDevo ? "Registrar pagamento" : "Registrar recebimento"))
            return;

        if (await ExecutarAsync(() => dividas.PagarProximaAsync(linha.Divida.Id, DateOnly.FromDateTime(DateTime.Today))))
        {
            Notificacao.Sucesso(linha.EuDevo ? "Parcela paga." : "Parcela recebida.");
            await CarregarAsync();
        }
    }
}

/// <summary>Editor do empréstimo, com o valor da parcela sugerido (valor ÷ parcelas) até o usuário digitar outro.</summary>
public partial class EditorDividaViewModel : ObservableObject
{
    private readonly Divida _original;
    private bool _parcelaDigitada;
    private bool _ajustando;

    public EditorDividaViewModel(Divida original, IReadOnlyList<Conta> contas)
    {
        _original = original;
        Contas = contas;
        _ajustando = true;
        EuDevo = original.Sentido == SentidoDivida.EuDevo;
        Descricao = original.Descricao;
        Pessoa = original.Pessoa;
        Conta = contas.FirstOrDefault(c => c.Id == original.ContaId) ?? contas.FirstOrDefault();
        ValorEmprestado = original.ValorEmprestado;
        Data = original.Data.ToDateTime(TimeOnly.MinValue);
        Parcelas = Math.Max(1, original.Parcelas);
        ValorParcela = original.ValorParcela;
        PrimeiroVencimento = original.PrimeiroVencimento.ToDateTime(TimeOnly.MinValue);
        ParcelasPagasAntes = original.ParcelasPagasAntes;
        RegistrarMovimentoInicial = original.RegistrarMovimentoInicial;
        Observacao = original.Observacao;
        _parcelaDigitada = original.Id != 0;
        _ajustando = false;
    }

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;
    public string Titulo => Novo ? "Novo empréstimo" : "Editar empréstimo";
    public IReadOnlyList<Conta> Contas { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EhMeDevem), nameof(TextoMovimentoInicial), nameof(RotuloPessoa), nameof(Resumo))]
    private bool _euDevo;

    public bool EhMeDevem { get => !EuDevo; set => EuDevo = !value; }

    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty] private string? _pessoa;
    [ObservableProperty] private Conta? _conta;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Resumo))] private decimal _valorEmprestado;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TextoMovimentoInicial))] private DateTime? _data;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Resumo))] private int _parcelas = 1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Resumo))] private decimal _valorParcela;
    [ObservableProperty] private DateTime? _primeiroVencimento;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Resumo))] private int _parcelasPagasAntes;
    [ObservableProperty] private bool _registrarMovimentoInicial = true;
    [ObservableProperty] private string? _observacao;

    public string RotuloPessoa => EuDevo ? "Quem emprestou (banco ou pessoa, opcional)" : "Para quem você emprestou (opcional)";

    public string TextoMovimentoInicial => EuDevo
        ? $"Lançar a entrada do dinheiro na conta em {Data:dd/MM/yyyy}"
        : $"Lançar a saída do dinheiro da conta em {Data:dd/MM/yyyy}";

    /// <summary>Total, juros e a taxa mensal aproximada, para conferir antes de salvar.</summary>
    public string Resumo
    {
        get
        {
            var total = ValorParcela * Parcelas;
            var texto = $"{Parcelas} × {ValorParcela:C} = {total:C}";
            if (total > ValorEmprestado && CalculoEmprestimo.TaxaMensal(ValorEmprestado, ValorParcela, Parcelas) is { } taxa)
                texto += $"\nJuros: {total - ValorEmprestado:C} (≈ {taxa:P2} ao mês)";
            else if (ValorEmprestado > 0)
                texto += "\nSem juros";
            if (ParcelasPagasAntes > 0) texto += $"\n{ParcelasPagasAntes} já paga(s) antes; serão lançadas {Math.Max(0, Parcelas - ParcelasPagasAntes)}.";
            return texto;
        }
    }

    partial void OnValorEmprestadoChanged(decimal value) => SugerirParcela();
    partial void OnParcelasChanged(int value) => SugerirParcela();
    partial void OnValorParcelaChanged(decimal value) { if (!_ajustando) _parcelaDigitada = true; }

    /// <summary>Sem juros, a parcela é o valor dividido pelas parcelas (os centavos do arredondamento ficam na primeira).</summary>
    private void SugerirParcela()
    {
        if (_parcelaDigitada || _ajustando || Parcelas < 1) return;
        _ajustando = true;
        ValorParcela = Math.Round(ValorEmprestado / Parcelas, 2);
        _ajustando = false;
    }

    public Divida Montar() => new()
    {
        Id = _original.Id,
        CriadoEm = _original.CriadoEm,
        Sentido = EuDevo ? SentidoDivida.EuDevo : SentidoDivida.MeDevem,
        Descricao = Descricao ?? string.Empty,
        Pessoa = Pessoa,
        ContaId = Conta?.Id ?? 0,
        ValorEmprestado = ValorEmprestado,
        Data = DateOnly.FromDateTime(Data ?? DateTime.Today),
        Parcelas = Parcelas,
        ValorParcela = ValorParcela,
        PrimeiroVencimento = DateOnly.FromDateTime(PrimeiroVencimento ?? DateTime.Today),
        ParcelasPagasAntes = ParcelasPagasAntes,
        RegistrarMovimentoInicial = RegistrarMovimentoInicial,
        Observacao = Observacao,
    };
}
