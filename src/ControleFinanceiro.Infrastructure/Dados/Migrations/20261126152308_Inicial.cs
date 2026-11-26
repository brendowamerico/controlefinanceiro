using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Categorias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Cor = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                    PalavrasChave = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Sistema = table.Column<bool>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categorias", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Contas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Banco = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Agencia = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    Numero = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    SaldoInicial = table.Column<decimal>(type: "TEXT", nullable: false),
                    Cor = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                    Ativa = table.Column<bool>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Cartoes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Bandeira = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Limite = table.Column<decimal>(type: "TEXT", nullable: false),
                    DiaFechamento = table.Column<int>(type: "INTEGER", nullable: false),
                    DiaVencimento = table.Column<int>(type: "INTEGER", nullable: false),
                    ContaPagamentoId = table.Column<int>(type: "INTEGER", nullable: true),
                    Cor = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                    Ativo = table.Column<bool>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cartoes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Cartoes_Contas_ContaPagamentoId",
                        column: x => x.ContaPagamentoId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Importacoes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Formato = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    NomeArquivo = table.Column<string>(type: "TEXT", maxLength: 260, nullable: false),
                    ContaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Banco = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Agencia = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    NumeroConta = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    PeriodoInicio = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PeriodoFim = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SaldoAnterior = table.Column<decimal>(type: "TEXT", nullable: true),
                    SaldoFinal = table.Column<decimal>(type: "TEXT", nullable: true),
                    TotalCreditos = table.Column<decimal>(type: "TEXT", nullable: false),
                    TotalDebitos = table.Column<decimal>(type: "TEXT", nullable: false),
                    ConcluidaEm = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Importacoes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Importacoes_Contas_ContaId",
                        column: x => x.ContaId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Transacoes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Data = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Descricao = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    Valor = table.Column<decimal>(type: "TEXT", nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Situacao = table.Column<int>(type: "INTEGER", nullable: false),
                    CategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContaId = table.Column<int>(type: "INTEGER", nullable: true),
                    CartaoCreditoId = table.Column<int>(type: "INTEGER", nullable: true),
                    MesFatura = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Parcela = table.Column<int>(type: "INTEGER", nullable: true),
                    TotalParcelas = table.Column<int>(type: "INTEGER", nullable: true),
                    PagamentoFaturaCartaoId = table.Column<int>(type: "INTEGER", nullable: true),
                    PagamentoFaturaMes = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Documento = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                    Observacao = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    ChaveImportacao = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ImportacaoId = table.Column<int>(type: "INTEGER", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transacoes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Transacoes_Cartoes_CartaoCreditoId",
                        column: x => x.CartaoCreditoId,
                        principalTable: "Cartoes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Transacoes_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Transacoes_Contas_ContaId",
                        column: x => x.ContaId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ItensImportacao",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ImportacaoId = table.Column<int>(type: "INTEGER", nullable: false),
                    Ordem = table.Column<int>(type: "INTEGER", nullable: false),
                    Data = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Descricao = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    DescricaoOriginal = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Complemento = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Documento = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                    Valor = table.Column<decimal>(type: "TEXT", nullable: false),
                    SaldoApos = table.Column<decimal>(type: "TEXT", nullable: true),
                    Chave = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Duplicado = table.Column<bool>(type: "INTEGER", nullable: false),
                    TransacaoCorrespondenteId = table.Column<int>(type: "INTEGER", nullable: true),
                    TransacaoId = table.Column<int>(type: "INTEGER", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItensImportacao", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItensImportacao_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ItensImportacao_Importacoes_ImportacaoId",
                        column: x => x.ImportacaoId,
                        principalTable: "Importacoes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Cartoes_ContaPagamentoId",
                table: "Cartoes",
                column: "ContaPagamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Categorias_Tipo_Nome",
                table: "Categorias",
                columns: new[] { "Tipo", "Nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Importacoes_ContaId",
                table: "Importacoes",
                column: "ContaId");

            migrationBuilder.CreateIndex(
                name: "IX_ItensImportacao_CategoriaId",
                table: "ItensImportacao",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_ItensImportacao_ImportacaoId",
                table: "ItensImportacao",
                column: "ImportacaoId");

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_CartaoCreditoId_MesFatura",
                table: "Transacoes",
                columns: new[] { "CartaoCreditoId", "MesFatura" });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_CategoriaId",
                table: "Transacoes",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_ContaId_ChaveImportacao",
                table: "Transacoes",
                columns: new[] { "ContaId", "ChaveImportacao" });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_Data",
                table: "Transacoes",
                column: "Data");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItensImportacao");

            migrationBuilder.DropTable(
                name: "Transacoes");

            migrationBuilder.DropTable(
                name: "Importacoes");

            migrationBuilder.DropTable(
                name: "Cartoes");

            migrationBuilder.DropTable(
                name: "Categorias");

            migrationBuilder.DropTable(
                name: "Contas");
        }
    }
}
