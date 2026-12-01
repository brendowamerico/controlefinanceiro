using ControleFinanceiro.Core;
using ControleFinanceiro.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ControleFinanceiro.Infrastructure.Dados;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Conta> Contas => Set<Conta>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Subcategoria> Subcategorias => Set<Subcategoria>();
    public DbSet<CartaoCredito> Cartoes => Set<CartaoCredito>();
    public DbSet<Transacao> Transacoes => Set<Transacao>();
    public DbSet<Importacao> Importacoes => Set<Importacao>();
    public DbSet<ItemImportacao> ItensImportacao => Set<ItemImportacao>();
    public DbSet<Recorrencia> Recorrencias => Set<Recorrencia>();
    public DbSet<Orcamento> Orcamentos => Set<Orcamento>();
    public DbSet<Meta> Metas => Set<Meta>();
    public DbSet<Regra> Regras => Set<Regra>();
    public DbSet<Transferencia> Transferencias => Set<Transferencia>();
    public DbSet<Divida> Dividas => Set<Divida>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ProtegerUid();
        var gravadas = base.SaveChanges(acceptAllChangesOnSuccess);
        if (gravadas > 0) AlteracoesLocais.Avisar();
        return gravadas;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ProtegerUid();
        var gravadas = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (gravadas > 0) AlteracoesLocais.Avisar(); // a sincronização envia logo
        return gravadas;
    }

    /// <summary>
    /// O Uid de um registro nunca muda numa edição. As telas salvam montando um objeto novo com o mesmo Id
    /// (que nasce com outro Uid); marcado como alterado, o EF regravaria o Uid e a sincronização veria um registro novo.
    /// </summary>
    private void ProtegerUid()
    {
        foreach (var entrada in ChangeTracker.Entries<Entidade>().Where(e => e.State == EntityState.Modified))
            entrada.Property(e => e.Uid).IsModified = false;
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        // Identificador global de cada registro, usado pela sincronização entre aparelhos.
        foreach (var tipo in new[]
                 {
                     typeof(Conta), typeof(Categoria), typeof(Subcategoria), typeof(CartaoCredito), typeof(Transacao),
                     typeof(Importacao), typeof(ItemImportacao), typeof(Recorrencia), typeof(Orcamento), typeof(Meta),
                     typeof(Regra), typeof(Transferencia), typeof(Divida),
                 })
        {
            model.Entity(tipo).Property(nameof(Entidade.Uid)).HasMaxLength(32).IsRequired();
            model.Entity(tipo).HasIndex(nameof(Entidade.Uid)).IsUnique();
        }

        model.Entity<Divida>(e =>
        {
            e.Property(x => x.Descricao).HasMaxLength(150).IsRequired();
            e.Property(x => x.Pessoa).HasMaxLength(120);
            e.Property(x => x.Observacao).HasMaxLength(1000);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.TotalAPagar);
            e.Ignore(x => x.Juros);
            e.Ignore(x => x.EuDevo);
        });

        model.Entity<Transferencia>(e =>
        {
            e.Property(x => x.Descricao).HasMaxLength(200);
            e.Property(x => x.Observacao).HasMaxLength(1000);
            e.HasOne(x => x.ContaOrigem).WithMany().HasForeignKey(x => x.ContaOrigemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ContaDestino).WithMany().HasForeignKey(x => x.ContaDestinoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CartaoCredito).WithMany().HasForeignKey(x => x.CartaoCreditoId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Data);
            e.Ignore(x => x.EnvolveCartao);
            e.Ignore(x => x.EfeitoNoLimite);
        });

        model.Entity<Conta>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(100).IsRequired();
            e.Property(x => x.Banco).HasMaxLength(100);
            e.Property(x => x.Agencia).HasMaxLength(20);
            e.Property(x => x.Numero).HasMaxLength(30);
            e.Property(x => x.Cor).HasMaxLength(9);
        });

        model.Entity<Categoria>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(80).IsRequired();
            e.Property(x => x.Cor).HasMaxLength(9);
            e.Property(x => x.PalavrasChave).HasMaxLength(4000);
            e.HasIndex(x => new { x.Tipo, x.Nome }).IsUnique();
        });

        model.Entity<Subcategoria>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(80).IsRequired();
            e.Property(x => x.PalavrasChave).HasMaxLength(4000);
            e.HasOne(x => x.Categoria).WithMany(c => c.Subcategorias).HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CategoriaId, x.Nome }).IsUnique();
        });

        model.Entity<CartaoCredito>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(80).IsRequired();
            e.Property(x => x.Bandeira).HasMaxLength(40);
            e.Property(x => x.Final).HasMaxLength(4);
            e.Property(x => x.Cor).HasMaxLength(9);
            e.HasOne(x => x.ContaPagamento).WithMany().HasForeignKey(x => x.ContaPagamentoId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<Transacao>(e =>
        {
            e.Property(x => x.Descricao).HasMaxLength(250).IsRequired();
            e.Property(x => x.Documento).HasMaxLength(60);
            e.Property(x => x.Observacao).HasMaxLength(1000);
            e.Property(x => x.ChaveImportacao).HasMaxLength(64);
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Subcategoria).WithMany().HasForeignKey(x => x.SubcategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Conta).WithMany(c => c.Transacoes).HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CartaoCredito).WithMany(c => c.Transacoes).HasForeignKey(x => x.CartaoCreditoId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Data);
            e.HasIndex(x => new { x.ContaId, x.ChaveImportacao });
            e.HasIndex(x => new { x.CartaoCreditoId, x.MesFatura });
            e.Ignore(x => x.ValorComSinal);
            e.Ignore(x => x.ContaNoSaldo);
            e.Ignore(x => x.EhPagamentoFatura);
            e.Ignore(x => x.EhMovimentacaoInterna);
            e.Ignore(x => x.ContaComoReceitaOuDespesa);
            e.Ignore(x => x.EhRecorrente);
            e.Ignore(x => x.EhParteDeDivisao);
            e.Ignore(x => x.TemPartes);
            e.Ignore(x => x.EhDividida);
            e.Ignore(x => x.ListaEtiquetas);
            e.Property(x => x.Etiquetas).HasMaxLength(250);
            e.HasOne<Transacao>().WithMany().HasForeignKey(x => x.TransacaoPrincipalId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Recorrencia>().WithMany().HasForeignKey(x => x.RecorrenciaId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.RecorrenciaId, x.RecorrenciaNumero });
            e.HasIndex(x => x.ItemImportacaoOrigemId);
            e.Ignore(x => x.EhTransferencia);
            e.Ignore(x => x.EhDivida);
            e.HasOne<Divida>().WithMany().HasForeignKey(x => x.DividaId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.DividaId);
            e.HasOne<Transferencia>().WithMany().HasForeignKey(x => x.TransferenciaId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Recorrencia>(e =>
        {
            e.Property(x => x.Descricao).HasMaxLength(250).IsRequired();
            e.Property(x => x.Observacao).HasMaxLength(1000);
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Subcategoria).WithMany().HasForeignKey(x => x.SubcategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CartaoCredito).WithMany().HasForeignKey(x => x.CartaoCreditoId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.ProximaData);
            e.Ignore(x => x.ValorMensal);
            e.Ignore(x => x.ValorComSinal);
        });

        model.Entity<Orcamento>(e =>
        {
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Subcategoria).WithMany().HasForeignKey(x => x.SubcategoriaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CategoriaId, x.SubcategoriaId });
            e.Ignore(x => x.Nome);
        });

        model.Entity<Meta>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(100).IsRequired();
            e.Property(x => x.Cor).HasMaxLength(9);
            e.Property(x => x.Observacao).HasMaxLength(1000);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<Regra>(e =>
        {
            e.Property(x => x.Texto).HasMaxLength(120).IsRequired();
            e.Property(x => x.NovaDescricao).HasMaxLength(250);
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Subcategoria).WithMany().HasForeignKey(x => x.SubcategoriaId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<Importacao>(e =>
        {
            e.Property(x => x.NomeArquivo).HasMaxLength(260);
            e.Property(x => x.Banco).HasMaxLength(120);
            e.Property(x => x.Agencia).HasMaxLength(20);
            e.Property(x => x.NumeroConta).HasMaxLength(30);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CartaoCredito).WithMany().HasForeignKey(x => x.CartaoCreditoId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.EhFaturaCartao);
            e.Ignore(x => x.Destino);
            e.HasMany(x => x.Itens).WithOne(i => i.Importacao!).HasForeignKey(i => i.ImportacaoId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ItemImportacao>(e =>
        {
            e.Property(x => x.Descricao).HasMaxLength(250);
            e.Property(x => x.DescricaoOriginal).HasMaxLength(500);
            e.Property(x => x.Complemento).HasMaxLength(200);
            e.Property(x => x.Documento).HasMaxLength(60);
            e.Property(x => x.Chave).HasMaxLength(64);
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Subcategoria).WithMany().HasForeignKey(x => x.SubcategoriaId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.Tipo);
        });
    }
}

/// <summary>Usado apenas pelas ferramentas do EF (dotnet ef migrations).</summary>
public sealed class AppDbContextDesignFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=design.db").Options);
}
