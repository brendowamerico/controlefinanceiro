using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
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
        new("Sincronizar", "IconeSincronizar", typeof(SincronizacaoMovelViewModel)),
    ];

    [ObservableProperty] private PaginaViewModel? _paginaAtual;
    [ObservableProperty] private bool _iniciando = true;
    [ObservableProperty] private string? _erroAoIniciar;
    [ObservableProperty] private AvisoMovel? _avisoAtual;
    [ObservableProperty] private PerguntaMovel? _pergunta;

    /// <summary>Versão nova do app publicada no GitHub (mostra a faixa "Atualizar").</summary>
    [ObservableProperty] private Core.Util.ReleaseGitHub? _novaVersao;

    /// <summary>Prepara o banco (cria ou atualiza) e abre a primeira tela.</summary>
    public async Task IniciarAsync()
    {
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

        // Sincronização: começa depois do banco pronto; quando chegam dados de outro aparelho, a tela recarrega.
        var sincronizador = servicos.GetRequiredService<Sincronizador>();
        sincronizador.DadosRecebidos += (_, _) =>
        {
            if (PaginaAtual is not TransacoesViewModel { Editando: true }) _ = PaginaAtual?.CarregarAsync();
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
        _ = pagina.CarregarAsync();
    }

    public void NavegarPara<T>() where T : PaginaViewModel
    {
        if (Abas.FirstOrDefault(a => a.TipoPagina == typeof(T)) is { } aba) Abrir(aba);
        else Aviso("Esta tela ainda não está no celular. Por enquanto, use o computador.", "Em breve");
    }

    /// <summary>Botão "voltar" do Android: fecha o que estiver aberto antes de sair do aplicativo.</summary>
    public bool TratarVoltar()
    {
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

        if (!ReferenceEquals(PaginaAtual?.GetType(), Abas[0].TipoPagina))
        {
            Abrir(Abas[0]);
            return true;
        }

        return false;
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
