using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Apresentacao.ViewModels;

public enum EtapaImportacao { Historico, Previa, Conferencia }

public sealed record ResumoImportacao(Importacao Importacao, int Total, int Aprovados, int Ignorados, int Pendentes)
{
    public double Progresso => Total == 0 ? 0 : (Aprovados + Ignorados) * 100.0 / Total;
}

public partial class ImportacoesViewModel(
    INotificacao notificacao,
    IDialogos dialogos,
    IImportacaoService importacoes,
    IContaService contas,
    ICartaoService cartoes,
    ICategoriaService categorias) : PaginaViewModel(notificacao)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmHistorico), nameof(EmPrevia), nameof(EmConferencia))]
    private EtapaImportacao _etapa = EtapaImportacao.Historico;

    public bool EmHistorico => Etapa == EtapaImportacao.Historico;
    public bool EmPrevia => Etapa == EtapaImportacao.Previa;
    public bool EmConferencia => Etapa == EtapaImportacao.Conferencia;

    // ---------- Histórico ----------
    [ObservableProperty] private IReadOnlyList<ResumoImportacao> _historico = [];

    // ---------- Prévia ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MensagemLeitura))]
    private ArquivoLido? _arquivo;
    [ObservableProperty] private string _nomeArquivo = string.Empty;
    [ObservableProperty] private IReadOnlyList<Conta> _contas = [];
    [ObservableProperty] private Conta? _contaDestino;
    [ObservableProperty] private bool _contaReconhecida;
    [ObservableProperty] private bool _criarNovaConta;
    [ObservableProperty] private string _nomeNovaConta = string.Empty;
    private string _caminhoArquivo = string.Empty;

    /// <summary>O arquivo é a fatura de um cartão (reconhecido na leitura; o usuário pode trocar).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MensagemLeitura), nameof(TituloDados))]
    private bool _destinoCartao;

    public string TituloDados => DestinoCartao ? "Dados da fatura" : "Dados do extrato";

    /// <summary>Complemento da contagem de lançamentos lidos quando a leitura não encontrou divergências.</summary>
    public string MensagemLeitura => !DestinoCartao
        ? "lançamentos lidos. Saldos conferidos: saldo anterior + movimentações = saldo final."
        : Arquivo?.Extrato.TotalFatura is null
            ? "lançamentos lidos. A fatura não informa o total a pagar; confira o total na conferência."
            : "lançamentos lidos. Compras menos estornos conferem com o total da fatura.";
    [ObservableProperty] private IReadOnlyList<CartaoCredito> _cartoes = [];
    [ObservableProperty] private CartaoCredito? _cartaoDestino;
    [ObservableProperty] private bool _cartaoReconhecido;
    [ObservableProperty] private bool _criarNovoCartao;
    [ObservableProperty] private string _nomeNovoCartao = string.Empty;
    [ObservableProperty] private IReadOnlyList<DateOnly> _mesesFatura = [];
    [ObservableProperty] private DateOnly _mesFatura;

    // ---------- Conferência ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EhFatura), nameof(TituloConferencia))]
    private Importacao? _importacao;

    public bool EhFatura => Importacao?.EhFaturaCartao == true;
    public string TituloConferencia => EhFatura ? "Conferência da fatura" : "Conferência do extrato";
    [ObservableProperty] private ConferenciaSaldo? _conferenciaSaldo;
    [ObservableProperty] private string _filtroStatus = "Pendentes";
    [ObservableProperty] private int _qtdPendentes;
    [ObservableProperty] private int _qtdAprovados;
    [ObservableProperty] private int _qtdIgnorados;
    [ObservableProperty] private int _qtdSelecionados;
    [ObservableProperty] private bool _extratoConsistente;

    public ObservableCollection<ItemConferenciaViewModel> Itens { get; } = new();
    /// <summary>Os itens do filtro escolhido (Pendentes, Aprovados, Ignorados ou Todos).</summary>
    public ObservableCollection<ItemConferenciaViewModel> ItensVisiveis { get; } = new();

    public override async Task CarregarAsync()
    {
        if (EmConferencia && Importacao is not null)
        {
            await AbrirConferenciaAsync(Importacao.Id);
            return;
        }

        await CarregarHistoricoAsync();
    }

    private Task CarregarHistoricoAsync() => ExecutarAsync(async () =>
    {
        var lista = await importacoes.ListarAsync();
        Historico = lista.Select(i => new ResumoImportacao(i,
                i.Itens.Count,
                i.Itens.Count(x => x.Status == StatusItemImportacao.Aprovado),
                i.Itens.Count(x => x.Status == StatusItemImportacao.Ignorado),
                i.Itens.Count(x => x.Status == StatusItemImportacao.Pendente)))
            .ToList();
    });

    // ===================== Etapa 1: selecionar e ler o arquivo =====================

    [RelayCommand]
    private async Task SelecionarArquivo()
    {
        var caminho = dialogos.SelecionarArquivo("Selecione o extrato bancário ou a fatura do cartão",
            "Extratos e faturas (*.pdf;*.ofx)|*.pdf;*.ofx|PDF (*.pdf)|*.pdf|OFX (*.ofx)|*.ofx");
        if (caminho is null) return;
        await AbrirArquivoAsync(caminho);
    }

    /// <summary>Lê o arquivo e mostra a prévia com os dados do extrato e a conta de destino.</summary>
    public async Task AbrirArquivoAsync(string caminho)
    {
        await ExecutarAsync(async () =>
        {
            // PDF com senha (comum em faturas): pede a senha até abrir ou o usuário desistir. A senha não é guardada.
            ArquivoLido? lido = null;
            string? senha = null;
            while (lido is null)
            {
                try
                {
                    lido = await importacoes.LerArquivoAsync(caminho, senha);
                }
                catch (Core.PdfProtegidoException ex)
                {
                    senha = await dialogos.PedirSenhaAsync(ex.SenhaInformada ? "Senha incorreta" : "PDF protegido por senha",
                        ex.SenhaInformada
                            ? "A senha não abriu o arquivo. Tente de novo:"
                            : "Este arquivo tem senha. Em faturas de cartão ela costuma ser parte do CPF (veja o e-mail ou o aplicativo do banco). A senha só é usada para abrir o arquivo e não é guardada.");
                    if (senha is null) return;
                }
            }

            Contas = await contas.ListarAsync();
            Cartoes = await cartoes.ListarAsync();

            var fatura = lido.Extrato.EhFaturaCartao;
            var encontrada = fatura ? null : await importacoes.LocalizarContaAsync(lido.Extrato);
            ContaReconhecida = encontrada is not null;
            ContaDestino = Contas.FirstOrDefault(c => c.Id == encontrada?.Id) ?? Contas.FirstOrDefault();
            CriarNovaConta = encontrada is null && !string.IsNullOrWhiteSpace(lido.Extrato.NumeroConta) || Contas.Count == 0;
            NomeNovaConta = SugerirNomeConta(lido);

            var cartao = fatura ? await importacoes.LocalizarCartaoAsync(lido.Extrato) : null;
            CartaoReconhecido = cartao is not null;
            CriarNovoCartao = Cartoes.Count == 0;
            NomeNovoCartao = string.IsNullOrWhiteSpace(lido.Extrato.Banco) ? "Cartão" : lido.Extrato.Banco!.Split('(')[0].Trim();

            _caminhoArquivo = caminho;
            NomeArquivo = Path.GetFileName(caminho);
            Arquivo = lido;
            DestinoCartao = fatura;
            // Atribuído por último: o mês sugerido depende do arquivo e do cartão.
            CartaoDestino = Cartoes.FirstOrDefault(c => c.Id == cartao?.Id) ?? Cartoes.FirstOrDefault();
            AtualizarMesesFatura();
            Etapa = EtapaImportacao.Previa;
        });
    }

    partial void OnDestinoCartaoChanged(bool value)
    {
        // A validação muda com o destino: no extrato confere saldos; na fatura, a soma com o total a pagar.
        if (Arquivo is null || Arquivo.Extrato.EhFaturaCartao == value) return;
        Arquivo.Extrato.EhFaturaCartao = value;
        Arquivo = Arquivo with { Inconsistencias = Arquivo.Extrato.Validar() };
        AtualizarMesesFatura();
    }

    partial void OnCartaoDestinoChanged(CartaoCredito? value) => AtualizarMesesFatura();

    partial void OnCriarNovoCartaoChanged(bool value) => AtualizarMesesFatura();

    /// <summary>Meses oferecidos para a fatura (um ano antes e dois meses depois do sugerido), já com o sugerido escolhido.</summary>
    private void AtualizarMesesFatura()
    {
        if (Arquivo is null) return;
        var extrato = Arquivo.Extrato;
        var cartao = CriarNovoCartao || CartaoDestino is null
            ? new CartaoCredito { DiaVencimento = extrato.Vencimento?.Day ?? 10, DiaFechamento = extrato.Vencimento?.AddDays(-7).Day ?? 1 }
            : CartaoDestino;

        var sugerido = extrato.SugerirMesFatura(cartao);
        MesesFatura = Enumerable.Range(-12, 15).Select(sugerido.AddMonths).Reverse().ToList();
        MesFatura = sugerido;
    }

    private static string SugerirNomeConta(ArquivoLido lido)
    {
        var banco = lido.Extrato.Banco?.Split('(')[0].Trim();
        if (string.IsNullOrWhiteSpace(banco)) banco = "Conta";
        return string.IsNullOrWhiteSpace(lido.Extrato.NumeroConta) ? banco : $"{banco} {lido.Extrato.NumeroConta}";
    }

    [RelayCommand]
    private void CancelarPrevia()
    {
        Arquivo = null;
        Etapa = EtapaImportacao.Historico;
    }

    [RelayCommand]
    private async Task IniciarConferencia()
    {
        if (Arquivo is null) return;
        int? id = null;

        var ok = await ExecutarAsync(async () =>
        {
            if (DestinoCartao)
            {
                if (CriarNovoCartao && string.IsNullOrWhiteSpace(NomeNovoCartao))
                    throw new Core.RegraNegocioException("Informe o nome do novo cartão.");

                var cartao = CriarNovoCartao
                    ? await importacoes.CriarCartaoDaFaturaAsync(Arquivo.Extrato, NomeNovoCartao)
                    : CartaoDestino ?? throw new Core.RegraNegocioException("Selecione o cartão da fatura ou crie um novo.");

                id = await importacoes.CriarImportacaoFaturaAsync(Arquivo, Path.GetFileName(_caminhoArquivo), cartao.Id, MesFatura);
                return;
            }

            var conta = CriarNovaConta
                ? await importacoes.CriarContaDoExtratoAsync(Arquivo.Extrato, NomeNovaConta)
                : ContaDestino ?? throw new Core.RegraNegocioException("Selecione a conta de destino ou crie uma nova.");

            id = await importacoes.CriarImportacaoAsync(Arquivo, Path.GetFileName(_caminhoArquivo), conta.Id);
        });

        if (ok && id is not null)
        {
            Arquivo = null;
            FiltroStatus = "Pendentes";
            await AbrirConferenciaAsync(id.Value);
        }
    }

    [RelayCommand]
    private async Task VoltarAoHistorico()
    {
        Importacao = null;
        Itens.Clear();
        Etapa = EtapaImportacao.Historico;
        await CarregarHistoricoAsync();
    }

    [RelayCommand]
    private async Task Excluir(ResumoImportacao? resumo)
    {
        if (resumo is null) return;

        int escolha;
        if (resumo.Aprovados > 0)
        {
            escolha = await dialogos.EscolherAsync("Excluir importação",
                $"A importação \"{resumo.Importacao.NomeArquivo}\" já gerou {resumo.Aprovados} lançamento(s).\n\n" +
                "Deseja também desfazer esses lançamentos? Lançamentos manuais que foram conciliados voltam a ser como eram antes.",
                "Excluir e desfazer lançamentos", "Excluir só a importação", destrutivo: true);
        }
        else
        {
            escolha = await dialogos.ConfirmarAsync("Excluir importação",
                $"Deseja excluir a importação \"{resumo.Importacao.NomeArquivo}\"?", "Excluir", destrutivo: true) ? 1 : 0;
        }

        if (escolha == 0) return;

        if (await ExecutarAsync(() => importacoes.ExcluirAsync(resumo.Importacao.Id, desfazerTransacoes: escolha == 1)))
        {
            Notificacao.Sucesso("Importação excluída.");
            await CarregarHistoricoAsync();
        }
    }
}
