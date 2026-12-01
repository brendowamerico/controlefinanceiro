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

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal d when d > 0 => Receita,
        decimal d when d < 0 => Despesa,
        _ => Neutro,
    };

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
