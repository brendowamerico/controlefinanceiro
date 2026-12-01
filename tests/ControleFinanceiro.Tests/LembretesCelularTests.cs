using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Lembretes;

namespace ControleFinanceiro.Tests;

public sealed class LembretesCelularTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), $"cf-lembretes-{Guid.NewGuid():N}");
    private static readonly DateTime Agora = new(2026, 12, 1, 9, 0, 0);

    public void Dispose()
    {
        if (Directory.Exists(_pasta)) Directory.Delete(_pasta, recursive: true);
    }

    private sealed class ServicoFalso(params Lembrete[] lembretes) : ILembreteService
    {
        public OpcoesLembretes? Recebidas { get; private set; }

        public Task<IReadOnlyList<Lembrete>> CalcularAsync(OpcoesLembretes opcoes)
        {
            Recebidas = opcoes;
            return Task.FromResult<IReadOnlyList<Lembrete>>(lembretes);
        }
    }

    private void Ativar(int dias = 3) => new ConfiguracaoLembretesCelular { Ativos = true, DiasAntesDoVencimento = dias }.Gravar(_pasta);

    [Fact]
    public async Task DesligadoNaoAvisa()
    {
        var servico = new ServicoFalso(new Lembrete(TipoLembrete.ContaAVencer, "conta:1:hoje", "Conta a pagar: Luz", "R$ 100,00 — vence hoje."));
        Assert.Null(await VerificacaoLembretes.VerificarAsync(servico, _pasta, Agora));
    }

    [Fact]
    public async Task AvisaUmaVezCadaLembreteENaoPedeImportacaoNoCelular()
    {
        Ativar(dias: 5);
        var luz = new Lembrete(TipoLembrete.ContaAVencer, "conta:1:hoje", "Conta a pagar: Luz", "R$ 100,00 — vence hoje.", Urgente: true);
        var servico = new ServicoFalso(luz);

        var aviso = await VerificacaoLembretes.VerificarAsync(servico, _pasta, Agora);
        Assert.NotNull(aviso);
        Assert.Equal("Conta a pagar: Luz", aviso.Titulo);
        Assert.True(aviso.Urgente);
        Assert.Equal(5, servico.Recebidas!.DiasAntesDoVencimento);
        Assert.False(servico.Recebidas.ImportarExtrato);

        // Na verificação seguinte, o mesmo lembrete não avisa de novo.
        Assert.Null(await VerificacaoLembretes.VerificarAsync(servico, _pasta, Agora.AddHours(12)));

        // "Avisar agora" repete todos.
        Assert.NotNull(await VerificacaoLembretes.VerificarAsync(servico, _pasta, Agora.AddHours(12), todos: true));
    }

    [Fact]
    public async Task VariosLembretesViramUmaNotificacaoSo()
    {
        Ativar();
        var servico = new ServicoFalso(
            new Lembrete(TipoLembrete.FaturaVencendo, "fatura:7:202612:hoje", "Fatura Visa", "R$ 300,00 — vence hoje.", Urgente: true),
            new Lembrete(TipoLembrete.ContaAVencer, "conta:2:antes", "Conta a pagar: Internet", "R$ 99,90 — vence amanhã."));

        var aviso = await VerificacaoLembretes.VerificarAsync(servico, _pasta, Agora);
        Assert.NotNull(aviso);
        Assert.Equal("2 lembretes", aviso.Titulo);
        Assert.Contains("Fatura Visa", aviso.Texto);
        Assert.Contains("Internet", aviso.Texto);
        Assert.Equal("fatura:7:202612:hoje", aviso.Chave);
    }

    [Fact]
    public async Task AvisarAgoraSemNadaDizQueEstaEmDia()
    {
        var aviso = await VerificacaoLembretes.VerificarAsync(new ServicoFalso(), _pasta, Agora, todos: true);
        Assert.NotNull(aviso);
        Assert.Contains("em dia", aviso.Texto);
    }

    [Theory]
    [InlineData("fatura:7:202612:hoje", TelaLembrete.Cartoes, 7, 2026, 12)]
    [InlineData("fechamento:3:202701", TelaLembrete.Cartoes, 3, 2027, 1)]
    [InlineData("orcamento:4:202612:Estourado", TelaLembrete.Orcamentos, null, null, null)]
    [InlineData("conta:15:hoje", TelaLembrete.Inicio, null, null, null)]
    [InlineData("cobranca:9:atrasada:20261201", TelaLembrete.Inicio, null, null, null)]
    [InlineData("", TelaLembrete.Inicio, null, null, null)]
    [InlineData("fatura:x:2026", TelaLembrete.Inicio, null, null, null)]
    public void TocarNaNotificacaoAbreATelaCerta(string chave, TelaLembrete tela, int? cartao, int? ano, int? mes)
    {
        var destino = DestinoLembrete.De(chave);
        Assert.Equal(tela, destino.Tela);
        Assert.Equal(cartao, destino.CartaoId);
        Assert.Equal(ano is null ? null : new DateOnly(ano.Value, mes!.Value, 1), destino.MesFatura);
    }
}
