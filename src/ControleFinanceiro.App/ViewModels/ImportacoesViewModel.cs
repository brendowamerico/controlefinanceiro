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

    // ===================== Etapa 2: conferência e aprovação =====================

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
        ItensView.Refresh();
        Etapa = EtapaImportacao.Conferencia;
    });

    private ICollectionView CriarView()
    {
        var view = CollectionViewSource.GetDefaultView(Itens);
        view.Filter = o => o is ItemConferenciaViewModel item && FiltroStatus switch
        {
            "Pendentes" => item.Status == StatusItemImportacao.Pendente,
            "Aprovados" => item.Status == StatusItemImportacao.Aprovado,
            "Ignorados" => item.Status == StatusItemImportacao.Ignorado,
            _ => true,
        };
        return view;
    }

    partial void OnFiltroStatusChanged(string value)
    {
        foreach (var item in Itens) item.Selecionado = false;
        _itensView?.Refresh();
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
        var visiveis = ItensView.Cast<ItemConferenciaViewModel>().ToList();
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

        var selecionados = Itens.Where(i => i.Selecionado).ToList();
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
                    "Os lançamentos que a importação criou em Transações serão excluídos (alterações feitas neles serão perdidas). " +
                    "Lançamentos manuais que tinham sido conciliados voltam a ficar pendentes.",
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

/// <summary>Uma linha da conferência do extrato.</summary>
public partial class ItemConferenciaViewModel : ObservableObject
{
    private readonly ItemImportacao _item;

    public ItemConferenciaViewModel(ItemImportacao item, IReadOnlyList<Categoria> categorias, Transacao? correspondente)
    {
        _item = item;
        Categorias = categorias;
        Correspondente = correspondente;
        Descricao = item.Descricao;
        Categoria = categorias.FirstOrDefault(c => c.Id == item.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == item.SubcategoriaId);
    }

    public int Id => _item.Id;
    public DateOnly Data => _item.Data;
    public string? Documento => _item.Documento;
    public string DescricaoOriginal => _item.DescricaoOriginal;

    /// <summary>Tipo da operação no extrato (ex.: "COMPRA CARTAO VISA", "PIX RECEBIDO"), exibido como apoio à descrição.</summary>
    public string? TipoOperacao
    {
        get
        {
            var primeiraLinha = _item.DescricaoOriginal.Split(" / ")[0];
            var tipo = System.Text.RegularExpressions.Regex.Replace(primeiraLinha, @"^\d+-", string.Empty).Trim();
            return tipo.Length == 0 || string.Equals(tipo, Descricao, StringComparison.OrdinalIgnoreCase) ? null : tipo;
        }
    }
    public decimal Valor => _item.Valor;
    public decimal? SaldoApos => _item.SaldoApos;
    public StatusItemImportacao Status => _item.Status;
    public bool Duplicado => _item.Duplicado;
    public bool Editavel => Status != StatusItemImportacao.Aprovado;
    public IReadOnlyList<Categoria> Categorias { get; }
    public Transacao? Correspondente { get; }

    public string Situacao => Status switch
    {
        StatusItemImportacao.Aprovado => "Aprovado",
        StatusItemImportacao.Ignorado when Duplicado => "Já importado",
        StatusItemImportacao.Ignorado => "Ignorado",
        _ when Correspondente is not null => "Conciliar",
        _ => "Pendente",
    };

    public string? Dica => Correspondente is not null && Status == StatusItemImportacao.Pendente
        ? $"Será conciliado com o lançamento manual \"{Correspondente.Descricao}\" de {Correspondente.Data:dd/MM/yyyy}"
        : Duplicado ? "Este lançamento já existe no sistema (importado anteriormente)." : DescricaoOriginal;

    [ObservableProperty] private bool _selecionado;
    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias))]
    private Categoria? _categoria;

    [ObservableProperty] private Subcategoria? _subcategoria;

    /// <summary>Subcategorias da categoria escolhida (a lista muda junto com a categoria).</summary>
    public IReadOnlyList<Subcategoria> Subcategorias => Categoria?.Subcategorias.ToList() ?? [];
    public bool TemSubcategorias => Subcategorias.Count > 0;

    partial void OnCategoriaChanged(Categoria? value)
    {
        if (Subcategoria is not null && Subcategoria.CategoriaId != value?.Id)
            Subcategoria = null;
    }
}
