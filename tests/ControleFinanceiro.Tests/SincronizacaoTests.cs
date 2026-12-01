using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Abstracoes;
using ControleFinanceiro.Core.Entities;
using ControleFinanceiro.Core.Enums;
using ControleFinanceiro.Infrastructure;
using ControleFinanceiro.Infrastructure.Dados;
using ControleFinanceiro.Infrastructure.Sincronizacao;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Tests;

/// <summary>Dois aparelhos (dois bancos) sincronizando pela mesma pasta.</summary>
public sealed class SincronizacaoTests : IAsyncLifetime
{
    private const string Senha = "senha-forte";
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"cf-sync-{Guid.NewGuid():N}");
    private readonly RelogioDeTeste _relogio = new(new DateTime(2026, 1, 15, 12, 0, 0));
    private Aparelho _pc = null!;
    private Aparelho _celular = null!;
    private string PastaNuvem => Path.Combine(_raiz, "nuvem");
    private DriveFalso? _drive;

    /// <summary>Onde a sincronização fica: a pasta ou, se o teste ligar <see cref="_drive"/>, a conta do Google (simulada).</summary>
    private IArmazenamentoSync Pasta => _drive is null ? new ArmazenamentoPasta(PastaNuvem) : _drive.Armazenamento();

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    private sealed class Aparelho(string banco, ServiceProvider servicos) : IAsyncDisposable
    {
        public string Banco { get; } = banco;
        public byte[] Chave { get; set; } = [];
        public T S<T>() where T : notnull => servicos.GetRequiredService<T>();
        public ISincronizacaoService Sync => S<ISincronizacaoService>();
        public AppDbContext Db() => S<IDbContextFactory<AppDbContext>>().CreateDbContext();
        public ValueTask DisposeAsync() => servicos.DisposeAsync();
    }

    private async Task<Aparelho> NovoAparelhoAsync(string nome, string? copiarDe = null)
    {
        var banco = Path.Combine(_raiz, nome, "financas.db");
        Directory.CreateDirectory(Path.GetDirectoryName(banco)!);
        if (copiarDe is not null) File.Copy(copiarDe, banco);
        var servicos = new ServiceCollection().AddInfraestrutura(banco).AddSingleton<TimeProvider>(_relogio).BuildServiceProvider();
        await InicializadorBanco.InicializarAsync(servicos.GetRequiredService<IDbContextFactory<AppDbContext>>());
        return new Aparelho(banco, servicos);
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(PastaNuvem);
        _pc = await NovoAparelhoAsync("pc");
        _celular = await NovoAparelhoAsync("celular");
    }

    public async Task DisposeAsync()
    {
        await _pc.DisposeAsync();
        await _celular.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_raiz, recursive: true);
    }

    private async Task<ResultadoSincronizacao> SincronizarAsync(Aparelho aparelho)
    {
        await Task.Delay(5); // selos de tempo distintos entre as alterações dos dois lados
        return await aparelho.Sync.SincronizarAsync(Pasta, aparelho.Chave);
    }

    private async Task SincronizarTodosAsync()
    {
        await SincronizarAsync(_pc);
        await SincronizarAsync(_celular);
        await SincronizarAsync(_pc);
    }

    /// <summary>Retrato dos dados, independente dos Ids locais.</summary>
    private static async Task<List<string>> RetratoAsync(Aparelho aparelho)
    {
        await using var db = aparelho.Db();
        var linhas = new List<string>();
        linhas.AddRange(await db.Contas.Select(c => $"conta {c.Uid} {c.Nome} {c.SaldoInicial}").ToListAsync());
        linhas.AddRange(await db.Categorias.Select(c => $"categoria {c.Tipo} {c.Nome} {c.Cor}").ToListAsync());
        linhas.AddRange(await db.Subcategorias.Select(s => $"sub {s.Categoria!.Nome} {s.Nome}").ToListAsync());
        linhas.AddRange(await db.Cartoes.Select(c => $"cartao {c.Uid} {c.Nome} {c.Limite} {c.ContaPagamento!.Uid}").ToListAsync());
        linhas.AddRange(await db.Transacoes.Select(t =>
                $"transacao {t.Uid} {t.Data} {t.Descricao} {t.Valor} {t.Situacao} {t.Categoria!.Nome} {t.Subcategoria!.Nome} " +
                $"{t.Conta!.Uid} {t.CartaoCredito!.Uid} {t.MesFatura} {t.DividaId != null} {t.TransferenciaId != null} {t.TransacaoPrincipalId != null}")
            .ToListAsync());
        linhas.AddRange(await db.Transferencias.Select(t => $"transferencia {t.Uid} {t.Valor} {t.ContaOrigem!.Uid} {t.ContaDestino!.Uid}").ToListAsync());
        linhas.AddRange(await db.Dividas.Select(d => $"divida {d.Uid} {d.Descricao} {d.Conta!.Uid}").ToListAsync());
        linhas.Sort(StringComparer.Ordinal);
        return linhas;
    }

    private async Task<(Conta Corrente, Conta Poupanca)> DadosIniciaisAsync()
    {
        var corrente = new Conta { Nome = "Corrente", SaldoInicial = 1000m };
        var poupanca = new Conta { Nome = "Poupança", SaldoInicial = 500m };
        await _pc.S<IContaService>().SalvarAsync(corrente);
        await _pc.S<IContaService>().SalvarAsync(poupanca);

        var categorias = await _pc.S<ICategoriaService>().ListarAsync(TipoTransacao.Despesa);
        var mercado = categorias.Single(c => c.Nome == "Mercado");
        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 10), Descricao = "Compras do mês", Valor = 350m, Tipo = TipoTransacao.Despesa,
            ContaId = corrente.Id, CategoriaId = mercado.Id, SubcategoriaId = mercado.Subcategorias.First().Id,
        });

        var cartao = new CartaoCredito { Nome = "Cartão", Limite = 3000m, DiaFechamento = 5, DiaVencimento = 12, ContaPagamentoId = corrente.Id };
        await _pc.S<ICartaoService>().SalvarAsync(cartao);
        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 11), Descricao = "Notebook", Valor = 3000m, Tipo = TipoTransacao.Despesa, CartaoCreditoId = cartao.Id,
        }, parcelas: 10);

        await _pc.S<ITransferenciaService>().SalvarAsync(new Transferencia
        {
            Data = D(2026, 1, 12), Valor = 200m, ContaOrigemId = corrente.Id, ContaDestinoId = poupanca.Id,
        });

        await _pc.S<IDividaService>().SalvarAsync(new Divida
        {
            Sentido = SentidoDivida.EuDevo, Descricao = "Empréstimo", ContaId = corrente.Id, ValorEmprestado = 1000m,
            Data = D(2026, 1, 5), Parcelas = 5, ValorParcela = 220m, PrimeiroVencimento = D(2026, 2, 5),
        });

        return (corrente, poupanca);
    }

    private async Task ConectarAsync()
    {
        _pc.Chave = await _pc.Sync.CriarAsync(Pasta, Senha, "PC", "Windows");
        _celular.Chave = await _celular.Sync.EntrarAsync(Pasta, Senha, "Celular", "Android");
    }

    private static async Task<Transacao> TransacaoAsync(Aparelho aparelho, string descricao)
    {
        await using var db = aparelho.Db();
        return await db.Transacoes.AsNoTracking().Include(t => t.Categoria).SingleAsync(t => t.Descricao == descricao);
    }

    [Fact]
    public async Task QuemEntraRecebeTodosOsDadosEOsSaldosBatem()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));

        var saldosPc = (await _pc.S<IContaService>().ListarComSaldoAsync()).Select(c => (c.Conta.Nome, c.Saldo, c.SaldoPrevisto)).Order();
        var saldosCelular = (await _celular.S<IContaService>().ListarComSaldoAsync()).Select(c => (c.Conta.Nome, c.Saldo, c.SaldoPrevisto)).Order();
        Assert.Equal(saldosPc, saldosCelular);

        Assert.True(await _celular.Sync.AtivaAsync());
        var aparelhos = await _celular.Sync.ListarAparelhosAsync(Pasta);
        Assert.Equal(["Celular", "PC"], aparelhos.Select(a => a.Nome));
        Assert.True(aparelhos[0].EsteAparelho);

        // Nada mudou: a sincronização não envia nem recebe nada.
        Assert.Equal(ResultadoSincronizacao.Vazio, await SincronizarAsync(_celular));
        Assert.Equal(ResultadoSincronizacao.Vazio, await SincronizarAsync(_pc));
    }

    [Fact]
    public async Task AlteracoesDosDoisLadosSeJuntam()
    {
        var (corrente, _) = await DadosIniciaisAsync();
        await ConectarAsync();

        // PC lança um gasto e confirma "Compras do mês" como pendente; celular lança outro e muda a categoria.
        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 20), Descricao = "Farmácia", Valor = 45m, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id,
        });
        var compras = await TransacaoAsync(_pc, "Compras do mês");
        await _pc.S<ITransacaoService>().AlterarSituacaoAsync(compras.Id, SituacaoTransacao.Pendente);

        var contaCelular = (await _celular.S<IContaService>().ListarAsync()).Single(c => c.Nome == "Corrente");
        await _celular.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 21), Descricao = "Almoço", Valor = 32.9m, Tipo = TipoTransacao.Despesa, ContaId = contaCelular.Id,
        });
        await using (var db = _celular.Db())
        {
            var lazer = await db.Categorias.SingleAsync(c => c.Nome == "Lazer");
            var t = await db.Transacoes.SingleAsync(t => t.Descricao == "Compras do mês");
            t.CategoriaId = lazer.Id;
            t.SubcategoriaId = null;
            await db.SaveChangesAsync();
        }

        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        var resultado = await TransacaoAsync(_celular, "Compras do mês");
        Assert.Equal((SituacaoTransacao.Pendente, "Lazer"), (resultado.Situacao, resultado.Categoria!.Nome));
        Assert.NotNull(await TransacaoAsync(_celular, "Farmácia"));
        Assert.NotNull(await TransacaoAsync(_pc, "Almoço"));
    }

    [Fact]
    public async Task MesmoCampoAlteradoNosDoisLadosVenceOMaisRecente()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        async Task RenomearAsync(Aparelho aparelho, string nome)
        {
            await using var db = aparelho.Db();
            var t = await db.Transacoes.SingleAsync(t => t.Descricao.StartsWith("Compras"));
            t.Descricao = nome;
            await db.SaveChangesAsync();
        }

        await RenomearAsync(_pc, "Compras (PC)");
        await Task.Delay(20);
        await RenomearAsync(_celular, "Compras (celular)");

        await SincronizarAsync(_pc);
        var celular = await SincronizarAsync(_celular);
        await SincronizarAsync(_pc);

        Assert.Equal(1, celular.Conflitos);
        Assert.NotNull(await TransacaoAsync(_pc, "Compras (celular)"));
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
    }

    [Fact]
    public async Task ExclusoesChegamAoOutroAparelho()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        // Exclui uma transação no celular e uma categoria no PC (as transações dela ficam sem categoria, em cascata).
        var compras = await TransacaoAsync(_celular, "Compras do mês");
        await _celular.S<ITransacaoService>().ExcluirAsync(compras.Id);

        var mercado = (await _pc.S<ICategoriaService>().ListarAsync()).Single(c => c.Nome == "Mercado");
        await _pc.S<ICategoriaService>().ExcluirAsync(mercado.Id);

        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        await using var db = _pc.Db();
        Assert.False(await db.Transacoes.AnyAsync(t => t.Descricao == "Compras do mês"));
        Assert.False(await db.Categorias.AnyAsync(c => c.Nome == "Mercado"));
    }

    [Fact]
    public async Task EditarComoATelaFazNaoMudaOUidNemDuplica()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        // A tela monta um objeto novo com o mesmo Id (e, por isso, com outro Uid) e manda salvar.
        var original = await TransacaoAsync(_pc, "Compras do mês");
        var editada = new Transacao
        {
            Id = original.Id, Data = original.Data, Descricao = "Compras do mês (editada)", Valor = 360m, Tipo = original.Tipo,
            ContaId = original.ContaId, CategoriaId = original.CategoriaId, SubcategoriaId = original.SubcategoriaId,
        };
        Assert.NotEqual(original.Uid, editada.Uid);
        await _pc.S<ITransacaoService>().SalvarAsync(editada);

        Assert.Equal(original.Uid, (await TransacaoAsync(_pc, "Compras do mês (editada)")).Uid);
        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        await using var db = _celular.Db();
        Assert.Equal(1, await db.Transacoes.CountAsync(t => t.Descricao.StartsWith("Compras do mês")));
    }

    [Fact]
    public async Task UidRegravadoNaVersaoAnteriorSeCorrigeSozinho()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        // Como acontecia na 1.6.0: a edição regravava o Uid (sem que a exclusão do antigo fosse anotada).
        await using (var db = _pc.Db())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"SyncEstado\" SET \"Valor\" = '0' WHERE \"Chave\" = 'Capturar'");
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"Transacoes\" SET \"Uid\" = lower(hex(randomblob(16))), \"Descricao\" = 'Compras do mês (editada)' WHERE \"Descricao\" = 'Compras do mês'");
            await db.Database.ExecuteSqlRawAsync("UPDATE \"SyncEstado\" SET \"Valor\" = '1' WHERE \"Chave\" = 'Capturar'");
        }

        await SincronizarTodosAsync();
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));

        // Um aparelho que entra depois também recebe um registro só.
        await using var tablet = await NovoAparelhoAsync("tablet");
        await tablet.Sync.EntrarAsync(Pasta, Senha, "Tablet", "Android");
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(tablet));
        await using var dbTablet = tablet.Db();
        Assert.Equal(1, await dbTablet.Transacoes.CountAsync(t => t.Descricao.StartsWith("Compras do mês")));
    }

    [Fact]
    public async Task ContaExcluidaNumLadoMasUsadaNoOutroVolta()
    {
        await DadosIniciaisAsync();
        await _pc.S<IContaService>().SalvarAsync(new Conta { Nome = "Reserva" });
        await ConectarAsync();

        // O PC exclui a conta (vazia lá) enquanto o celular lança nela.
        var reservaPc = (await _pc.S<IContaService>().ListarAsync()).Single(c => c.Nome == "Reserva");
        await _pc.S<IContaService>().ExcluirAsync(reservaPc.Id);
        var reservaCelular = (await _celular.S<IContaService>().ListarAsync()).Single(c => c.Nome == "Reserva");
        await _celular.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 23), Descricao = "Depósito", Valor = 300m, Tipo = TipoTransacao.Receita, ContaId = reservaCelular.Id,
        });

        await SincronizarTodosAsync();
        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        await using var db = _pc.Db();
        var deposito = await db.Transacoes.Include(t => t.Conta).SingleAsync(t => t.Descricao == "Depósito");
        Assert.Equal("Reserva", deposito.Conta!.Nome);
    }

    [Fact]
    public async Task CategoriaCriadaNosDoisLadosViraUmaSo()
    {
        await DadosIniciaisAsync();
        await ConectarAsync();

        await _pc.S<ICategoriaService>().SalvarAsync(new Categoria { Nome = "Pets", Tipo = TipoTransacao.Despesa, Cor = "#111111" });
        await _celular.S<ICategoriaService>().SalvarAsync(new Categoria { Nome = "Pets", Tipo = TipoTransacao.Despesa, Cor = "#222222" });
        await SincronizarTodosAsync();

        // Um gasto do celular na "Pets" dele aparece no PC na "Pets" do PC.
        var petsCelular = (await _celular.S<ICategoriaService>().ListarAsync()).Single(c => c.Nome == "Pets");
        var contaCelular = (await _celular.S<IContaService>().ListarAsync()).Single(c => c.Nome == "Corrente");
        await _celular.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 22), Descricao = "Ração", Valor = 120m, Tipo = TipoTransacao.Despesa,
            ContaId = contaCelular.Id, CategoriaId = petsCelular.Id,
        });
        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        await using var db = _pc.Db();
        Assert.Equal(1, await db.Categorias.CountAsync(c => c.Nome == "Pets"));
        Assert.Equal("Pets", (await TransacaoAsync(_pc, "Ração")).Categoria!.Nome);
    }

    [Fact]
    public async Task RecorrenciaGeradaNosDoisAparelhosNaoDuplica()
    {
        var (corrente, _) = await DadosIniciaisAsync();
        await _pc.S<IRecorrenciaService>().SalvarAsync(new Recorrencia
        {
            Descricao = "Aluguel", Valor = 1500m, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id, DataInicio = D(2026, 1, 5),
        });
        await ConectarAsync();

        // Dois meses depois, cada aparelho gera os aluguéis novos antes de sincronizar.
        _relogio.Definir(new DateTime(2026, 3, 15, 12, 0, 0));
        Assert.True(await _pc.S<IRecorrenciaService>().GerarAsync() > 0);
        Assert.True(await _celular.S<IRecorrenciaService>().GerarAsync() > 0);
        await SincronizarTodosAsync();

        foreach (var aparelho in new[] { _pc, _celular })
        {
            await using var db = aparelho.Db();
            var numeros = await db.Transacoes.Where(t => t.Descricao == "Aluguel").Select(t => t.RecorrenciaNumero).ToListAsync();
            Assert.Equal(numeros.Distinct().Count(), numeros.Count);
            Assert.Equal(4, numeros.Count); // janeiro a abril
        }

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
    }

    [Fact]
    public async Task SenhaErradaNaoEntraEArquivosFicamCriptografados()
    {
        await DadosIniciaisAsync();
        _pc.Chave = await _pc.Sync.CriarAsync(Pasta, Senha, "PC", "Windows");

        var erro = await Assert.ThrowsAsync<RegraNegocioException>(() => _celular.Sync.EntrarAsync(Pasta, "outra-senha", "Celular", "Android"));
        Assert.Contains("Senha incorreta", erro.Message);
        Assert.False(await _celular.Sync.AtivaAsync());

        var arquivos = Directory.GetFiles(Path.Combine(PastaNuvem, ArmazenamentoPasta.NomeSubpasta), "*.cfs", SearchOption.AllDirectories);
        Assert.NotEmpty(arquivos);
        foreach (var arquivo in arquivos)
        {
            var bytes = await File.ReadAllBytesAsync(arquivo);
            Assert.Equal("CFS1"u8.ToArray(), bytes[..4]);
            Assert.DoesNotContain("Compras", System.Text.Encoding.UTF8.GetString(bytes));
        }

        await Assert.ThrowsAsync<RegraNegocioException>(() => _pc.Sync.CriarAsync(Pasta, Senha, "PC", "Windows"));
    }

    [Fact]
    public async Task DesativadaNaoRegistraAlteracoes()
    {
        var (corrente, _) = await DadosIniciaisAsync();
        await ConectarAsync();
        await _pc.Sync.DesativarAsync();

        Assert.False(await _pc.Sync.AtivaAsync());
        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 25), Descricao = "Sem sincronizar", Valor = 10m, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id,
        });
        await Assert.ThrowsAsync<RegraNegocioException>(() => _pc.Sync.SincronizarAsync(Pasta, _pc.Chave));

        await SincronizarAsync(_celular);
        await using var db = _celular.Db();
        Assert.False(await db.Transacoes.AnyAsync(t => t.Descricao == "Sem sincronizar"));
    }

    /// <summary>Listagem que esconde alguns arquivos (como o Drive do celular, que às vezes ainda não mostrou tudo).</summary>
    private sealed class ListagemIncompleta(IArmazenamentoSync real, Func<string, bool> esconder) : IArmazenamentoSync
    {
        public async Task<IReadOnlyList<ArquivoSync>> ListarAsync() => (await real.ListarAsync()).Where(a => !esconder(a.Caminho)).ToList();
        public Task<byte[]?> LerAsync(string caminho) => real.LerAsync(caminho);
        public Task GravarAsync(string caminho, byte[] conteudo, bool substituir) => real.GravarAsync(caminho, conteudo, substituir);
        public Task ExcluirAsync(string caminho) => real.ExcluirAsync(caminho);
    }

    [Fact]
    public async Task ListagemIncompletaNaoPerdeNemSobrescreveArquivos()
    {
        var (corrente, _) = await DadosIniciaisAsync();
        await ConectarAsync();
        for (var i = 1; i <= 3; i++)
        {
            await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
            {
                Data = D(2026, 1, 20 + i), Descricao = $"Lote {i}", Valor = i, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id,
            });
            await SincronizarAsync(_pc);
        }

        var pc = (await Pasta.ListarAsync()).Single(a => a.Caminho.EndsWith("00000004.cfs")).Caminho.Split('/')[1];

        // O celular não vê o 3º arquivo do PC: aplica só o que vem antes dele, e o resto espera.
        await _celular.Sync.SincronizarAsync(new ListagemIncompleta(Pasta, c => c.EndsWith("00000003.cfs")), _celular.Chave);
        await TransacaoAsync(_celular, "Lote 1");
        await using (var db = _celular.Db())
            Assert.False(await db.Transacoes.AnyAsync(t => t.Descricao == "Lote 2" || t.Descricao == "Lote 3"));

        await SincronizarAsync(_celular);
        await TransacaoAsync(_celular, "Lote 2");
        await TransacaoAsync(_celular, "Lote 3");

        // O celular não vê os próprios arquivos: mesmo assim grava o próximo número, sem colidir.
        await LancarNoCelularAsync("Celular 1", 1m);
        await SincronizarAsync(_celular);
        await LancarNoCelularAsync("Celular 2", 2m);
        await _celular.Sync.SincronizarAsync(new ListagemIncompleta(Pasta, c => c.EndsWith(".cfs") && !c.Contains(pc)), _celular.Chave);

        await SincronizarAsync(_pc);
        await TransacaoAsync(_pc, "Celular 1");
        await TransacaoAsync(_pc, "Celular 2");
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
    }

    [Fact]
    public async Task GravarAvisaParaASincronizacaoEnviarLogo()
    {
        var avisos = 0;
        void Contar() => Interlocked.Increment(ref avisos);
        AlteracoesLocais.Gravadas += Contar;
        try
        {
            await _pc.S<IContaService>().SalvarAsync(new Conta { Nome = "Aviso", SaldoInicial = 1m });
            Assert.True(avisos > 0);
        }
        finally
        {
            AlteracoesLocais.Gravadas -= Contar;
        }
    }

    private async Task LancarNoCelularAsync(string descricao, decimal valor)
    {
        var conta = (await _celular.S<IContaService>().ListarAsync()).Single(c => c.Nome == "Corrente");
        await _celular.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 21), Descricao = descricao, Valor = valor, Tipo = TipoTransacao.Despesa, ContaId = conta.Id,
        });
    }

    [Fact]
    public async Task PelaContaDoGoogleFuncionaIgualAPasta()
    {
        _drive = new DriveFalso();
        var (corrente, _) = await DadosIniciaisAsync();
        await ConectarAsync();
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));

        await LancarNoCelularAsync("Lançado no celular", 33m);
        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 22), Descricao = "Lançado no PC", Valor = 12m, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id,
        });
        await SincronizarTodosAsync();

        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        Assert.Equal("Lançado no celular", (await TransacaoAsync(_pc, "Lançado no celular")).Descricao);
        Assert.Equal(["Celular", "PC"], (await _celular.Sync.ListarAparelhosAsync(Pasta)).Select(a => a.Nome));

        // Na conta do Google também vai tudo criptografado.
        foreach (var (nome, conteudo) in _drive.Arquivos.Where(a => a.Nome.EndsWith(".cfs")))
        {
            Assert.StartsWith("aparelhos/", nome);
            Assert.Equal("CFS1"u8.ToArray(), conteudo[..4]);
        }
    }

    [Fact]
    public async Task MigrarDaPastaParaAContaDoGoogleNaoPerdeNada()
    {
        var (corrente, _) = await DadosIniciaisAsync();
        await ConectarAsync(); // pela pasta
        await LancarNoCelularAsync("Antes de migrar", 50m);
        await SincronizarAsync(_celular);

        var pasta = Pasta;
        _drive = new DriveFalso();
        await _pc.Sync.MigrarAsync(pasta, Pasta, _pc.Chave);

        // Quem migra depois encontra a sincronização já lá (e só precisa passar a usar a conta).
        await Assert.ThrowsAsync<RegraNegocioException>(() => _celular.Sync.MigrarAsync(pasta, Pasta, _celular.Chave));
        await Assert.ThrowsAsync<RegraNegocioException>(() => _pc.Sync.MigrarAsync(pasta, new DriveFalso().Armazenamento(), [1, 2, 3]));

        await _pc.S<ITransacaoService>().SalvarAsync(new Transacao
        {
            Data = D(2026, 1, 22), Descricao = "Depois de migrar", Valor = 12m, Tipo = TipoTransacao.Despesa, ContaId = corrente.Id,
        });
        await LancarNoCelularAsync("Celular depois de migrar", 7m);
        await SincronizarTodosAsync();
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(_celular));
        await TransacaoAsync(_pc, "Antes de migrar");
        await TransacaoAsync(_pc, "Celular depois de migrar");

        // Um aparelho novo entra direto pela conta e recebe tudo.
        await using var tablet = await NovoAparelhoAsync("tablet");
        tablet.Chave = await tablet.Sync.EntrarAsync(Pasta, Senha, "Tablet", "Android");
        Assert.Equal(await RetratoAsync(_pc), await RetratoAsync(tablet));
        Assert.Equal(3, (await tablet.Sync.ListarAparelhosAsync(Pasta)).Count);
    }

    /// <summary>
    /// Banco real (CF_SYNC_BANCO = caminho de uma CÓPIA): migra, cria a sincronização e um aparelho vazio entra nela.
    /// Os dois precisam ficar com os mesmos registros e os mesmos saldos.
    /// </summary>
    [Fact]
    public async Task BancoRealChegaInteiroNoOutroAparelho()
    {
        if (Environment.GetEnvironmentVariable("CF_SYNC_BANCO") is not { Length: > 0 } origem || !File.Exists(origem)) return;

        await using var real = await NovoAparelhoAsync("real", origem);
        real.Chave = await real.Sync.CriarAsync(Pasta, Senha, "PC", "Windows");
        _celular.Chave = await _celular.Sync.EntrarAsync(Pasta, Senha, "Celular", "Android");

        Assert.Equal(await RetratoAsync(real), await RetratoAsync(_celular));
        await using (var a = real.Db())
        await using (var b = _celular.Db())
        {
            Assert.Equal(await a.Transacoes.CountAsync(), await b.Transacoes.CountAsync());
            Assert.Equal(await a.ItensImportacao.CountAsync(), await b.ItensImportacao.CountAsync());
            Assert.Equal(await a.Importacoes.CountAsync(), await b.Importacoes.CountAsync());
            Assert.Equal(await a.Recorrencias.CountAsync(), await b.Recorrencias.CountAsync());
            Assert.Equal(await a.Regras.CountAsync(), await b.Regras.CountAsync());
        }

        var saldos = (await real.S<IContaService>().ListarComSaldoAsync()).Select(c => (c.Conta.Uid, c.Saldo, c.SaldoPrevisto)).Order();
        var saldosCelular = (await _celular.S<IContaService>().ListarComSaldoAsync()).Select(c => (c.Conta.Uid, c.Saldo, c.SaldoPrevisto)).Order();
        Assert.Equal(saldos, saldosCelular);

        Assert.Equal(ResultadoSincronizacao.Vazio, await SincronizarAsync(real));
        Assert.Equal(ResultadoSincronizacao.Vazio, await SincronizarAsync(_celular));
    }

    private sealed class RelogioDeTeste(DateTime inicio) : TimeProvider
    {
        private DateTimeOffset _agora = new(DateTime.SpecifyKind(inicio, DateTimeKind.Utc));
        public override DateTimeOffset GetUtcNow() => _agora;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Definir(DateTime data) => _agora = new DateTimeOffset(DateTime.SpecifyKind(data, DateTimeKind.Utc));
    }
}
