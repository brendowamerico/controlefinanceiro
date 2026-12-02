using CommunityToolkit.Mvvm.ComponentModel;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.Apresentacao.Servicos;

/// <summary>Onde e como este aparelho sincroniza. A senha nunca é guardada, só a chave derivada dela.</summary>
public sealed class ConfiguracaoSincronizacao
{
    /// <summary>Sincronização por pasta (Google Drive para computador ou outra pasta sincronizada).</summary>
    public string? Pasta { get; set; }

    /// <summary>Sincronização pela conta do Google (token de renovação do acesso).</summary>
    public string? TokenGoogle { get; set; }

    public string? ContaGoogle { get; set; }

    /// <summary>Como mostrar a pasta na tela (no celular, a pasta é um marcador do Android, ilegível).</summary>
    public string? DescricaoPasta { get; set; }
    public string? NomeAparelho { get; set; }
    public byte[]? Chave { get; set; }

    public bool Completa => (Pasta is not null || TokenGoogle is not null) && Chave is not null;
}

/// <summary>Guarda a configuração com a proteção que a plataforma oferece (no Windows, DPAPI).</summary>
public interface ICofreSincronizacao
{
    /// <summary>"Windows" ou "Android": aparece na lista de aparelhos.</summary>
    string Plataforma { get; }

    ConfiguracaoSincronizacao Carregar();
    void Salvar(ConfiguracaoSincronizacao configuracao);
    void Apagar();
}

/// <summary>
/// Sincronização deste aparelho: ao abrir, a cada poucos minutos e quando o aplicativo pede (ao esconder, ao sair).
/// Quando chegam alterações de outro aparelho, avisa (<see cref="DadosRecebidos"/>) para a tela atual recarregar.
/// Deve ser iniciado na thread da interface: as continuações voltam para ela.
/// </summary>
public sealed partial class Sincronizador(ISincronizacaoService servico, IArmazenamentosSync armazenamentos, ICofreSincronizacao cofre)
    : ObservableObject, IDisposable
{
    /// <summary>
    /// De quanto em quanto tempo busca as alterações dos outros aparelhos, com o aplicativo aberto. No celular é menor
    /// (a pessoa olha o app por pouco tempo); em segundo plano o ciclo para e volta a buscar ao reabrir.
    /// </summary>
    public TimeSpan Intervalo { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Ao voltar ao aplicativo, só busca de novo se a última sincronização foi há mais que isto.</summary>
    private static readonly TimeSpan MinimoAoVoltar = TimeSpan.FromSeconds(15);

    private bool _emSegundoPlano;

    /// <summary>Depois de gravar algo, espera este tempo sem novas gravações e envia (várias gravações seguidas vão juntas).</summary>
    private static readonly TimeSpan EsperaAposGravar = TimeSpan.FromSeconds(4);

    private SynchronizationContext? _contexto;
    private CancellationTokenSource? _envio;
    private bool _gravouDuranteSincronizacao;
    private CancellationTokenSource? _ciclo;
    private IArmazenamentoSync? _armazenamento;

    public ConfiguracaoSincronizacao Configuracao { get; private set; } = cofre.Carregar();

    public string Plataforma => cofre.Plataforma;
    public bool GoogleDisponivel => armazenamentos.GoogleDisponivel;

    [ObservableProperty] private bool _ativa;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao))]
    private bool _sincronizando;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao))]
    private DateTime? _ultimaSincronizacao;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao), nameof(TemErro))]
    private string? _ultimoErro;

    /// <summary>A conta do Google parou de autorizar: a tela oferece conectar de novo.</summary>
    [ObservableProperty] private bool _precisaReconectar;

    public bool TemErro => UltimoErro is not null;

    /// <summary>Texto curto para a tela e o rodapé do menu.</summary>
    public string Situacao =>
        Sincronizando ? "Sincronizando…"
        : UltimoErro is not null ? "Não sincronizou"
        : UltimaSincronizacao is { } quando
            ? quando.Date == DateTime.Today ? $"Sincronizado às {quando:HH:mm}" : $"Sincronizado em {quando:dd/MM 'às' HH:mm}"
            : "Aguardando a primeira sincronização";

    /// <summary>Chegaram alterações de outro aparelho (já gravadas no banco).</summary>
    public event EventHandler? DadosRecebidos;

    public string? Pasta => Configuracao.Pasta;
    public string? ContaGoogle => Configuracao.ContaGoogle;
    public string? NomeAparelho => Configuracao.NomeAparelho;
    public bool UsaGoogle => Configuracao.TokenGoogle is not null;
    public bool UsaPasta => Configuracao.TokenGoogle is null && Configuracao.Pasta is not null;

    /// <summary>Onde estão os dados, para mostrar na tela.</summary>
    public string Local => UsaGoogle ? $"Conta do Google{(ContaGoogle is { } email ? $" ({email})" : string.Empty)}" : Configuracao.DescricaoPasta ?? Pasta ?? string.Empty;

    private IArmazenamentoSync? Armazenamento => _armazenamento ??= Criar(Configuracao);

    private IArmazenamentoSync? Criar(ConfiguracaoSincronizacao configuracao) =>
        configuracao.TokenGoogle is { } token ? armazenamentos.Google(token)
        : configuracao.Pasta is { } pasta ? armazenamentos.Pasta(pasta)
        : null;

    /// <summary>Confere a configuração e começa a sincronizar sozinho (chamado ao abrir o aplicativo).</summary>
    public async Task IniciarAsync()
    {
        // Uma vez: ouvir as gravações deste aparelho, voltando para a thread da interface.
        if (_contexto is null && SynchronizationContext.Current is { } contexto)
        {
            _contexto = contexto;
            AlteracoesLocais.Gravadas += AoGravar;
        }

        Ativa = Configuracao.Completa && await servico.AtivaAsync();
        if (!Ativa) return;

        _ciclo?.Cancel();
        _ciclo = new CancellationTokenSource();
        _ = CicloAsync(_ciclo.Token);
        await SincronizarAsync(manual: false);
    }

    private async Task CicloAsync(CancellationToken cancelamento)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Intervalo, cancelamento);
                if (!_emSegundoPlano) await SincronizarAsync(manual: false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>O aplicativo foi para o fundo (celular) ou a janela foi escondida: o ciclo para de buscar.</summary>
    public void FoiParaSegundoPlano() => _emSegundoPlano = true;

    /// <summary>
    /// O aplicativo voltou para a frente (ou a janela foi ativada): busca agora o que os outros aparelhos mandaram
    /// e recomeça a contar o intervalo a partir daqui.
    /// </summary>
    public async Task VoltouAsync()
    {
        _emSegundoPlano = false;
        if (!Ativa) return;
        if (UltimaSincronizacao is { } ultima && DateTime.Now - ultima < MinimoAoVoltar) return;

        _ciclo?.Cancel();
        _ciclo = new CancellationTokenSource();
        _ = CicloAsync(_ciclo.Token);
        await SincronizarAsync(manual: false);
    }

    /// <summary>Sincroniza agora. Automática: um erro (ex.: sem internet) só fica registrado na tela.</summary>
    public async Task<ResultadoSincronizacao?> SincronizarAsync(bool manual)
    {
        if (!Ativa || Sincronizando || Armazenamento is not { } armazenamento || Configuracao.Chave is not { } chave) return null;

        Sincronizando = true;
        try
        {
            var resultado = await servico.SincronizarAsync(armazenamento, chave);
            UltimaSincronizacao = DateTime.Now;
            UltimoErro = null;
            PrecisaReconectar = false;
            if (resultado.Recebidas > 0) DadosRecebidos?.Invoke(this, EventArgs.Empty);
            return resultado;
        }
        catch (Exception ex)
        {
            if (ex is not RegraNegocioException) RegistroErros.Registrar(ex);
            PrecisaReconectar = ex is GoogleDesconectadoException;
            UltimoErro = ex is RegraNegocioException or IOException or UnauthorizedAccessException
                ? ex.Message
                : "Erro inesperado ao sincronizar (detalhes no registro de erros).";
            if (manual) throw;
            return null;
        }
        finally
        {
            Sincronizando = false;
            // Algo gravado enquanto sincronizava (pode não ter ido junto): agenda mais um envio.
            if (_gravouDuranteSincronizacao)
            {
                _gravouDuranteSincronizacao = false;
                AgendarEnvio();
            }
        }
    }

    /// <summary>Ao sair ou ir para o fundo: envia as últimas alterações (sem segurar por muito tempo).</summary>
    public async Task SincronizarAoSairAsync()
    {
        if (!Ativa) return;
        await Task.WhenAny(SincronizarAsync(manual: false), Task.Delay(TimeSpan.FromSeconds(10)));
    }

    // ───────────────────────────── Conta do Google ─────────────────────────────

    /// <summary>Abre o navegador para a pessoa autorizar o acesso à conta.</summary>
    public Task<ContaGoogle> ConectarGoogleAsync(Func<Uri, Task> abrirNavegador, CancellationToken cancelamento = default) =>
        armazenamentos.ConectarGoogleAsync(abrirNavegador, cancelamento);

    public Task<bool> ExisteNoGoogleAsync(ContaGoogle conta) => servico.ExisteAsync(armazenamentos.Google(conta.Token));

    public bool ExisteNaPasta(string pasta) => servico.ExisteAsync(armazenamentos.Pasta(pasta)).GetAwaiter().GetResult();

    public Task<bool> ExisteNaPastaAsync(string pasta) => servico.ExisteAsync(armazenamentos.Pasta(pasta));

    // ───────────────────────────── Criar, entrar, migrar, desativar ─────────────────────────────

    public Task CriarNaPastaAsync(string pasta, string senha, string nomeAparelho, string? descricao = null) =>
        CriarAsync(new ConfiguracaoSincronizacao { Pasta = pasta, DescricaoPasta = descricao, NomeAparelho = nomeAparelho }, senha);

    public Task CriarNoGoogleAsync(ContaGoogle conta, string senha, string nomeAparelho) =>
        CriarAsync(new ConfiguracaoSincronizacao { TokenGoogle = conta.Token, ContaGoogle = conta.Email, NomeAparelho = nomeAparelho }, senha);

    public Task EntrarNaPastaAsync(string pasta, string senha, string nomeAparelho, string? descricao = null) =>
        EntrarAsync(new ConfiguracaoSincronizacao { Pasta = pasta, DescricaoPasta = descricao, NomeAparelho = nomeAparelho }, senha);

    public Task EntrarNoGoogleAsync(ContaGoogle conta, string senha, string nomeAparelho) =>
        EntrarAsync(new ConfiguracaoSincronizacao { TokenGoogle = conta.Token, ContaGoogle = conta.Email, NomeAparelho = nomeAparelho }, senha);

    private async Task CriarAsync(ConfiguracaoSincronizacao nova, string senha)
    {
        nova.Chave = await servico.CriarAsync(Criar(nova)!, senha, nova.NomeAparelho!, Plataforma);
        Guardar(nova);
        await IniciarAsync();
    }

    private async Task EntrarAsync(ConfiguracaoSincronizacao nova, string senha)
    {
        nova.Chave = await servico.EntrarAsync(Criar(nova)!, senha, nova.NomeAparelho!, Plataforma);
        Guardar(nova);
        UltimaSincronizacao = DateTime.Now;
        await IniciarAsync();
        DadosRecebidos?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Leva a sincronização da pasta para a conta do Google (para o celular poder participar). Tudo o que está na
    /// pasta é copiado; este aparelho continua o mesmo e os dados não mudam.
    /// </summary>
    public async Task MigrarParaGoogleAsync(ContaGoogle conta)
    {
        if (!UsaPasta || Armazenamento is not { } origem || Configuracao.Chave is not { } chave)
            throw new RegraNegocioException("A sincronização deste aparelho não está numa pasta.");

        // Primeiro leva as últimas alterações daqui para a pasta (nada fica para trás). O ciclo automático fica
        // parado até o fim, para nada ser gravado na pasta depois da cópia.
        _ciclo?.Cancel();
        try
        {
            await SincronizarAsync(manual: true);
            var nova = new ConfiguracaoSincronizacao
            {
                TokenGoogle = conta.Token, ContaGoogle = conta.Email, NomeAparelho = Configuracao.NomeAparelho, Chave = chave,
            };
            await servico.MigrarAsync(origem, Criar(nova)!, chave);
            Guardar(nova);
        }
        finally
        {
            await IniciarAsync();
        }
    }

    /// <summary>Troca o acesso à conta do Google (depois de ele ter sido perdido).</summary>
    public async Task ReconectarGoogleAsync(ContaGoogle conta)
    {
        if (!UsaGoogle) return;
        var nova = new ConfiguracaoSincronizacao
        {
            TokenGoogle = conta.Token, ContaGoogle = conta.Email, NomeAparelho = Configuracao.NomeAparelho, Chave = Configuracao.Chave,
        };
        if (!await servico.ExisteAsync(Criar(nova)!))
            throw new RegraNegocioException("Esta conta do Google não tem a sincronização deste aparelho. Conecte a mesma conta usada antes.");
        Guardar(nova);
        await SincronizarAsync(manual: true);
    }

    public async Task DesativarAsync()
    {
        _ciclo?.Cancel();
        _ciclo = null;
        await servico.DesativarAsync();
        cofre.Apagar();
        Configuracao = new ConfiguracaoSincronizacao();
        _armazenamento = null;
        Ativa = false;
        UltimaSincronizacao = null;
        UltimoErro = null;
        PrecisaReconectar = false;
        NotificarConfiguracao();
    }

    public async Task<IReadOnlyList<AparelhoSincronizado>> ListarAparelhosAsync() =>
        Armazenamento is { } armazenamento ? await servico.ListarAparelhosAsync(armazenamento) : [];

    private void Guardar(ConfiguracaoSincronizacao nova)
    {
        cofre.Salvar(nova);
        Configuracao = nova;
        _armazenamento = null;
        NotificarConfiguracao();
    }

    private void NotificarConfiguracao()
    {
        foreach (var nome in new[] { nameof(Pasta), nameof(ContaGoogle), nameof(NomeAparelho), nameof(UsaGoogle), nameof(UsaPasta), nameof(Local) })
            OnPropertyChanged(nome);
    }

    /// <summary>Algo foi gravado aqui (qualquer thread): agenda o envio na thread da interface.</summary>
    private void AoGravar() => _contexto?.Post(_ => AgendarEnvio(), null);

    private void AgendarEnvio()
    {
        if (!Ativa) return;
        if (Sincronizando)
        {
            _gravouDuranteSincronizacao = true;
            return;
        }

        _envio?.Cancel();
        var envio = _envio = new CancellationTokenSource();
        _ = EnviarDepoisAsync(envio.Token);
    }

    private async Task EnviarDepoisAsync(CancellationToken cancelamento)
    {
        try
        {
            await Task.Delay(EsperaAposGravar, cancelamento);
            await SincronizarAsync(manual: false);
        }
        catch (OperationCanceledException)
        {
            // Outra gravação chegou antes: o envio fica para depois dela.
        }
    }

    public void Dispose()
    {
        _ciclo?.Cancel();
        _envio?.Cancel();
        AlteracoesLocais.Gravadas -= AoGravar;
    }
}
