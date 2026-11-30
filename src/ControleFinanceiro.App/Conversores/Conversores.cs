using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace ControleFinanceiro.App.Conversores;

/// <summary>Verde para valores positivos, vermelho para negativos.</summary>
public sealed class ValorParaCorConverter : IValueConverter
{
    public static readonly SolidColorBrush Positivo = Congelar("#15803D");
    public static readonly SolidColorBrush Negativo = Congelar("#DC2626");
    public static readonly SolidColorBrush Neutro = Congelar("#64748B");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var valor = value switch
        {
            decimal d => d,
            double d => (decimal)d,
            int i => i,
            _ => 0m,
        };

        if (parameter is "inverter") valor = -valor;
        return valor > 0 ? Positivo : valor < 0 ? Negativo : Neutro;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;

    private static SolidColorBrush Congelar(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed class HexParaBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            if (value is string hex && !string.IsNullOrWhiteSpace(hex))
                return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch (FormatException)
        {
        }

        return Brushes.SlateGray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Tamanho de arquivo em bytes → texto legível (ex.: "1,4 MB").</summary>
public sealed class TamanhoArquivoConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes) return string.Empty;
        return bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => string.Format(culture, "{0:0.#} KB", bytes / 1024d),
            _ => string.Format(culture, "{0:0.#} MB", bytes / (1024d * 1024)),
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Exibe o texto do atributo [Description] de um enum.</summary>
public sealed class DescricaoEnumConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Enum valor) return value ?? string.Empty;
        var campo = valor.GetType().GetField(valor.ToString());
        return campo?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? valor.ToString();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>bool/objeto/número → Visibility. Use ConverterParameter="inverter" para negar.</summary>
public sealed class VisivelSeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var verdadeiro = value switch
        {
            bool b => b,
            int i => i > 0,
            decimal d => d != 0,
            double d => d != 0,
            string s => !string.IsNullOrWhiteSpace(s),
            System.Collections.ICollection c => c.Count > 0,
            null => false,
            _ => true,
        };

        if (parameter is "inverter") verdadeiro = !verdadeiro;
        return verdadeiro ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Liga RadioButtons a um valor enum: IsChecked = (valor == parâmetro).</summary>
public sealed class IgualAoParametroConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() == parameter?.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is null) return Binding.DoNothing;
        return targetType.IsEnum ? Enum.Parse(targetType, parameter.ToString()!) : parameter.ToString()!;
    }
}

/// <summary>Número (pixels) → margem só à esquerda (recuo de itens filhos numa lista).</summary>
public sealed class RecuoEsquerdaConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new Thickness(value is double d ? d : 0, 0, 0, 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NegarConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>
/// Expõe o DataContext para elementos fora da árvore visual (ex.: colunas de DataGrid),
/// permitindo bindings como a visibilidade de uma coluna.
/// </summary>
public sealed class ProxyBinding : Freezable
{
    public static readonly DependencyProperty DadosProperty =
        DependencyProperty.Register(nameof(Dados), typeof(object), typeof(ProxyBinding));

    public object? Dados
    {
        get => GetValue(DadosProperty);
        set => SetValue(DadosProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new ProxyBinding();
}
