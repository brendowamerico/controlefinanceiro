using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class ImportacaoFaturaCartao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ItemImportacaoOrigemId",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "MesFaturaAntesDaConciliacao",
                table: "ItensImportacao",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PagamentoFatura",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Parcela",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SituacaoAntesDaConciliacao",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TotalParcelas",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ContaId",
                table: "Importacoes",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AddColumn<int>(
                name: "CartaoCreditoId",
                table: "Importacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "MesFatura",
                table: "Importacoes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalFatura",
                table: "Importacoes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Final",
                table: "Cartoes",
                type: "TEXT",
                maxLength: 4,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_ItemImportacaoOrigemId",
                table: "Transacoes",
                column: "ItemImportacaoOrigemId");

            migrationBuilder.CreateIndex(
                name: "IX_Importacoes_CartaoCreditoId",
                table: "Importacoes",
                column: "CartaoCreditoId");

            migrationBuilder.AddForeignKey(
                name: "FK_Importacoes_Cartoes_CartaoCreditoId",
                table: "Importacoes",
                column: "CartaoCreditoId",
                principalTable: "Cartoes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Importacoes_Cartoes_CartaoCreditoId",
                table: "Importacoes");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_ItemImportacaoOrigemId",
                table: "Transacoes");

            migrationBuilder.DropIndex(
                name: "IX_Importacoes_CartaoCreditoId",
                table: "Importacoes");

            migrationBuilder.DropColumn(
                name: "ItemImportacaoOrigemId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "MesFaturaAntesDaConciliacao",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "PagamentoFatura",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "Parcela",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "SituacaoAntesDaConciliacao",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "TotalParcelas",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "CartaoCreditoId",
                table: "Importacoes");

            migrationBuilder.DropColumn(
                name: "MesFatura",
                table: "Importacoes");

            migrationBuilder.DropColumn(
                name: "TotalFatura",
                table: "Importacoes");

            migrationBuilder.DropColumn(
                name: "Final",
                table: "Cartoes");

            migrationBuilder.AlterColumn<int>(
                name: "ContaId",
                table: "Importacoes",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);
        }
    }
}
