using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Base das páginas: carregamento sob demanda e tratamento uniforme de erros.</summary>
public abstract partial class PaginaViewModel(INotificacao notificacao) : ObservableObject
{
    protected INotificacao Notificacao { get; } = notificacao;

    [ObservableProperty]
    private bool _ocupado;

    private int _emExecucao;
    private CancellationTokenSource? _carregamento;

    /// <summary>Chamado sempre que o usuário navega para a página.</summary>
    public abstract Task CarregarAsync();

    /// <summary>
    /// Executa um carregamento cancelando o anterior da página: quando o usuário troca de mês ou de filtro rapidamente,
    /// só o resultado da chamada mais recente é aplicado. A ação deve chamar
    /// <see cref="CancellationToken.ThrowIfCancellationRequested"/> depois de cada consulta, antes de alterar as propriedades.
    /// </summary>
    protected Task<bool> CarregarUltimoAsync(Func<CancellationToken, Task> acao)
    {
        _carregamento?.Cancel();
        var cts = _carregamento = new CancellationTokenSource();
        return ExecutarAsync(async () =>
        {
            try
            {
                await acao(cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                // Substituído por um carregamento mais recente: o resultado antigo é descartado.
            }
        });
    }

    /// <summary>Executa uma ação mostrando o indicador de carregamento e convertendo exceções em mensagens.</summary>
    protected async Task<bool> ExecutarAsync(Func<Task> acao)
    {
        // Contador: com ações sobrepostas, o indicador só some quando a última terminar.
        _emExecucao++;
        Ocupado = true;
        try
        {
            await acao();
            return true;
        }
        catch (RegraNegocioException ex)
        {
            Notificacao.Aviso(ex.Message);
        }
        catch (Exception ex)
        {
            App.RegistrarErro(ex);
            Notificacao.Erro(ex.InnerException?.Message ?? ex.Message);
        }
        finally
        {
            Ocupado = --_emExecucao > 0;
        }

        return false;
    }
}

/// <summary>Par valor/descrição para ComboBoxes de enum.</summary>
public sealed record OpcaoEnum<T>(T Valor, string Descricao) where T : struct, Enum
{
    public static IReadOnlyList<OpcaoEnum<T>> Todas { get; } = Enum.GetValues<T>()
        .Select(v => new OpcaoEnum<T>(v, typeof(T).GetField(v.ToString())?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? v.ToString()))
        .ToList();

    public override string ToString() => Descricao;
}

public static class Paleta
{
    public static IReadOnlyList<string> Cores { get; } =
    [
        "#2563EB", "#0EA5E9", "#06B6D4", "#16A34A", "#84CC16", "#F59E0B",
        "#F97316", "#EF4444", "#E11D48", "#EC4899", "#8B5CF6", "#6366F1",
        "#64748B", "#78716C", "#0F172A",
    ];
}
