using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Uma aba da barra inferior.</summary>
public sealed partial class AbaMovel(string titulo, string icone, Type tipoPagina) : ObservableObject
{
    public string Titulo { get; } = titulo;

    /// <summary>Chave do ícone nos recursos (geometria).</summary>
    public string Icone { get; } = icone;

    public Type TipoPagina { get; } = tipoPagina;

    public Avalonia.Media.Geometry? Desenho =>
        Avalonia.Application.Current?.Resources.TryGetResource(Icone, null, out var recurso) == true ? recurso as Avalonia.Media.Geometry : null;

    [ObservableProperty] private bool _ativa;
}

public enum TipoAviso { Sucesso, Aviso, Erro }

/// <summary>Mensagem rápida mostrada acima da barra inferior.</summary>
public sealed record AvisoMovel(string Titulo, string Mensagem, TipoAviso Tipo)
{
    public bool EhSucesso => Tipo == TipoAviso.Sucesso;
    public bool EhAviso => Tipo == TipoAviso.Aviso;
    public bool EhErro => Tipo == TipoAviso.Erro;
}

/// <summary>Diálogo de confirmação (ou de duas opções) aberto sobre a tela.</summary>
public sealed class PerguntaMovel(string titulo, string mensagem, string primaria, string? secundaria, bool destrutivo)
{
    private readonly TaskCompletionSource<int> _resposta = new();

    public string Titulo { get; } = titulo;
    public string Mensagem { get; } = mensagem;
    public string Primaria { get; } = primaria;
    public string? Secundaria { get; } = secundaria;
    public bool TemSecundaria => Secundaria is not null;
    public bool Destrutivo { get; } = destrutivo;

    /// <summary>Pede um texto escondido (senha de um PDF), digitado em <see cref="Texto"/>.</summary>
    public bool PedeSenha { get; init; }

    public string Texto { get; set; } = string.Empty;
    public Task<int> Resposta => _resposta.Task;

    public void Responder(int opcao) => _resposta.TrySetResult(opcao);
}

/// <summary>
/// A "casca" do aplicativo no celular: abas na barra inferior, avisos rápidos e diálogos. Implementa a navegação e
/// as notificações usadas pelas telas compartilhadas.
/// </summary>
public sealed partial class ShellViewModel(IServiceProvider servicos) : ObservableObject, INavegacao, INotificacao
{
    private CancellationTokenSource? _fecharAviso;

    public IReadOnlyList<AbaMovel> Abas { get; } =
    [
        new("Início", "IconeInicio", typeof(DashboardViewModel)),
        new("Transações", "IconeLista", typeof(TransacoesViewModel)),
        new("Contas", "IconeConta", typeof(ContasViewModel)),
        new("Cartões", "IconeCartao", typeof(CartoesViewModel)),
        new("Mais", "IconeMaisOpcoes", typeof(MaisViewModel)),
    ];

    private AbaMovel AbaMais => Abas[^1];

    [ObservableProperty] private PaginaViewModel? _paginaAtual;
    [ObservableProperty] private bool _iniciando = true;
    [ObservableProperty] private string? _erroAoIniciar;
    [ObservableProperty] private AvisoMovel? _avisoAtual;
    [ObservableProperty] private PerguntaMovel? _pergunta;

    /// <summary>Versão nova do app publicada no GitHub (mostra a faixa "Atualizar").</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MostrarFaixaVersao))]
    private Core.Util.ReleaseGitHub? _novaVersao;

    /// <summary>Movimentações lidas das notificações dos bancos, esperando conferência.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MostrarFaixaNotificacoes), nameof(TextoFaixaNotificacoes))]
    private int _notificacoesPendentes;

    /// <summary>Lançadas sozinhas (bancos confiáveis) que ainda não foram revisadas.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MostrarFaixaNotificacoes), nameof(TextoFaixaNotificacoes))]
    private int _notificacoesParaRevisar;

    public string TextoFaixaNotificacoes => (NotificacoesPendentes, NotificacoesParaRevisar) switch
    {
        (> 0, > 0) => $"Bancos: {NotificacoesPendentes} para lançar · {NotificacoesParaRevisar} para revisar",
        (> 0, _) => $"Bancos: {NotificacoesPendentes} para lançar",
        _ => $"Bancos: {NotificacoesParaRevisar} para revisar",
    };

    /// <summary>Este APK lê as notificações dos bancos? (Só no Android, e não no APK gerado sem LerNotificacoes.)</summary>
    public bool NotificacoesDisponiveis => App.AcessoNotificacoes is not null;

    /// <summary>A tela aberta está num cadastro (ou pagamento)? As faixas somem: tocar nelas sairia e perderia o digitado.</summary>
    public bool EmEdicao => PaginaAtual switch
    {
        TransacoesViewModel t => t.Editando,
        ContasViewModel c => c.Editando,
        CartoesViewModel c => c.Editando || c.Pagando,
        OrcamentosViewModel o => o.Editando,
        RecorrenciasViewModel r => r.Editando,
        MetasViewModel m => m.Editando,
        EmprestimosViewModel e => e.Editando,
        CategoriasViewModel c => c.Editando,
        ImportacoesViewModel i => !i.EmHistorico,
        _ => false,
    };

    public bool MostrarFaixaNotificacoes => NotificacoesPendentes + NotificacoesParaRevisar > 0 && PaginaAtual is not NotificacoesBancosViewModel && !EmEdicao;

    public bool MostrarFaixaVersao => NovaVersao is not null && !EmEdicao;

    // Acompanha a tela aberta: entrar ou sair de um cadastro mostra/esconde as faixas.
    partial void OnPaginaAtualChanged(PaginaViewModel? oldValue, PaginaViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= TelaMudou;
        if (newValue is not null) newValue.PropertyChanged += TelaMudou;
        AtualizarFaixas();
    }

    private void TelaMudou(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Editando" or "Pagando" or "Editor" or "EmEdicao" or "EditorTransferencia" or "Etapa") AtualizarFaixas();
    }

    private bool _recarregarAoTerminarEdicao;

    private void AtualizarFaixas()
    {
        if (_recarregarAoTerminarEdicao && !EmEdicao && PaginaAtual is { } pagina)
        {
            _recarregarAoTerminarEdicao = false;
            _ = pagina.CarregarAsync();
        }

        OnPropertyChanged(nameof(EmEdicao));
        OnPropertyChanged(nameof(MostrarFaixaNotificacoes));
        OnPropertyChanged(nameof(MostrarFaixaVersao));
    }

    private Task? _carregamento;
    private string? _notificacaoEmLancamento;

    /// <summary>Tela de bloqueio (digital ou PIN), sobre todo o app.</summary>
    public BloqueioViewModel Bloqueio => servicos.GetRequiredService<BloqueioViewModel>();

    /// <summary>Prepara o banco (cria ou atualiza) e abre a primeira tela.</summary>
    public async Task IniciarAsync()
    {
        Bloqueio.BloquearSeAtivo();
        try
        {
            await Task.Run(async () =>
            {
                await InicializadorBanco.InicializarAsync(servicos.GetRequiredService<IDbContextFactory<AppDbContext>>());
                await servicos.GetRequiredService<IRecorrenciaService>().GerarAsync();
            });
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
            ErroAoIniciar = $"Não foi possível abrir os dados: {ex.Message}";
            return;
        }
        finally
        {
            Iniciando = false;
        }

        Abrir(Abas[0]);
        _ = Bloqueio.TentarDigitalAsync();

        // Lembretes: cria o alarme se faltar (sem remarcar), confere agora e abre o lembrete tocado com o app fechado.
        try
        {
            App.AgendarLembretes?.Invoke(false);
            App.VerificarLembretes?.Invoke();
            App.ReconectarNotificacoes?.Invoke();
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
        }

        if (App.LembretePendente is { } chave)
        {
            App.LembretePendente = null;
            AbrirLembrete(chave);
        }

        if (App.AtalhoPendente is { } atalho)
        {
            App.AtalhoPendente = null;
            await AbrirAtalhoAsync(atalho);
        }

        AcompanharNotificacoes();

        // Sincronização: começa depois do banco pronto; quando chegam dados de outro aparelho, a tela recarrega.
        var sincronizador = servicos.GetRequiredService<Sincronizador>();
        sincronizador.DadosRecebidos += (_, _) =>
        {
            // No meio de um cadastro, recarregar perderia o digitado: recarrega quando ele terminar.
            if (EmEdicao) _recarregarAoTerminarEdicao = true;
            else _ = PaginaAtual?.CarregarAsync();
            App.AtualizarWidget?.Invoke();
        };
        try
        {
            _ = VerificarVersaoAsync();
            await sincronizador.IniciarAsync();
        }
        catch (Exception ex)
        {
            RegistroErros.Registrar(ex);
        }
    }

    /// <summary>Ao abrir: procura uma versão nova do app (só no celular, que sabe a própria versão).</summary>
    public async Task VerificarVersaoAsync()
    {
        if (App.Versao is { } atual) NovaVersao = await VerificadorVersao.VerificarAsync(atual);
    }

    [RelayCommand]
    private async Task BaixarVersao()
    {
        if (NovaVersao is not { } versao) return;
        try
        {
            // O navegador baixa o APK; ao abrir o arquivo, o Android instala por cima (mesma chave de assinatura).
            await servicos.GetRequiredService<IDialogos>().AbrirNavegadorAsync(new Uri(versao.UrlInstalador));
            NovaVersao = null;
        }
        catch (RegraNegocioException ex)
        {
            Aviso(ex.Message);
        }
    }

    [RelayCommand]
    private void FecharVersao() => NovaVersao = null;

    [RelayCommand]
    private void Abrir(AbaMovel? aba)
    {
        if (aba is null) return;
        foreach (var a in Abas) a.Ativa = ReferenceEquals(a, aba);
        var pagina = (PaginaViewModel)servicos.GetRequiredService(aba.TipoPagina);
        PaginaAtual = pagina;
        _carregamento = pagina.CarregarAsync();
        // Trocar de aba também busca o que veio do computador (se a última busca tem mais de alguns segundos).
        _ = servicos.GetRequiredService<Sincronizador>().VoltouAsync();
    }

    public void NavegarPara<T>() where T : PaginaViewModel
    {
        if (Abas.FirstOrDefault(a => a.TipoPagina == typeof(T)) is { } aba) Abrir(aba);
        else if (MaisViewModel.Telas.Contains(typeof(T))) AbrirPagina(typeof(T));
        else Aviso("Esta tela ainda não está no celular. Por enquanto, use o computador.", "Em breve");
    }

    /// <summary>Troca de tema: recria a tela atual para refazer as cores calculadas.</summary>
    public void RedesenharTela()
    {
        var atual = PaginaAtual;
        PaginaAtual = null;
        PaginaAtual = atual;
    }

    /// <summary>Atalho do ícone: abre Transações já na nova despesa, nova receita ou transferência.</summary>
    public async Task AbrirAtalhoAsync(string acao)
    {
        var transacoes = servicos.GetRequiredService<TransacoesViewModel>();
        Abrir(Abas[1]);
        if (_carregamento is { } carregando) await carregando;
        if (acao == "Transferir") transacoes.NovaTransferenciaCommand.Execute(null);
        else transacoes.NovaCommand.Execute(acao == "Receita" ? "Receita" : "Despesa");
    }

    /// <summary>Tocou numa notificação de lembrete: fatura → Cartões (no cartão e na fatura); orçamento → Orçamentos; o resto → Início.</summary>
    public void AbrirLembrete(string chave)
    {
        var destino = Core.Lembretes.DestinoLembrete.De(chave);
        switch (destino.Tela)
        {
            case Core.Lembretes.TelaLembrete.Cartoes:
                if (destino.CartaoId is { } cartao) servicos.GetRequiredService<CartoesViewModel>().AbrirAoCarregar(cartao, destino.MesFatura);
                NavegarPara<CartoesViewModel>();
                break;
            case Core.Lembretes.TelaLembrete.Orcamentos:
                NavegarPara<OrcamentosViewModel>();
                break;
            default:
                Abrir(Abas[0]);
                break;
        }
    }

    /// <summary>Abre uma tela da aba "Mais" (Orçamentos, Gráficos...), com a aba marcada na barra inferior.</summary>
    public void AbrirPagina(Type tipo)
    {
        foreach (var a in Abas) a.Ativa = ReferenceEquals(a, AbaMais);
        var pagina = (PaginaViewModel)servicos.GetRequiredService(tipo);
        PaginaAtual = pagina;
        _carregamento = pagina.CarregarAsync();
    }

    /// <summary>Botão "voltar" do Android: fecha o que estiver aberto antes de sair do aplicativo.</summary>
    public bool TratarVoltar()
    {
        // Bloqueado: o voltar sai do aplicativo (não passa pelo bloqueio).
        if (Bloqueio.Bloqueado) return false;

        if (Pergunta is { } pergunta)
        {
            Responder("0");
            return true;
        }

        if (PaginaAtual is TransacoesViewModel { Editando: true } transacoes)
        {
            transacoes.CancelarCommand.Execute(null);
            transacoes.CancelarTransferenciaCommand.Execute(null);
            return true;
        }

        switch (PaginaAtual)
        {
            case ContasViewModel { Editando: true } contas:
                contas.CancelarCommand.Execute(null);
                return true;
            case CartoesViewModel { Editando: true } cartoes:
                cartoes.CancelarCommand.Execute(null);
                return true;
            case CartoesViewModel { Pagando: true } cartoes:
                cartoes.CancelarPagamentoCommand.Execute(null);
                return true;
            case OrcamentosViewModel { Editando: true } orcamentos:
                orcamentos.CancelarCommand.Execute(null);
                return true;
            case RecorrenciasViewModel { Editando: true } recorrencias:
                recorrencias.CancelarCommand.Execute(null);
                return true;
            case MetasViewModel { Editando: true } metas:
                metas.CancelarCommand.Execute(null);
                return true;
            case EmprestimosViewModel { Editando: true } emprestimos:
                emprestimos.CancelarCommand.Execute(null);
                return true;
            case CategoriasViewModel { Editando: true } categorias:
                categorias.CancelarCommand.Execute(null);
                return true;
            case ImportacoesViewModel { EmPrevia: true } importacao:
                importacao.CancelarPreviaCommand.Execute(null);
                return true;
            case ImportacoesViewModel { EmConferencia: true } importacao:
                importacao.VoltarAoHistoricoCommand.Execute(null);
                return true;
        }

        if (PaginaAtual is NotificacoesBancosViewModel && !AbaMais.Ativa)
        {
            Abrir(Abas[1]);
            return true;
        }

        // Telas do "Mais" voltam para a lista do "Mais".
        if (PaginaAtual is not null && MaisViewModel.Telas.Contains(PaginaAtual.GetType()))
        {
            Abrir(AbaMais);
            return true;
        }

        if (!ReferenceEquals(PaginaAtual?.GetType(), Abas[0].TipoPagina))
        {
            Abrir(Abas[0]);
            return true;
        }

        return false;
    }

    // ---------- Notificações dos bancos ----------

    /// <summary>Conta as notificações a conferir e marca como lançada a que virou transação.</summary>
    private void AcompanharNotificacoes()
    {
        AtualizarNotificacoes();
        // O serviço do Android grava em outra thread: a tela atualiza na thread da interface.
        CaixaNotificacoes.Mudou += () => Avalonia.Threading.Dispatcher.UIThread.Post(AtualizarNotificacoes);

        var transacoes = servicos.GetRequiredService<TransacoesViewModel>();
        transacoes.Salva += transacao =>
        {
            if (_notificacaoEmLancamento is not { } chave) return;
            _notificacaoEmLancamento = null;
            CaixaNotificacoes.Marcar(App.PastaDados, chave, SituacaoNotificacao.Lancada,
                new OrigemLembrada(transacao.ContaId, transacao.CartaoCreditoId));
        };
        // Editor fechado sem salvar: a notificação continua na lista.
        transacoes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TransacoesViewModel.Editor) && transacoes.Editor is null) _notificacaoEmLancamento = null;
            if (e.PropertyName is nameof(TransacoesViewModel.Editor) or nameof(TransacoesViewModel.Editando)) AtualizarFaixas();
        };
    }

    private void AtualizarNotificacoes()
    {
        NotificacoesPendentes = CaixaNotificacoes.Pendentes(App.PastaDados).Count;
        NotificacoesParaRevisar = CaixaNotificacoes.ParaRevisar(App.PastaDados).Count;
        if (PaginaAtual is NotificacoesBancosViewModel pagina) _ = pagina.CarregarAsync();
    }

    [RelayCommand]
    private void AbrirNotificacoes()
    {
        foreach (var a in Abas) a.Ativa = false;
        var pagina = servicos.GetRequiredService<NotificacoesBancosViewModel>();
        PaginaAtual = pagina;
        _carregamento = pagina.CarregarAsync();
    }

    /// <summary>
    /// Abre o editor de transação preenchido com a movimentação da notificação: valor, data, descrição, a conta ou o
    /// cartão (pelo final do cartão ou pelo usado da última vez com esse app) e a categoria sugerida pela descrição.
    /// Ao salvar, a notificação sai da lista.
    /// </summary>
    public async Task LancarNotificacaoAsync(NotificacaoBancaria notificacao)
    {
        var transacoes = servicos.GetRequiredService<TransacoesViewModel>();
        Abrir(Abas[1]);
        if (_carregamento is { } carregando) await carregando;

        transacoes.NovaCommand.Execute(notificacao.Tipo == TipoTransacao.Receita ? "Receita" : "Despesa");
        if (transacoes.Editor is not { } editor) return;

        var dados = new Core.Notificacoes.DadosNotificacao(notificacao.Valor, notificacao.Tipo, notificacao.Descricao, notificacao.App,
            notificacao.RecebidaEm, notificacao.FinalCartao, notificacao.Texto);
        editor.Descricao = Core.Notificacoes.MontadorLancamento.Descricao(dados);
        editor.Valor = notificacao.Valor;
        editor.Data = notificacao.RecebidaEm.Date;
        editor.Observacao = $"Lançado pela notificação do {notificacao.App}";

        await using var db = await servicos.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        // Mesmo critério do lançamento automático: Pix/débito na conta, compra no cartão (pelo final ou o último usado).
        var lembrada = CaixaNotificacoes.Origem(App.PastaDados, notificacao.Pacote);
        if (Core.Notificacoes.MontadorLancamento.EscolherOrigem(dados, await db.Cartoes.AsNoTracking().ToListAsync(),
                await db.Contas.AsNoTracking().ToListAsync(), lembrada?.ContaId, lembrada?.CartaoId) is { } escolhida &&
            editor.Origens.FirstOrDefault(o => (escolhida.CartaoId is { } cartao && o.CartaoId == cartao) ||
                                               (escolhida.ContaId is { } conta && o.ContaId == conta)) is { } origem)
            editor.Origem = origem;

        var categorias = await db.Categorias.AsNoTracking().Include(c => c.Subcategorias).ToListAsync();
        if (new Core.Servicos.Categorizador(categorias).Sugerir(editor.Descricao, notificacao.Tipo) is { } sugestao)
        {
            editor.Categoria = editor.Categorias.FirstOrDefault(c => c.Id == sugestao.CategoriaId);
            editor.Subcategoria = editor.Subcategorias.FirstOrDefault(s => s.Id == sugestao.SubcategoriaId);
        }

        _notificacaoEmLancamento = notificacao.Chave;
    }

    // ---------- Avisos ----------

    public void Sucesso(string mensagem, string titulo = "Pronto") => Mostrar(new AvisoMovel(titulo, mensagem, TipoAviso.Sucesso));
    public void Aviso(string mensagem, string titulo = "Atenção") => Mostrar(new AvisoMovel(titulo, mensagem, TipoAviso.Aviso));
    public void Erro(string mensagem, string titulo = "Não foi possível concluir") => Mostrar(new AvisoMovel(titulo, mensagem, TipoAviso.Erro));

    private async void Mostrar(AvisoMovel aviso)
    {
        _fecharAviso?.Cancel();
        var cts = _fecharAviso = new CancellationTokenSource();
        AvisoAtual = aviso;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), cts.Token);
            AvisoAtual = null;
        }
        catch (TaskCanceledException)
        {
        }
    }

    [RelayCommand]
    private void FecharAviso() => AvisoAtual = null;

    // ---------- Diálogos ----------

    public async Task<int> PerguntarAsync(PerguntaMovel pergunta)
    {
        Pergunta?.Responder(0);
        Pergunta = pergunta;
        try
        {
            return await pergunta.Resposta;
        }
        finally
        {
            if (ReferenceEquals(Pergunta, pergunta)) Pergunta = null;
        }
    }

    [RelayCommand]
    private void Responder(string? opcao) => Pergunta?.Responder(int.TryParse(opcao, out var n) ? n : 0); // "0" cancela, "1" primária, "2" secundária
}
