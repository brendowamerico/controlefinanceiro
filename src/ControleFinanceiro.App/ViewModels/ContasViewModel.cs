using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ControleFinanceiro.App.Servicos;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;

namespace ControleFinanceiro.App.ViewModels;

public partial class ContasViewModel(INotificacao notificacao, IDialogos dialogos, IContaService contas) : PaginaViewModel(notificacao)
{
    [ObservableProperty] private IReadOnlyList<ContaResumo> _contas = [];
    [ObservableProperty] private decimal _saldoTotal;
    [ObservableProperty] private decimal _saldoPrevistoTotal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editando), nameof(TituloEditor), nameof(EditandoExistente))]
    private Conta? _emEdicao;

    public bool Editando => EmEdicao is not null;
    public bool EditandoExistente => EmEdicao?.Id > 0;
    public string TituloEditor => EmEdicao?.Id > 0 ? "Editar conta" : "Nova conta";
    public IReadOnlyList<OpcaoEnum<TipoConta>> Tipos => OpcaoEnum<TipoConta>.Todas;
    public IReadOnlyList<string> Cores => Paleta.Cores;

    public override Task CarregarAsync() => ExecutarAsync(async () =>
    {
        Contas = await contas.ListarComSaldoAsync();
        SaldoTotal = Contas.Where(c => c.Conta.Ativa).Sum(c => c.Saldo);
        SaldoPrevistoTotal = Contas.Where(c => c.Conta.Ativa).Sum(c => c.SaldoPrevisto);
    });

    [RelayCommand]
    private void Nova() => EmEdicao = new Conta();

    [RelayCommand]
    private void Editar(ContaResumo? resumo)
    {
        if (resumo is null) return;
        var c = resumo.Conta;
        EmEdicao = new Conta
        {
            Id = c.Id, CriadoEm = c.CriadoEm, Nome = c.Nome, Tipo = c.Tipo, Banco = c.Banco, Agencia = c.Agencia,
            Numero = c.Numero, SaldoInicial = c.SaldoInicial, Cor = c.Cor, Ativa = c.Ativa,
        };
    }

    [RelayCommand]
    private void Cancelar() => EmEdicao = null;

    [RelayCommand]
    private Task ExcluirEmEdicao() => Excluir(Contas.FirstOrDefault(c => c.Conta.Id == EmEdicao?.Id));

    [RelayCommand]
    private void DefinirCor(string cor)
    {
        if (EmEdicao is null) return;
        EmEdicao.Cor = cor;
        OnPropertyChanged(nameof(EmEdicao));
    }

    [RelayCommand]
    private async Task Salvar()
    {
        if (EmEdicao is null) return;
        if (await ExecutarAsync(() => contas.SalvarAsync(EmEdicao)))
        {
            Notificacao.Sucesso("Conta salva.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }

    [RelayCommand]
    private async Task Excluir(ContaResumo? resumo)
    {
        if (resumo is null) return;
        if (!await dialogos.ConfirmarAsync("Excluir conta", $"Deseja excluir a conta \"{resumo.Conta.Nome}\"?", "Excluir", destrutivo: true))
            return;

        if (await ExecutarAsync(() => contas.ExcluirAsync(resumo.Conta.Id)))
        {
            Notificacao.Sucesso("Conta excluída.");
            EmEdicao = null;
            await CarregarAsync();
        }
    }
}
