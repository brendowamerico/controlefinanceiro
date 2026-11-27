using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class LancamentosRecorrentes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RecorrenciaId",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecorrenciaNumero",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Recorrencias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Descricao = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    Valor = table.Column<decimal>(type: "TEXT", nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    CategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    SubcategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContaId = table.Column<int>(type: "INTEGER", nullable: true),
                    CartaoCreditoId = table.Column<int>(type: "INTEGER", nullable: true),
                    Frequencia = table.Column<int>(type: "INTEGER", nullable: false),
                    DataInicio = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    DataFim = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ValorVariavel = table.Column<bool>(type: "INTEGER", nullable: false),
                    Ativa = table.Column<bool>(type: "INTEGER", nullable: false),
                    Observacao = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    ProximaOcorrencia = table.Column<int>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recorrencias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Recorrencias_Cartoes_CartaoCreditoId",
                        column: x => x.CartaoCreditoId,
                        principalTable: "Cartoes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Recorrencias_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Recorrencias_Contas_ContaId",
                        column: x => x.ContaId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Recorrencias_Subcategorias_SubcategoriaId",
                        column: x => x.SubcategoriaId,
                        principalTable: "Subcategorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_RecorrenciaId_RecorrenciaNumero",
                table: "Transacoes",
                columns: new[] { "RecorrenciaId", "RecorrenciaNumero" });

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_CartaoCreditoId",
                table: "Recorrencias",
                column: "CartaoCreditoId");

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_CategoriaId",
                table: "Recorrencias",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_ContaId",
                table: "Recorrencias",
                column: "ContaId");

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_SubcategoriaId",
                table: "Recorrencias",
                column: "SubcategoriaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Transacoes_Recorrencias_RecorrenciaId",
                table: "Transacoes",
                column: "RecorrenciaId",
                principalTable: "Recorrencias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transacoes_Recorrencias_RecorrenciaId",
                table: "Transacoes");

            migrationBuilder.DropTable(
                name: "Recorrencias");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_RecorrenciaId_RecorrenciaNumero",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "RecorrenciaId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "RecorrenciaNumero",
                table: "Transacoes");
        }
    }
}
