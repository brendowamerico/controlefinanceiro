#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ControleFinanceiro.App.Diagnostico;

/// <summary>
/// Apenas em Debug: verifica a associação do gatilho "pressionado" (Foreground ← PressedForeground) do
/// template do ui:Button em uso, aplicando-a a um botão real declarado em DataTemplate (ação de linha da lista).
/// Gatilhos de template sem TargetName atuam sobre o próprio botão, então a sonda reproduz fielmente o que o
/// WPF faz ao pressionar — sem depender do mouse nem mover a janela.
/// </summary>
internal static class TesteBotaoPressionado
{
    private static readonly DependencyProperty SondaProperty =
        DependencyProperty.RegisterAttached("Sonda", typeof(object), typeof(TesteBotaoPressionado));

    /// <summary>Retorna a descrição do resultado: "OK" ou o motivo da falha.</summary>
    public static string Verificar(Wpf.Ui.Controls.Button botao)
    {
        var setter = botao.Template.Triggers
            .OfType<MultiTrigger>()
            .SelectMany(t => t.Setters.OfType<Setter>())
            .FirstOrDefault(s => s.Property == Control.ForegroundProperty && s.TargetName is null && s.Value is BindingBase);

        if (setter?.Value is not Binding binding) return "setter de PressedForeground não encontrado no template";

        var expressao = BindingOperations.SetBinding(botao, SondaProperty, binding);
        var resultado = expressao.Status == BindingStatus.Active
            ? $"OK (RelativeSource {binding.RelativeSource?.Mode} resolve para {botao.GetType().Name})"
            : $"FALHA ({expressao.Status}): RelativeSource {binding.RelativeSource?.Mode} aponta para {botao.TemplatedParent?.GetType().Name ?? "nulo"}";
        BindingOperations.ClearBinding(botao, SondaProperty);
        return resultado;
    }

    /// <summary>Primeiro botão "Editar" dentro de uma linha da grade (declarado em DataTemplate).</summary>
    public static Wpf.Ui.Controls.Button? BotaoEditarDaGrade(DependencyObject raiz) =>
        Descendentes(raiz)
            .OfType<Wpf.Ui.Controls.Button>()
            .FirstOrDefault(b => b.ToolTip is "Editar" && Ancestrais(b).OfType<DataGridRow>().Any());

    private static IEnumerable<DependencyObject> Descendentes(DependencyObject raiz)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var filho = VisualTreeHelper.GetChild(raiz, i);
            yield return filho;
            foreach (var neto in Descendentes(filho)) yield return neto;
        }
    }

    private static IEnumerable<DependencyObject> Ancestrais(DependencyObject elemento)
    {
        for (var atual = VisualTreeHelper.GetParent(elemento); atual is not null; atual = VisualTreeHelper.GetParent(atual))
            yield return atual;
    }

    public static void Registrar(string arquivo, string cenario, string resultado) =>
        File.AppendAllText(arquivo, $"[{cenario}] {resultado}\n");
}
#endif
