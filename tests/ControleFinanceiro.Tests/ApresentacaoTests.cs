using ControleFinanceiro.Apresentacao;
using ControleFinanceiro.Apresentacao.Servicos;
using ControleFinanceiro.Apresentacao.ViewModels;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>
/// As telas compartilhadas rodam sem WPF (como vão rodar no Android): carregam, navegam e mostram mensagens
/// só pelas interfaces da plataforma.
/// </summary>
public sealed class ApresentacaoTests : IAsyncLifetime
{
    private readonly string _banco = Path.Combine(Path.GetTempPath(), $"cf-apresentacao-{Guid.NewGuid():N}.db");
    private readonly NotificacaoDeTeste _notificacao = new();
    private readonly NavegacaoDeTeste _navegacao = new();
    private ServiceProvider _servicos = null!;

    private T S<T>() where T : notnull => _servicos.GetRequiredService<T>();

    public async Task InitializeAsync()
    {
        _servicos = new ServiceCollection()
            .AddInfraestrutura(_banco)
            .AddTelasCompartilhadas()
            .AddSingleton<INotificacao>(_notificacao)
            .AddSingleton<IDialogos, DialogosDeTeste>()
            .AddSingleton<INavegacao>(_navegacao)
            .BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(S<IDbContextFactory<AppDbContext>>());

        var conta = new Conta { Nome = "Corrente", SaldoInicial = 1000m };
        await S<IContaService>().SalvarAsync(conta);
        await S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = DateOnly.FromDateTime(DateTime.Today), Descricao = "Mercado", Valor = 120m, Tipo = TipoTransacao.Despesa, ContaId = conta.Id,
        });
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_banco);
    }

    [Fact]
    public async Task TodasAsTelasCarregamSemErro()
    {
        foreach (var tipo in Apresentacao.InjecaoDependencia.Telas)
        {
            var tela = (PaginaViewModel)_servicos.GetRequiredService(tipo);
            await tela.CarregarAsync();
            Assert.False(tela.Ocupado, tipo.Name);
        }

        Assert.Empty(_notificacao.Erros);
        Assert.Empty(_notificacao.Avisos);
    }

    [Fact]
    public async Task DashboardMostraOSaldoENavegaPelaInterface()
    {
        var dashboard = S<DashboardViewModel>();
        await dashboard.CarregarAsync();

        var contas = S<ContasViewModel>();
        await contas.CarregarAsync();
        Assert.Contains(contas.Contas, c => c.Conta.Nome == "Corrente" && c.Saldo == 880m);

        dashboard.IrParaTransacoesCommand.Execute(null);
        Assert.Equal(typeof(TransacoesViewModel), _navegacao.Ultima);
    }

    [Fact]
    public async Task CartoesEscolheOCartaoEPassaEntreAsFaturas()
    {
        var cartao = new CartaoCredito { Nome = "Visa", Limite = 1000m, DiaFechamento = 1, DiaVencimento = 10 };
        await S<ICartaoService>().SalvarAsync(cartao);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        foreach (var data in new[] { hoje.AddMonths(-2), hoje })
            await S<ITransacaoService>().SalvarAsync(new Transacao
            {
                Data = data, Descricao = "Compra", Valor = 50m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id,
            });

        var tela = S<CartoesViewModel>();
        await tela.CarregarAsync();
        tela.SelecionarCommand.Execute(tela.Cartoes.Single());
        for (var i = 0; i < 50 && (tela.Faturas.Count < 2 || tela.FaturaSelecionada is null); i++) await Task.Delay(100);

        var meses = tela.Faturas.Select(f => f.MesReferencia).Order().ToList();
        Assert.True(meses.Count >= 2);
        tela.FaturaSelecionada = tela.Faturas.Single(f => f.MesReferencia == meses[^1]);
        Assert.True(tela.TemFaturaAnterior);
        Assert.False(tela.TemProximaFatura);

        tela.FaturaAnteriorCommand.Execute(null);
        Assert.Equal(meses[^2], tela.FaturaSelecionada!.MesReferencia);
        Assert.True(tela.TemProximaFatura);

        tela.ProximaFaturaCommand.Execute(null);
        Assert.Equal(meses[^1], tela.FaturaSelecionada!.MesReferencia);
        Assert.Empty(_notificacao.Erros);
    }

    [Fact]
    public async Task GraficosEscolheOsUltimosMesesEMontaAsBarras()
    {
        var graficos = S<GraficosViewModel>();
        graficos.UltimosMesesCommand.Execute("3");
        await graficos.CarregarAsync();

        var mesAtual = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        Assert.Equal(3, graficos.Meses);
        Assert.Equal(mesAtual, graficos.MesFinal);
        Assert.Equal(3, graficos.BarrasMensais.Count);
        Assert.DoesNotContain(".", graficos.PeriodoTexto);

        // O mês com a despesa do Mercado (120) é o maior: barra cheia.
        var atual = graficos.BarrasMensais.Single(b => b.Mes == mesAtual);
        Assert.Equal(120m, atual.Despesas);
        Assert.Equal(1d, atual.FracaoDespesas);
        Assert.Empty(_notificacao.Erros);
    }

    [Fact]
    public async Task ConferenciaDeExtratoFiltraOsItensPelaSituacao()
    {
        var arquivo = Path.Combine(Path.GetTempPath(), $"cf-extrato-{Guid.NewGuid():N}.ofx");
        await File.WriteAllTextAsync(arquivo, """
            OFXHEADER:100
            DATA:OFXSGML

            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS>
            <BANKACCTFROM><BANKID>0260<BRANCHID>0001<ACCTID>12345-6</BANKACCTFROM>
            <BANKTRANLIST><DTSTART>20260101<DTEND>20260131
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20260105<TRNAMT>1500.00<FITID>A1<MEMO>Salário empresa</STMTTRN>
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260110<TRNAMT>-89.90<FITID>A2<NAME>NETFLIX<MEMO>Compra no débito</STMTTRN>
            </BANKTRANLIST>
            <LEDGERBAL><BALAMT>2410.10<DTASOF>20260131</LEDGERBAL>
            </STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """);
        try
        {
            var importacoes = S<ImportacoesViewModel>();
            await importacoes.CarregarAsync();
            await importacoes.AbrirArquivoAsync(arquivo);
            await importacoes.IniciarConferenciaCommand.ExecuteAsync(null);

            Assert.Empty(_notificacao.Erros);
            Assert.Equal("Pendentes", importacoes.FiltroStatus);
            Assert.Equal(2, importacoes.ItensVisiveis.Count);

            importacoes.ItensVisiveis[0].Selecionado = true;
            await importacoes.IgnorarSelecionadosCommand.ExecuteAsync(null);
            Assert.Single(importacoes.ItensVisiveis);

            importacoes.FiltroStatus = "Ignorados";
            Assert.Single(importacoes.ItensVisiveis);
            importacoes.FiltroStatus = "Todos";
            Assert.Equal(2, importacoes.ItensVisiveis.Count);
        }
        finally
        {
            File.Delete(arquivo);
        }
    }

    private sealed class NotificacaoDeTeste : INotificacao
    {
        public List<string> Erros { get; } = [];
        public List<string> Avisos { get; } = [];
        public void Sucesso(string mensagem, string titulo = "Pronto") { }
        public void Aviso(string mensagem, string titulo = "Atenção") => Avisos.Add(mensagem);
        public void Erro(string mensagem, string titulo = "Não foi possível concluir") => Erros.Add(mensagem);
    }

    private sealed class NavegacaoDeTeste : INavegacao
    {
        public Type? Ultima { get; private set; }
        public void NavegarPara<T>() where T : PaginaViewModel => Ultima = typeof(T);
    }

    private sealed class DialogosDeTeste : IDialogos
    {
        public Task<bool> ConfirmarAsync(string titulo, string mensagem, string textoConfirmar = "Confirmar", bool destrutivo = false) => Task.FromResult(false);
        public string? SelecionarArquivo(string titulo, string filtro) => null;
        public string? SalvarArquivo(string titulo, string filtro, string nomeSugerido) => null;
        public string? SelecionarPasta(string titulo, string? pastaInicial = null) => null;
        public Task<int> EscolherAsync(string titulo, string mensagem, string opcaoPrimaria, string opcaoSecundaria, bool destrutivo = false) => Task.FromResult(0);
        public Task<string?> PedirSenhaAsync(string titulo, string mensagem) => Task.FromResult<string?>(null);
        public Task AbrirNavegadorAsync(Uri endereco) => Task.CompletedTask;
    }
}
