using System.Globalization;
using System.Text;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.Core.Util;

/// <summary>
/// Gera arquivos CSV que o Excel em português abre direto: separador ";", vírgula decimal, datas dd/MM/aaaa
/// e UTF-8 com BOM (para os acentos aparecerem certos).
/// </summary>
public static class ExportadorCsv
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Transacoes(IEnumerable<Transacao> transacoes) => Gerar(
        ["Data", "Descrição", "Tipo", "Valor", "Categoria", "Subcategoria", "Conta/Cartão", "Situação", "Etiquetas", "Observação"],
        transacoes.Select(t => new object?[]
        {
            t.Data, t.Descricao, t.Tipo == TipoTransacao.Receita ? "Receita" : "Despesa", t.ValorComSinal,
            t.Categoria?.Nome, t.Subcategoria?.Nome, t.Conta?.Nome ?? t.CartaoCredito?.Nome,
            t.Situacao.ToString(), t.Etiquetas, t.Observacao,
        }));

    public static string Relatorio(IEnumerable<LinhaRelatorio> linhas) => Gerar(
        ["Mês", "Tipo", "Categoria", "Subcategoria", "Total", "Lançamentos"],
        linhas.Select(l => new object?[]
        {
            l.Mes.ToString("MM/yyyy", PtBr), l.Tipo == TipoTransacao.Receita ? "Receita" : "Despesa",
            l.Categoria, l.Subcategoria, l.Total, l.Quantidade,
        }));

    public static string Gerar(IEnumerable<string> cabecalho, IEnumerable<IEnumerable<object?>> linhas)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', cabecalho.Select(Escapar)));
        foreach (var linha in linhas)
            sb.AppendLine(string.Join(';', linha.Select(Formatar).Select(Escapar)));
        return sb.ToString();
    }

    /// <summary>Grava com BOM para o Excel reconhecer UTF-8.</summary>
    public static Task SalvarAsync(string caminho, string conteudo) =>
        File.WriteAllTextAsync(caminho, conteudo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private static string Formatar(object? valor) => valor switch
    {
        null => string.Empty,
        decimal d => d.ToString("0.00", PtBr),
        DateOnly data => data.ToString("dd/MM/yyyy", PtBr),
        IFormattable f => f.ToString(null, PtBr),
        _ => valor.ToString() ?? string.Empty,
    };

    private static string Escapar(string texto) =>
        texto.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{texto.Replace("\"", "\"\"")}\"" : texto;
}
