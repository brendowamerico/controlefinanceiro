using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class EmprestimosEDividas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DividaId",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Dividas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Sentido = table.Column<int>(type: "INTEGER", nullable: false),
                    Descricao = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Pessoa = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    ContaId = table.Column<int>(type: "INTEGER", nullable: false),
                    ValorEmprestado = table.Column<decimal>(type: "TEXT", nullable: false),
                    Data = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RegistrarMovimentoInicial = table.Column<bool>(type: "INTEGER", nullable: false),
                    Parcelas = table.Column<int>(type: "INTEGER", nullable: false),
                    ValorParcela = table.Column<decimal>(type: "TEXT", nullable: false),
                    PrimeiroVencimento = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ParcelasPagasAntes = table.Column<int>(type: "INTEGER", nullable: false),
                    Observacao = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Dividas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Dividas_Contas_ContaId",
                        column: x => x.ContaId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_DividaId",
                table: "Transacoes",
                column: "DividaId");

            migrationBuilder.CreateIndex(
                name: "IX_Dividas_ContaId",
                table: "Dividas",
                column: "ContaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Transacoes_Dividas_DividaId",
                table: "Transacoes",
                column: "DividaId",
                principalTable: "Dividas",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transacoes_Dividas_DividaId",
                table: "Transacoes");

            migrationBuilder.DropTable(
                name: "Dividas");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_DividaId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "DividaId",
                table: "Transacoes");
        }
    }
}
