using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ControleFinanceiro.Movel.Servicos;

/// <summary>Verde para valores positivos, vermelho para negativos.</summary>
public sealed class ValorParaCorConverter : IValueConverter
{
    public static readonly IBrush Receita = new SolidColorBrush(Color.Parse("#15803D"));
    public static readonly IBrush Despesa = new SolidColorBrush(Color.Parse("#DC2626"));
    public static readonly IBrush Neutro = new SolidColorBrush(Color.Parse("#0F172A"));

    // Verde e vermelho do tema atual (claro ou escuro); zero fica com a cor normal do texto.
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal d when d > 0 => DoTema("CorReceita") ?? Receita,
        decimal d when d < 0 => DoTema("CorDespesa") ?? Despesa,
        _ => Avalonia.AvaloniaProperty.UnsetValue,
    };

    internal static IBrush? DoTema(string chave) =>
        Avalonia.Application.Current is { } app && app.TryGetResource(chave, app.ActualThemeVariant, out var recurso) ? recurso as IBrush : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}

/// <summary>Cor em texto ("#16A34A") → pincel.</summary>
public sealed class HexParaBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string hex && Color.TryParse(hex, out var cor) ? new SolidColorBrush(cor) : Brushes.Gray;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}

/// <summary>Seleciona por texto (botões de filtro): marcado quando o valor é igual ao parâmetro; ao marcar, vira o parâmetro.</summary>
public sealed class IgualAoParametroConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value?.ToString(), parameter?.ToString());

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter?.ToString() : BindingOperations.DoNothing;
}

/// <summary>Valor de enum → o texto do [Description] (ex.: TipoConta.Poupanca → "Poupança").</summary>
public sealed class DescricaoEnumConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum valor
            ? valor.GetType().GetField(valor.ToString())?.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                  .OfType<System.ComponentModel.DescriptionAttribute>().FirstOrDefault()?.Description ?? valor.ToString()
            : value?.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}

/// <summary>Verdadeiro quando os dois valores são o mesmo item (ex.: o cartão da lista é o escolhido).</summary>
public sealed class MesmoItemConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count == 2 && values[0] is not null && Equals(values[0], values[1]);
}

/// <summary>Fração (0–1) × tamanho máximo do parâmetro (ex.: altura da barra do gráfico; "120" → até 120 px). Mínimo de 2 px quando há valor.</summary>
public sealed class FracaoParaTamanhoConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var maximo = double.TryParse(parameter?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : 100;
        var fracao = value is double d ? Math.Clamp(d, 0, 1) : 0;
        return fracao <= 0 ? 0d : Math.Max(2, fracao * maximo);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}

/// <summary>Situação do orçamento → cor da barra: verde dentro, âmbar em atenção, vermelho estourado.</summary>
public sealed class NivelParaCorConverter : IValueConverter
{
    private static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#16A34A"));
    private static readonly IBrush Atencao = new SolidColorBrush(Color.Parse("#F59E0B"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ControleFinanceiro.Core.Enums.NivelOrcamento.Estourado => ValorParaCorConverter.DoTema("CorDespesa") ?? ValorParaCorConverter.Despesa,
        ControleFinanceiro.Core.Enums.NivelOrcamento.Atencao => Atencao,
        _ => Ok,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}
