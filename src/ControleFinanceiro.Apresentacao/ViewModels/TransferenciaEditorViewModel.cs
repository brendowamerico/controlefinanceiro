using CommunityToolkit.Mvvm.ComponentModel;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Apresentacao.ViewModels;

/// <summary>Modo escolhido no editor; o "para o cartão" se desdobra em abater a fatura ou aumentar o limite.</summary>
public enum ModoTransferencia { EntreContas, ParaCartao, DoCartao }

/// <summary>Editor da transferência: entre contas, da conta para o cartão (abater fatura ou aumentar limite) ou resgate de limite.</summary>
public partial class TransferenciaEditorViewModel : ObservableObject
{
    private readonly Transferencia _original;

    public TransferenciaEditorViewModel(Transferencia original, IReadOnlyList<Conta> contas, IReadOnlyList<CartaoCredito> cartoes)
    {
        _original = original;
        Contas = contas;
        Cartoes = cartoes;

        Valor = original.Valor;
        Data = original.Data.ToDateTime(TimeOnly.MinValue);
        Descricao = original.Descricao;
        Observacao = original.Observacao;
        Pendente = original.Situacao == SituacaoTransacao.Pendente;
        ContaOrigem = contas.FirstOrDefault(c => c.Id == original.ContaOrigemId) ?? contas.FirstOrDefault();
        ContaDestino = contas.FirstOrDefault(c => c.Id == original.ContaDestinoId)
                       ?? contas.FirstOrDefault(c => c.Id != ContaOrigem?.Id) ?? contas.FirstOrDefault();
        Cartao = cartoes.FirstOrDefault(c => c.Id == original.CartaoCreditoId) ?? cartoes.FirstOrDefault();
        AumentarLimite = original.Tipo == TipoTransferencia.AumentoDeLimite;
        Modo = original.Tipo switch
        {
            TipoTransferencia.PagamentoAntecipado or TipoTransferencia.AumentoDeLimite => ModoTransferencia.ParaCartao,
            TipoTransferencia.ResgateDeLimite => ModoTransferencia.DoCartao,
            _ => ModoTransferencia.EntreContas,
        };
        _mesFaturaOriginal = original.MesFatura;
        AtualizarFaturas();
    }

    private readonly DateOnly? _mesFaturaOriginal;

    public int Id => _original.Id;
    public bool Novo => _original.Id == 0;
    public string Titulo => Novo ? "Nova transferência" : "Editar transferência";
    public IReadOnlyList<Conta> Contas { get; }
    public IReadOnlyList<CartaoCredito> Cartoes { get; }
    public bool TemCartoes => Cartoes.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EhEntreContas), nameof(EhParaCartao), nameof(EhDoCartao), nameof(MostraOrigemConta),
        nameof(MostraDestinoConta), nameof(MostraCartao), nameof(MostraFatura), nameof(PermitePendente), nameof(Tipo), nameof(Efeito))]
    private ModoTransferencia _modo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostraFatura), nameof(Tipo), nameof(Efeito))]
    private bool _aumentarLimite;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private Conta? _contaOrigem;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private Conta? _contaDestino;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private CartaoCredito? _cartao;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private decimal _valor;
    [ObservableProperty] private DateTime? _data;
    [ObservableProperty] private string? _descricao;
    [ObservableProperty] private string? _observacao;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private bool _pendente;
    [ObservableProperty] private IReadOnlyList<DateOnly> _faturas = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Efeito))] private DateOnly _mesFatura;

    // Pílulas do modo (RadioButton ligado a bool).
    public bool EhEntreContas { get => Modo == ModoTransferencia.EntreContas; set { if (value) Modo = ModoTransferencia.EntreContas; } }
    public bool EhParaCartao { get => Modo == ModoTransferencia.ParaCartao; set { if (value) Modo = ModoTransferencia.ParaCartao; } }
    public bool EhDoCartao { get => Modo == ModoTransferencia.DoCartao; set { if (value) Modo = ModoTransferencia.DoCartao; } }

    public bool MostraOrigemConta => Modo != ModoTransferencia.DoCartao;
    public bool MostraDestinoConta => Modo != ModoTransferencia.ParaCartao;
    public bool MostraCartao => Modo != ModoTransferencia.EntreContas;
    public bool MostraFatura => Modo == ModoTransferencia.ParaCartao && !AumentarLimite;
    public bool PermitePendente => Modo == ModoTransferencia.EntreContas;

    public TipoTransferencia Tipo => Modo switch
    {
        ModoTransferencia.ParaCartao => AumentarLimite ? TipoTransferencia.AumentoDeLimite : TipoTransferencia.PagamentoAntecipado,
        ModoTransferencia.DoCartao => TipoTransferencia.ResgateDeLimite,
        _ => TipoTransferencia.EntreContas,
    };

    /// <summary>O que vai acontecer, em uma frase, para o usuário conferir antes de salvar.</summary>
    public string Efeito
    {
        get
        {
            var valor = Valor.ToString("C");
            // Na edição o limite já inclui o efeito gravado: mostra a partir do limite sem ele.
            var limiteBase = (Cartao?.Limite ?? 0) - (!Novo && _original.CartaoCreditoId == Cartao?.Id ? _original.EfeitoNoLimite : 0);
            return Tipo switch
            {
                TipoTransferencia.EntreContas =>
                    $"Sai {valor} de {ContaOrigem?.Nome ?? "—"} e entra em {ContaDestino?.Nome ?? "—"}" +
                    (Pendente ? ", como agendada (pendente)." : ".") + " Não conta como receita nem despesa.",
                TipoTransferencia.PagamentoAntecipado =>
                    $"Sai {valor} de {ContaOrigem?.Nome ?? "—"} e entra como crédito na fatura {MesFatura:MM/yyyy} de {Cartao?.Nome ?? "—"}: " +
                    "abate o valor a pagar e libera limite. O limite total não muda.",
                TipoTransferencia.AumentoDeLimite =>
                    $"Sai {valor} de {ContaOrigem?.Nome ?? "—"} e fica como garantia de {Cartao?.Nome ?? "—"}: " +
                    $"o limite total passa de {limiteBase:C} para {limiteBase + Valor:C}. A fatura não muda.",
                _ =>
                    $"A garantia de {Cartao?.Nome ?? "—"} volta para {ContaDestino?.Nome ?? "—"}: " +
                    $"o limite total passa de {limiteBase:C} para {limiteBase - Valor:C}.",
            };
        }
    }

    partial void OnCartaoChanged(CartaoCredito? value) => AtualizarFaturas();
    partial void OnDataChanged(DateTime? value) => AtualizarFaturas();

    /// <summary>
    /// Faturas oferecidas para o pagamento antecipado. A sugerida é a fechada ainda não vencida (paga-se antes do vencimento)
    /// ou, depois do vencimento dela, a fatura em aberto.
    /// </summary>
    private void AtualizarFaturas()
    {
        if (Cartao is null) return;
        var data = DateOnly.FromDateTime(Data ?? DateTime.Today);
        var aberta = Cartao.CalcularMesFatura(data);
        var fechada = aberta.AddMonths(-1);
        var sugerida = data <= Cartao.CalcularVencimento(fechada) ? fechada : aberta;

        Faturas = Enumerable.Range(-2, 5).Select(aberta.AddMonths).ToList();
        MesFatura = _mesFaturaOriginal is { } original && Faturas.Contains(original) && Novo == false ? original : sugerida;
    }

    public Transferencia Montar() => new()
    {
        Id = _original.Id,
        CriadoEm = _original.CriadoEm,
        Tipo = Tipo,
        Data = DateOnly.FromDateTime(Data ?? DateTime.Today),
        Valor = Valor,
        Descricao = Descricao,
        Observacao = Observacao,
        ContaOrigemId = MostraOrigemConta ? ContaOrigem?.Id : null,
        ContaDestinoId = MostraDestinoConta ? ContaDestino?.Id : null,
        CartaoCreditoId = MostraCartao ? Cartao?.Id : null,
        MesFatura = MostraFatura ? MesFatura : null,
        Situacao = PermitePendente && Pendente ? SituacaoTransacao.Pendente : SituacaoTransacao.Efetivada,
    };
}
