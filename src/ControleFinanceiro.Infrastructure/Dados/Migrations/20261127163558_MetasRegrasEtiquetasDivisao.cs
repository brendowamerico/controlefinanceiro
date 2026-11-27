using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class MetasRegrasEtiquetasDivisao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Etiquetas",
                table: "Transacoes",
                type: "TEXT",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TransacaoPrincipalId",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DataAntesDaConciliacao",
                table: "ItensImportacao",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermoAprendido",
                table: "ItensImportacao",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TermoAprendidoCategoriaId",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TermoAprendidoSubcategoriaId",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ValorAntesDaConciliacao",
                table: "ItensImportacao",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Metas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ValorAlvo = table.Column<decimal>(type: "TEXT", nullable: false),
                    DataAlvo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ContaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ValorGuardado = table.Column<decimal>(type: "TEXT", nullable: false),
                    Cor = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                    Observacao = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Metas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Metas_Contas_ContaId",
                        column: x => x.ContaId,
                        principalTable: "Contas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Regras",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Texto = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: true),
                    CategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    SubcategoriaId = table.Column<int>(type: "INTEGER", nullable: true),
                    NovaDescricao = table.Column<string>(type: "TEXT", maxLength: 250, nullable: true),
                    Ativa = table.Column<bool>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Regras", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Regras_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Regras_Subcategorias_SubcategoriaId",
                        column: x => x.SubcategoriaId,
                        principalTable: "Subcategorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_TransacaoPrincipalId",
                table: "Transacoes",
                column: "TransacaoPrincipalId");

            migrationBuilder.CreateIndex(
                name: "IX_Metas_ContaId",
                table: "Metas",
                column: "ContaId");

            migrationBuilder.CreateIndex(
                name: "IX_Regras_CategoriaId",
                table: "Regras",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Regras_SubcategoriaId",
                table: "Regras",
                column: "SubcategoriaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Transacoes_Transacoes_TransacaoPrincipalId",
                table: "Transacoes",
                column: "TransacaoPrincipalId",
                principalTable: "Transacoes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transacoes_Transacoes_TransacaoPrincipalId",
                table: "Transacoes");

            migrationBuilder.DropTable(
                name: "Metas");

            migrationBuilder.DropTable(
                name: "Regras");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_TransacaoPrincipalId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "Etiquetas",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "TransacaoPrincipalId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "DataAntesDaConciliacao",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "TermoAprendido",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "TermoAprendidoCategoriaId",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "TermoAprendidoSubcategoriaId",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "ValorAntesDaConciliacao",
                table: "ItensImportacao");
        }
    }
}
