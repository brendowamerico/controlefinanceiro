using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Pdf;
using AndroidX.Core.Content;
using ControleFinanceiro.Core.Resumos;

namespace ControleFinanceiro.Movel.Android;

/// <summary>
/// O relatório do mês em PDF (A4), desenhado com o próprio Android (PdfDocument), e a janela de compartilhar.
/// O arquivo fica no cache do app e é entregue pelo FileProvider: só quem recebe o compartilhamento lê.
/// </summary>
internal static class RelatorioPdf
{
    private const int Largura = 595; // A4 em pontos
    private const int Altura = 842;
    private const float Margem = 48;
    private static readonly CultureInfo Br = new("pt-BR");

    public static Task CompartilharAsync(Context contexto, RelatorioMes relatorio) => Task.Run(() =>
    {
        var arquivo = Gerar(contexto, relatorio);
        var endereco = FileProvider.GetUriForFile(contexto, contexto.PackageName + ".arquivos", arquivo)!;
        var enviar = new Intent(Intent.ActionSend)
            .SetType("application/pdf")
            .PutExtra(Intent.ExtraStream, endereco)
            .PutExtra(Intent.ExtraSubject, $"Relatório de {relatorio.Titulo}")
            .AddFlags(ActivityFlags.GrantReadUriPermission);
        var escolher = Intent.CreateChooser(enviar, "Compartilhar o relatório")!.AddFlags(ActivityFlags.NewTask);
        (MainActivity.Atual as Context ?? contexto).StartActivity(escolher);
    });

    private static Java.IO.File Gerar(Context contexto, RelatorioMes r)
    {
        var pasta = new Java.IO.File(contexto.CacheDir, "relatorios");
        pasta.Mkdirs();
        foreach (var antigo in pasta.ListFiles() ?? []) antigo.Delete();
        var arquivo = new Java.IO.File(pasta, $"Relatorio-{r.Mes:yyyy-MM}.pdf");

        using var documento = new PdfDocument();
        var pagina = documento.StartPage(new PdfDocument.PageInfo.Builder(Largura, Altura, 1).Create());
        var tela = pagina.Canvas!;
        var y = Margem;

        Paint Texto(float tamanho, string cor = "#0F172A", bool negrito = false) => new()
        {
            AntiAlias = true,
            TextSize = tamanho,
            Color = Color.ParseColor(cor),
            FakeBoldText = negrito,
        };

        string Dinheiro(decimal v) => v.ToString("C", Br);
        void Direita(string texto, float yLinha, Paint tinta) => tela.DrawText(texto, Largura - Margem - tinta.MeasureText(texto), yLinha, tinta);

        // Cabeçalho
        tela.DrawText("Controle Financeiro", Margem, y, Texto(11, "#64748B"));
        y += 26;
        tela.DrawText($"Relatório de {r.Titulo}", Margem, y, Texto(22, negrito: true));
        y += 30;

        // Resumo
        var rotulo = Texto(11, "#64748B");
        tela.DrawText("Entradas", Margem, y, rotulo);
        tela.DrawText("Saídas", Margem + 170, y, rotulo);
        tela.DrawText("Resultado", Margem + 340, y, rotulo);
        y += 20;
        tela.DrawText(Dinheiro(r.Receitas), Margem, y, Texto(16, "#16A34A", true));
        tela.DrawText(Dinheiro(r.Despesas), Margem + 170, y, Texto(16, "#DC2626", true));
        tela.DrawText(Dinheiro(r.Resultado), Margem + 340, y, Texto(16, r.Resultado >= 0 ? "#16A34A" : "#DC2626", true));
        y += 16;
        tela.DrawText($"em {r.NomeMesAnterior}: {Dinheiro(r.ReceitasAnterior)}", Margem, y, Texto(9, "#64748B"));
        tela.DrawText($"em {r.NomeMesAnterior}: {Dinheiro(r.DespesasAnterior)}", Margem + 170, y, Texto(9, "#64748B"));
        tela.DrawText($"em {r.NomeMesAnterior}: {Dinheiro(r.ResultadoAnterior)}", Margem + 340, y, Texto(9, "#64748B"));
        y += 24;
        tela.DrawText(r.ComparacaoDespesas, Margem, y, Texto(12));
        y += 18;
        tela.DrawText($"Saldo das contas na data do relatório: {Dinheiro(r.SaldoContas)}", Margem, y, Texto(10, "#64748B"));
        y += 30;

        // Categorias, com barras
        tela.DrawText("Gastos por categoria", Margem, y, Texto(14, negrito: true));
        y += 8;
        if (r.Categorias.Count == 0)
        {
            y += 18;
            tela.DrawText("Nenhuma despesa neste mês.", Margem, y, Texto(11, "#64748B"));
        }

        var larguraBarra = Largura - 2 * Margem;
        foreach (var c in r.Categorias)
        {
            y += 22;
            tela.DrawText(c.Categoria, Margem, y, Texto(11));
            Direita($"{Dinheiro(c.Total)}   {c.Variacao}", y, Texto(11, c.Subiu ? "#DC2626" : "#0F172A"));
            y += 6;
            tela.DrawRoundRect(new RectF(Margem, y, Margem + larguraBarra, y + 6), 3, 3, new Paint { Color = Color.ParseColor("#E2E8F0") });
            var cor = c.Cor is { Length: > 0 } hex && hex.StartsWith('#') ? hex : "#2563EB";
            tela.DrawRoundRect(new RectF(Margem, y, Margem + Math.Max(6, larguraBarra * (float)c.Fracao), y + 6), 3, 3,
                new Paint { Color = Color.ParseColor(cor), AntiAlias = true });
            y += 6;
        }

        y += 30;

        // Maiores gastos
        if (r.MaioresGastos.Count > 0)
        {
            tela.DrawText("Maiores gastos", Margem, y, Texto(14, negrito: true));
            foreach (var g in r.MaioresGastos)
            {
                y += 20;
                var descricao = g.Descricao.Length > 48 ? g.Descricao[..47] + "…" : g.Descricao;
                tela.DrawText($"{g.Data:dd/MM}  {descricao}", Margem, y, Texto(11));
                Direita(Dinheiro(g.Valor), y, Texto(11, "#DC2626", true));
                y += 13;
                tela.DrawText(g.Categoria, Margem + 38, y, Texto(9, "#64748B"));
            }
        }

        tela.DrawText($"Gerado em {DateTime.Now:dd/MM/yyyy 'às' HH:mm}", Margem, Altura - 30, Texto(9, "#94A3B8"));
        documento.FinishPage(pagina);

        using (var saida = new FileStream(arquivo.AbsolutePath, FileMode.Create))
            documento.WriteTo(saida);
        documento.Close();
        return arquivo;
    }
}
