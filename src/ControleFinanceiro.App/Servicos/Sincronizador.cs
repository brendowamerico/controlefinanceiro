using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;

namespace ControleFinanceiro.App.Servicos;

/// <summary>
/// Onde este computador sincroniza, gravado em <c>sincronizacao.json</c> na pasta de dados. A chave da sincronização
/// fica protegida pelo Windows (DPAPI): só este usuário, neste computador, consegue usá-la. A senha nunca é gravada.
/// </summary>
public sealed class ConfiguracoesSincronizacao
{
    public string? Pasta { get; set; }
    public string? ChaveProtegida { get; set; }
    public string? NomeAparelho { get; set; }

    private static string Arquivo => Path.Combine(App.PastaDados, "sincronizacao.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static ConfiguracoesSincronizacao Carregar()
    {
        try
        {
            if (File.Exists(Arquivo)) return JsonSerializer.Deserialize<ConfiguracoesSincronizacao>(File.ReadAllText(Arquivo)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            App.RegistrarErro(ex);
        }

        return new();
    }

    public void Salvar() => File.WriteAllText(Arquivo, JsonSerializer.Serialize(this, Json));

    public static void Apagar()
    {
        if (File.Exists(Arquivo)) File.Delete(Arquivo);
    }

    public byte[]? Chave()
    {
        if (ChaveProtegida is null) return null;
        try
        {
            return ProtectedData.Unprotect(Convert.FromBase64String(ChaveProtegida), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            App.RegistrarErro(ex);
            return null;
        }
    }

    public void DefinirChave(byte[] chave) =>
        ChaveProtegida = Convert.ToBase64String(ProtectedData.Protect(chave, null, DataProtectionScope.CurrentUser));
}

/// <summary>
/// Sincronização deste computador: ao abrir, a cada poucos minutos, ao esconder a janela e ao sair.
/// Quando chegam alterações de outro aparelho, avisa (<see cref="DadosRecebidos"/>) para a tela atual recarregar.
/// </summary>
public sealed partial class Sincronizador(ISincronizacaoService sincronizacao) : ObservableObject, IDisposable
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(5);
    private DispatcherTimer? _timer;

    public ConfiguracoesSincronizacao Configuracoes { get; private set; } = ConfiguracoesSincronizacao.Carregar();

    [ObservableProperty] private bool _ativa;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao))]
    private bool _sincronizando;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao))]
    private DateTime? _ultimaSincronizacao;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Situacao), nameof(TemErro))]
    private string? _ultimoErro;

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

    public string? Pasta => Configuracoes.Pasta;
    public string? NomeAparelho => Configuracoes.NomeAparelho;

    /// <summary>Confere a configuração e começa a sincronizar sozinho (chamado ao abrir o aplicativo).</summary>
    public async Task IniciarAsync()
    {
        Ativa = Configuracoes.Pasta is not null && Configuracoes.Chave() is not null && await sincronizacao.AtivaAsync();
        if (!Ativa) return;

        _timer = new DispatcherTimer { Interval = Intervalo };
        _timer.Tick += async (_, _) => await SincronizarAsync(manual: false);
        _timer.Start();
        await SincronizarAsync(manual: false);
    }

    /// <summary>Sincroniza agora. Automática: um erro (ex.: Google Drive fechado) só fica registrado na tela.</summary>
    public async Task<ResultadoSincronizacao?> SincronizarAsync(bool manual)
    {
        if (!Ativa || Sincronizando || Configuracoes is not { Pasta: { } pasta } || Configuracoes.Chave() is not { } chave) return null;

        Sincronizando = true;
        try
        {
            var resultado = await sincronizacao.SincronizarAsync(pasta, chave);
            UltimaSincronizacao = DateTime.Now;
            UltimoErro = null;
            if (resultado.Recebidas > 0) DadosRecebidos?.Invoke(this, EventArgs.Empty);
            return resultado;
        }
        catch (Exception ex)
        {
            if (ex is not RegraNegocioException) App.RegistrarErro(ex);
            UltimoErro = ex is RegraNegocioException or IOException or UnauthorizedAccessException
                ? ex.Message
                : "Erro inesperado ao sincronizar (detalhes no erros.log).";
            if (manual) throw;
            return null;
        }
        finally
        {
            Sincronizando = false;
        }
    }

    /// <summary>Ao sair do aplicativo: envia as últimas alterações (sem segurar o fechamento por muito tempo).</summary>
    public async Task SincronizarAoSairAsync()
    {
        if (!Ativa) return;
        await Task.WhenAny(SincronizarAsync(manual: false), Task.Delay(TimeSpan.FromSeconds(10)));
    }

    public async Task CriarAsync(string pasta, string senha, string nomeAparelho)
    {
        var chave = await sincronizacao.CriarAsync(pasta, senha, nomeAparelho, "Windows");
        Guardar(pasta, chave, nomeAparelho);
        await IniciarAsync();
    }

    public async Task EntrarAsync(string pasta, string senha, string nomeAparelho)
    {
        var chave = await sincronizacao.EntrarAsync(pasta, senha, nomeAparelho, "Windows");
        Guardar(pasta, chave, nomeAparelho);
        UltimaSincronizacao = DateTime.Now;
        await IniciarAsync();
        DadosRecebidos?.Invoke(this, EventArgs.Empty);
    }

    public async Task DesativarAsync()
    {
        _timer?.Stop();
        _timer = null;
        await sincronizacao.DesativarAsync();
        ConfiguracoesSincronizacao.Apagar();
        Configuracoes = new ConfiguracoesSincronizacao();
        Ativa = false;
        UltimaSincronizacao = null;
        UltimoErro = null;
        OnPropertyChanged(nameof(Pasta));
        OnPropertyChanged(nameof(NomeAparelho));
    }

    private void Guardar(string pasta, byte[] chave, string nomeAparelho)
    {
        var configuracoes = new ConfiguracoesSincronizacao { Pasta = pasta, NomeAparelho = nomeAparelho };
        configuracoes.DefinirChave(chave);
        configuracoes.Salvar();
        Configuracoes = configuracoes;
        OnPropertyChanged(nameof(Pasta));
        OnPropertyChanged(nameof(NomeAparelho));
    }

    public void Dispose() => _timer?.Stop();
}
