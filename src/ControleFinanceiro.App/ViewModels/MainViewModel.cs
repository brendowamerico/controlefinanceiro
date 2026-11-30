using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Util;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ControleFinanceiro.App.ViewModels;

public sealed record ItemMenu(string Titulo, SymbolRegular Icone, Type TipoPagina);

public partial class MainViewModel : ObservableObject, INavegacao
{
    private readonly IServiceProvider _servicos;

    public IReadOnlyList<ItemMenu> Menu { get; } =
    [
        new("Dashboard", SymbolRegular.Home24, typeof(DashboardViewModel)),
        new("Contas", SymbolRegular.BuildingBank24, typeof(ContasViewModel)),
        new("Transações", SymbolRegular.ArrowSwap24, typeof(TransacoesViewModel)),
        new("Recorrentes", SymbolRegular.ArrowRepeatAll24, typeof(RecorrenciasViewModel)),
        new("Orçamentos", SymbolRegular.TargetArrow24, typeof(OrcamentosViewModel)),
        new("Metas", SymbolRegular.Savings24, typeof(MetasViewModel)),
        new("Empréstimos", SymbolRegular.PersonMoney24, typeof(EmprestimosViewModel)),
        new("Cartões de Crédito", SymbolRegular.Payment24, typeof(CartoesViewModel)),
        new("Gráficos", SymbolRegular.DataPie24, typeof(GraficosViewModel)),
        new("Categorias", SymbolRegular.Tag24, typeof(CategoriasViewModel)),
        new("Regras", SymbolRegular.Flash24, typeof(RegrasViewModel)),
        new("Importações", SymbolRegular.ArrowImport24, typeof(ImportacoesViewModel)),
        new("Lembretes", SymbolRegular.Alert24, typeof(LembretesViewModel)),
        new("Sincronização", SymbolRegular.ArrowSync24, typeof(SincronizacaoViewModel)),
        new("Backup", SymbolRegular.ShieldCheckmark24, typeof(BackupViewModel)),
    ];

    [ObservableProperty]
    private ItemMenu? _itemSelecionado;

    [ObservableProperty]
    private PaginaViewModel? _paginaAtual;

    [ObservableProperty]
    private bool _temaEscuro;

    /// <summary>Situação da sincronização, mostrada no rodapé do menu.</summary>
    public Sincronizador Sincronizador { get; }

    public MainViewModel(IServiceProvider servicos)
    {
        _servicos = servicos;
        ItemSelecionado = Menu[0];

        // Alterações chegaram de outro aparelho: a tela aberta mostra os dados novos.
        Sincronizador = servicos.GetRequiredService<Sincronizador>();
        Sincronizador.DadosRecebidos += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (PaginaAtual is { Ocupado: false } pagina) _ = pagina.CarregarAsync();
        });
    }

    partial void OnItemSelecionadoChanged(ItemMenu? value)
    {
        if (value is null) return;
        var pagina = (PaginaViewModel)_servicos.GetRequiredService(value.TipoPagina);
        PaginaAtual = pagina;
        _ = pagina.CarregarAsync();
    }

    /// <summary>Permite que uma página leve o usuário a outra (ex.: dashboard → importações).</summary>
    public void NavegarPara<T>() where T : PaginaViewModel =>
        ItemSelecionado = Menu.First(m => m.TipoPagina == typeof(T));

    // ---------- Atualização automática ----------

    private IAtualizador Atualizador => _servicos.GetRequiredService<IAtualizador>();

    public string VersaoAtualNumero => Atualizador.VersaoAtual.ToString(3);
    public string VersaoAtualTexto => $"Versão {VersaoAtualNumero}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAtualizacao))]
    private ReleaseGitHub? _atualizacao;

    public bool TemAtualizacao => Atualizacao is not null;

    [ObservableProperty] private bool _verificandoAtualizacao;
    [ObservableProperty] private bool _baixandoAtualizacao;
    [ObservableProperty] private double _progressoAtualizacao;

    /// <summary>
    /// Procura uma versão nova no GitHub. Automática (ao abrir): falhas só vão para o log, sem incomodar.
    /// Manual: o resultado sempre aparece numa notificação.
    /// </summary>
    public async Task VerificarAtualizacaoAsync(bool automatica)
    {
        if (VerificandoAtualizacao || BaixandoAtualizacao) return;
        var notificacao = _servicos.GetRequiredService<INotificacao>();
        VerificandoAtualizacao = true;
        try
        {
            Atualizacao = await Atualizador.VerificarAsync();
            if (automatica) return;
            if (Atualizacao is { } nova) notificacao.Sucesso($"A versão {nova.Versao.ToString(3)} está disponível. Clique em \"Atualizar\" no menu.", "Atualização");
            else notificacao.Sucesso($"Você já está na versão mais recente ({Atualizador.VersaoAtual.ToString(3)}).", "Atualização");
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex);
            if (!automatica) notificacao.Erro(MensagemDeErro(ex), "Não foi possível verificar");
        }
        finally
        {
            VerificandoAtualizacao = false;
        }
    }

    [RelayCommand]
    private Task VerificarAtualizacoes() => VerificarAtualizacaoAsync(automatica: false);

    [RelayCommand]
    private async Task Atualizar()
    {
        if (Atualizacao is not { } release || BaixandoAtualizacao) return;

        var notas = string.IsNullOrWhiteSpace(release.Notas) ? string.Empty
            : "\n\nNovidades:\n" + (release.Notas.Length > 700 ? release.Notas[..700].TrimEnd() + "…" : release.Notas.Trim());
        var confirmar = await _servicos.GetRequiredService<IDialogos>().ConfirmarAsync($"Atualizar para a versão {release.Versao.ToString(3)}",
            $"O aplicativo vai baixar a versão nova ({release.Tamanho / 1024d / 1024d:0.0} MB), fechar, instalar e abrir de novo. " +
            "Seus dados não são alterados; antes de atualizar o banco é feito um backup." + notas,
            "Baixar e instalar");
        if (!confirmar) return;

        var notificacao = _servicos.GetRequiredService<INotificacao>();
        BaixandoAtualizacao = true;
        ProgressoAtualizacao = 0;
        try
        {
            var instalador = await Atualizador.BaixarAsync(release, new Progress<double>(p => ProgressoAtualizacao = p * 100));
            Atualizador.Instalar(instalador);
            App.Sair();
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex);
            notificacao.Erro(MensagemDeErro(ex), "Não foi possível atualizar");
        }
        finally
        {
            BaixandoAtualizacao = false;
        }
    }

    private static string MensagemDeErro(Exception ex) => ex switch
    {
        Core.RegraNegocioException => ex.Message,
        System.Net.Http.HttpRequestException or TaskCanceledException => "Sem conexão com a internet, ou o GitHub não respondeu. Tente mais tarde.",
        _ => ex.Message,
    };

    [RelayCommand]
    private void AlternarTema()
    {
        TemaEscuro = !TemaEscuro;
        var tema = TemaEscuro ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(tema, WindowBackdropType.Mica, false);
        ApplicationAccentColorManager.Apply(App.CorDestaque, tema, false, false);
    }
}
