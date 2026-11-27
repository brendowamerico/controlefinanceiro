using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Servicos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Backups sobre um banco SQLite temporário, com relógio controlado pelo teste.</summary>
public sealed class BackupTests : IAsyncLifetime
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), $"cf-backup-{Guid.NewGuid():N}");
    private readonly RelogioDeTeste _relogio = new(new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero));
    private ServiceProvider _servicos = null!;
    private BackupService _backup = null!;

    private string Banco => Path.Combine(_pasta, "financas.db");
    private IDbContextFactory<AppDbContext> Fabrica => _servicos.GetRequiredService<IDbContextFactory<AppDbContext>>();

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_pasta);
        _servicos = new ServiceCollection().AddInfraestrutura(Banco).BuildServiceProvider();
        _backup = new BackupService(Fabrica, Banco, _relogio);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _servicos.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_pasta, recursive: true);
    }

    private async Task CriarContaAsync(string nome) =>
        await _servicos.GetRequiredService<IContaService>().SalvarAsync(new Conta { Nome = nome, SaldoInicial = 10m });

    private async Task<List<string>> ContasAsync() =>
        (await _servicos.GetRequiredService<IContaService>().ListarAsync(somenteAtivas: false)).Select(c => c.Nome).OrderBy(n => n).ToList();

    [Fact]
    public async Task BackupDiarioUmaVezPorDiaComLimite()
    {
        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        Assert.Empty(_backup.Listar()); // banco novo: nada a proteger antes da primeira migração

        Assert.NotNull(await _backup.CriarDiarioSeNecessarioAsync());
        Assert.Null(await _backup.CriarDiarioSeNecessarioAsync()); // mesmo dia
        Assert.Single(_backup.Listar());

        // 12 dias seguidos: só os 10 diários mais recentes ficam.
        for (var dia = 1; dia <= 12; dia++)
        {
            _relogio.Avancar(TimeSpan.FromDays(1));
            await _backup.CriarDiarioSeNecessarioAsync();
        }

        var lista = _backup.Listar();
        Assert.Equal(10, lista.Count);
        Assert.All(lista, b => Assert.Equal(TipoBackup.Diario, b.Tipo));
        Assert.Equal(_relogio.GetLocalNow().Date, lista[0].CriadoEm.Date); // mais recente primeiro

        // Manuais não entram no limite e não contam como "diário de hoje" de outro dia.
        for (var i = 0; i < 12; i++) await _backup.CriarAsync(TipoBackup.Manual);
        Assert.Equal(12, _backup.Listar().Count(b => b.Tipo == TipoBackup.Manual));
        Assert.Equal(10, _backup.Listar().Count(b => b.Tipo == TipoBackup.Diario));
    }

    [Fact]
    public async Task RestaurarVoltaOsDadosEGuardaOsAtuais()
    {
        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        await CriarContaAsync("Corrente");
        var backup = await _backup.CriarAsync(TipoBackup.Manual);

        await CriarContaAsync("Poupança"); // alteração depois do backup
        Assert.Equal(["Corrente", "Poupança"], await ContasAsync());

        _relogio.Avancar(TimeSpan.FromMinutes(5));
        await _backup.RestaurarAsync(backup.Caminho);

        Assert.Equal(["Corrente"], await ContasAsync());

        // Os dados de antes da restauração foram guardados e podem ser restaurados de volta.
        var antes = Assert.Single(_backup.Listar(), b => b.Tipo == TipoBackup.AntesDeRestaurar);
        await _backup.RestaurarAsync(antes.Caminho);
        Assert.Equal(["Corrente", "Poupança"], await ContasAsync());
    }

    [Fact]
    public async Task SalvarCopiaGeraArquivoRestauravel()
    {
        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        await CriarContaAsync("Corrente");

        var copia = Path.Combine(_pasta, "copia-pendrive.db");
        await _backup.SalvarCopiaAsync(copia);
        await CriarContaAsync("Carteira");

        await _backup.RestaurarAsync(copia);
        Assert.Equal(["Corrente"], await ContasAsync());

        await Assert.ThrowsAsync<RegraNegocioException>(() => _backup.SalvarCopiaAsync(Banco));
    }

    [Fact]
    public async Task RecusaArquivoQueNaoEBackupDoAplicativo()
    {
        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        await CriarContaAsync("Corrente");

        var texto = Path.Combine(_pasta, "qualquer.db");
        await File.WriteAllTextAsync(texto, "isto não é um banco");
        await Assert.ThrowsAsync<RegraNegocioException>(() => _backup.RestaurarAsync(texto));

        var outroBanco = Path.Combine(_pasta, "outro.db");
        await using (var conexao = new SqliteConnection($"Data Source={outroBanco};Pooling=False"))
        {
            await conexao.OpenAsync();
            await using var comando = conexao.CreateCommand();
            comando.CommandText = "CREATE TABLE Clientes (Id INTEGER);";
            await comando.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<RegraNegocioException>(() => _backup.RestaurarAsync(outroBanco));

        // Nada foi alterado e nenhum backup "antes de restaurar" foi criado.
        Assert.Equal(["Corrente"], await ContasAsync());
        Assert.Empty(_backup.Listar());
    }

    [Fact]
    public async Task BancoExistenteGanhaBackupAntesDaAtualizacao()
    {
        // Banco "de uma versão anterior": só a primeira migração aplicada.
        await using (var db = await Fabrica.CreateDbContextAsync())
            await db.GetService<IMigrator>().MigrateAsync("20261126152308_Inicial");

        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        var antes = Assert.Single(_backup.Listar());
        Assert.Equal(TipoBackup.AntesDaAtualizacao, antes.Tipo);

        // Já atualizado: abrir de novo não gera outro backup de atualização.
        await InicializadorBanco.InicializarAsync(Fabrica, _backup);
        Assert.Single(_backup.Listar());
    }

    private sealed class RelogioDeTeste(DateTimeOffset inicio) : TimeProvider
    {
        private DateTimeOffset _agora = inicio;
        public override DateTimeOffset GetUtcNow() => _agora;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Avancar(TimeSpan tempo) => _agora += tempo;
    }
}
