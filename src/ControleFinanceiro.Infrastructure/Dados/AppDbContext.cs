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

    protected override void OnModelCreating(ModelBuilder model)
    {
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
            e.HasOne<Recorrencia>().WithMany().HasForeignKey(x => x.RecorrenciaId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.RecorrenciaId, x.RecorrenciaNumero });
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

        model.Entity<Importacao>(e =>
        {
            e.Property(x => x.NomeArquivo).HasMaxLength(260);
            e.Property(x => x.Banco).HasMaxLength(120);
            e.Property(x => x.Agencia).HasMaxLength(20);
            e.Property(x => x.NumeroConta).HasMaxLength(30);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Cascade);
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
