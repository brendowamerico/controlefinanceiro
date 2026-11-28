using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

/// <summary>Uma linha da conferência do extrato.</summary>
public partial class ItemConferenciaViewModel : ObservableObject
{
    private readonly ItemImportacao _item;

    public ItemConferenciaViewModel(ItemImportacao item, IReadOnlyList<Categoria> categorias, Transacao? correspondente)
    {
        _item = item;
        Categorias = categorias;
        Correspondente = correspondente;
        Descricao = item.Descricao;
        Categoria = categorias.FirstOrDefault(c => c.Id == item.CategoriaId);
        Subcategoria = Subcategorias.FirstOrDefault(s => s.Id == item.SubcategoriaId);
    }

    public int Id => _item.Id;
    public DateOnly Data => _item.Data;
    public string? Documento => _item.Documento;
    public string DescricaoOriginal => _item.DescricaoOriginal;

    /// <summary>Tipo da operação no extrato (ex.: "COMPRA CARTAO VISA", "PIX RECEBIDO"), exibido como apoio à descrição.</summary>
    public string? TipoOperacao
    {
        get
        {
            // Na fatura de cartão a linha de apoio mostra a parcela.
            if (_item is { Parcela: { } parcela, TotalParcelas: { } total }) return $"Parcela {parcela} de {total}";
            if (_item.PagamentoFatura) return "Pagamento da fatura anterior";

            var primeiraLinha = _item.DescricaoOriginal.Split(" / ")[0];
            var tipo = System.Text.RegularExpressions.Regex.Replace(primeiraLinha, @"^\d+-", string.Empty).Trim();
            return tipo.Length == 0 || string.Equals(tipo, Descricao, StringComparison.OrdinalIgnoreCase) ? null : tipo;
        }
    }
    public decimal Valor => _item.Valor;
    public decimal? SaldoApos => _item.SaldoApos;
    public StatusItemImportacao Status => _item.Status;
    public bool Duplicado => _item.Duplicado;
    public bool PagamentoFatura => _item.PagamentoFatura;
    public bool Editavel => Status != StatusItemImportacao.Aprovado && !PagamentoFatura;
    public IReadOnlyList<Categoria> Categorias { get; }
    public Transacao? Correspondente { get; }

    public string Situacao => Status switch
    {
        _ when PagamentoFatura => "Pagamento",
        StatusItemImportacao.Aprovado => "Aprovado",
        StatusItemImportacao.Ignorado when Duplicado => "Já importado",
        StatusItemImportacao.Ignorado => "Ignorado",
        _ when Correspondente is not null => "Conciliar",
        _ => "Pendente",
    };

    public string? Dica => PagamentoFatura
        ? "Pagamento da fatura anterior: já foi registrado na conta que pagou, por isso fica fora da fatura (não conta duas vezes)."
        : Correspondente is not null && Status == StatusItemImportacao.Pendente
            ? Correspondente.CartaoCreditoId is not null
                ? $"Será conciliado com a compra já lançada \"{Correspondente.Descricao}\" de {Correspondente.Data:dd/MM/yyyy} (fatura {Correspondente.MesFatura:MM/yyyy})"
                : $"Será conciliado com o lançamento manual \"{Correspondente.Descricao}\" de {Correspondente.Data:dd/MM/yyyy}"
            : Duplicado ? "Este lançamento já existe no sistema (importado anteriormente)." : DescricaoOriginal;

    [ObservableProperty] private bool _selecionado;
    [ObservableProperty] private string _descricao = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subcategorias), nameof(TemSubcategorias))]
    private Categoria? _categoria;

    [ObservableProperty] private Subcategoria? _subcategoria;

    /// <summary>Subcategorias da categoria escolhida (a lista muda junto com a categoria).</summary>
    public IReadOnlyList<Subcategoria> Subcategorias => Categoria?.Subcategorias.ToList() ?? [];
    public bool TemSubcategorias => Subcategorias.Count > 0;

    partial void OnCategoriaChanged(Categoria? value)
    {
        if (Subcategoria is not null && Subcategoria.CategoriaId != value?.Id)
            Subcategoria = null;
    }
}
