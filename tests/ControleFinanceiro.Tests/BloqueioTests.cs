using ControleFinanceiro.Core.Seguranca;

namespace ControleFinanceiro.Tests;

public sealed class BloqueioTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), $"cf-bloqueio-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_pasta)) Directory.Delete(_pasta, recursive: true);
    }

    [Theory]
    [InlineData("2580", true)]
    [InlineData("73915", true)]
    [InlineData("123", false)]       // curto
    [InlineData("123456789", false)] // longo
    [InlineData("12a4", false)]      // letra
    [InlineData("1111", false)]      // repetido
    [InlineData("1234", false)]      // sequência
    [InlineData("9876", false)]      // sequência ao contrário
    [InlineData("", false)]
    public void ValidaOPin(string pin, bool valido) => Assert.Equal(valido, Pin.Validar(pin) is null);

    [Fact]
    public void GuardaSoOHashEConfereOPin()
    {
        var config = new ConfiguracaoBloqueio();
        config.DefinirPin("2580");
        config.Gravar(_pasta);

        var texto = File.ReadAllText(Path.Combine(_pasta, ConfiguracaoBloqueio.NomeArquivo));
        Assert.DoesNotContain("2580", texto);

        var lida = ConfiguracaoBloqueio.Ler(_pasta);
        Assert.True(lida.Ativo);
        Assert.Equal(4, lida.Tamanho);
        Assert.True(lida.Conferir("2580"));
        Assert.False(lida.Conferir("2581"));

        // O mesmo PIN gera outro hash (sal novo).
        var outra = new ConfiguracaoBloqueio();
        outra.DefinirPin("2580");
        Assert.NotEqual(lida.Hash, outra.Hash);
    }

    [Fact]
    public void SemArquivoOuArquivoEstragadoFicaDesligado()
    {
        Assert.False(ConfiguracaoBloqueio.Ler(_pasta).Ativo);

        Directory.CreateDirectory(_pasta);
        File.WriteAllText(Path.Combine(_pasta, ConfiguracaoBloqueio.NomeArquivo), "{ isto não é json");
        Assert.False(ConfiguracaoBloqueio.Ler(_pasta).Ativo);
    }

    [Fact]
    public void DesativarApagaOPin()
    {
        var config = new ConfiguracaoBloqueio();
        config.DefinirPin("2580");
        config.Desativar();
        Assert.False(config.Ativo);
        Assert.Null(config.Hash);
        Assert.False(config.Conferir("2580"));
    }

    [Fact]
    public void BloqueiaDepoisDoTempoEmSegundoPlano()
    {
        var config = new ConfiguracaoBloqueio { MinutosParaBloquear = 5 };
        config.DefinirPin("2580");
        var saiu = new DateTime(2026, 12, 1, 10, 0, 0);

        Assert.False(config.DeveBloquear(saiu, saiu.AddMinutes(4)));
        Assert.True(config.DeveBloquear(saiu, saiu.AddMinutes(5)));

        config.MinutosParaBloquear = 0;
        Assert.True(config.DeveBloquear(saiu, saiu));

        config.Desativar();
        Assert.False(config.DeveBloquear(saiu, saiu.AddHours(1)));
    }

    [Fact]
    public void ErrosEEsperaContinuamDepoisDeFecharOApp()
    {
        var agora = new DateTime(2026, 12, 1, 10, 0, 0);
        var config = new ConfiguracaoBloqueio();
        config.DefinirPin("2580");
        var tentativas = new TentativasPin();
        for (var i = 0; i < 5; i++) tentativas.Errou(agora);
        config.Erros = tentativas.Erros;
        config.EsperarAte = tentativas.EsperarAte;
        config.Gravar(_pasta);

        // "Reabriu o app": a espera continua.
        var lida = ConfiguracaoBloqueio.Ler(_pasta);
        var restaurada = new TentativasPin(lida.Erros, lida.EsperarAte);
        Assert.True(restaurada.Aguardando(agora.AddSeconds(10)));
        Assert.Equal(5, restaurada.Erros);
        Assert.True(lida.EsconderNosRecentes);

        // Trocar o PIN zera a contagem.
        lida.DefinirPin("3691");
        Assert.Equal(0, lida.Erros);
        Assert.Null(lida.EsperarAte);
    }

    [Fact]
    public void EsperaDepoisDeCincoErrosEDobraACadaRodada()
    {
        var tentativas = new TentativasPin();
        var agora = new DateTime(2026, 12, 1, 10, 0, 0);

        for (var i = 0; i < 4; i++) tentativas.Errou(agora);
        Assert.False(tentativas.Aguardando(agora));

        tentativas.Errou(agora);
        Assert.True(tentativas.Aguardando(agora));
        Assert.Equal(TimeSpan.FromSeconds(30), tentativas.Falta(agora));
        Assert.False(tentativas.Aguardando(agora.AddSeconds(30)));

        for (var i = 0; i < 5; i++) tentativas.Errou(agora);
        Assert.Equal(TimeSpan.FromSeconds(60), tentativas.Falta(agora));

        tentativas.Acertou();
        Assert.False(tentativas.Aguardando(agora));
        Assert.Equal(0, tentativas.Erros);
    }
}
