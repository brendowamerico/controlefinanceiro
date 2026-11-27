using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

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
    [ObservableProperty] private ArquivoLido? _arquivo;
    [ObservableProperty] private string _nomeArquivo = string.Empty;
    [ObservableProperty] private IReadOnlyList<Conta> _contas = [];
    [ObservableProperty] private Conta? _contaDestino;
    [ObservableProperty] private bool _contaReconhecida;
    [ObservableProperty] private bool _criarNovaConta;
    [ObservableProperty] private string _nomeNovaConta = string.Empty;
    private string _caminhoArquivo = string.Empty;

    // ---------- Conferência ----------
    [ObservableProperty] private Importacao? _importacao;
    [ObservableProperty] private ConferenciaSaldo? _conferenciaSaldo;
    [ObservableProperty] private string _filtroStatus = "Pendentes";
    [ObservableProperty] private int _qtdPendentes;
    [ObservableProperty] private int _qtdAprovados;
    [ObservableProperty] private int _qtdIgnorados;
    [ObservableProperty] private int _qtdSelecionados;
    [ObservableProperty] private bool _extratoConsistente;

    public ObservableCollection<ItemConferenciaViewModel> Itens { get; } = new();
    public ICollectionView ItensView => _itensView ??= CriarView();
    private ICollectionView? _itensView;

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
        var caminho = dialogos.SelecionarArquivo("Selecione o extrato bancário",
            "Extratos (*.pdf;*.ofx)|*.pdf;*.ofx|PDF (*.pdf)|*.pdf|OFX (*.ofx)|*.ofx");
        if (caminho is null) return;
        await AbrirArquivoAsync(caminho);
    }

    /// <summary>Lê o arquivo e mostra a prévia com os dados do extrato e a conta de destino.</summary>
    public async Task AbrirArquivoAsync(string caminho)
    {
        await ExecutarAsync(async () =>
        {
            var lido = await importacoes.LerArquivoAsync(caminho);
            Contas = await contas.ListarAsync();

            var encontrada = await importacoes.LocalizarContaAsync(lido.Extrato);
            ContaReconhecida = encontrada is not null;
            ContaDestino = Contas.FirstOrDefault(c => c.Id == encontrada?.Id) ?? Contas.FirstOrDefault();
            CriarNovaConta = encontrada is null && !string.IsNullOrWhiteSpace(lido.Extrato.NumeroConta) || Contas.Count == 0;
            NomeNovaConta = SugerirNomeConta(lido);

            _caminhoArquivo = caminho;
            NomeArquivo = Path.GetFileName(caminho);
            Arquivo = lido;
            Etapa = EtapaImportacao.Previa;
        });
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
                "Deseja também desfazer esses lançamentos? Lançamentos manuais que foram conciliados voltam a ficar pendentes.",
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
