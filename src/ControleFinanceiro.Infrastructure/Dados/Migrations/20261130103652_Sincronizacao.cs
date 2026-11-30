using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class Sincronizacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Transferencias",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Transacoes",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Subcategorias",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Regras",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Recorrencias",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Orcamentos",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Metas",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "ItensImportacao",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Importacoes",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Dividas",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Contas",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Categorias",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uid",
                table: "Cartoes",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            // Cada registro existente ganha o seu identificador global antes do índice único.
            foreach (var tabela in new[]
                     {
                         "Transferencias", "Transacoes", "Subcategorias", "Regras", "Recorrencias", "Orcamentos", "Metas",
                         "ItensImportacao", "Importacoes", "Dividas", "Contas", "Categorias", "Cartoes",
                     })
            {
                migrationBuilder.Sql($"UPDATE \"{tabela}\" SET \"Uid\" = lower(hex(randomblob(16))) WHERE \"Uid\" = '';");
            }

            // Controle da sincronização (fora do modelo do EF: usado só pelo motor de sincronização).
            migrationBuilder.Sql("""
                CREATE TABLE "SyncEstado" ("Chave" TEXT NOT NULL PRIMARY KEY, "Valor" TEXT NOT NULL);
                INSERT INTO "SyncEstado" ("Chave", "Valor") VALUES ('Capturar', '0');
                CREATE TABLE "SyncPendente" ("Tabela" TEXT NOT NULL, "Uid" TEXT NOT NULL, "Excluido" INTEGER NOT NULL, "AlteradoEm" TEXT NOT NULL, PRIMARY KEY ("Tabela", "Uid"));
                CREATE TABLE "SyncBase" ("Tabela" TEXT NOT NULL, "Uid" TEXT NOT NULL, "Dados" TEXT NOT NULL, "Tempos" TEXT NOT NULL, PRIMARY KEY ("Tabela", "Uid"));
                CREATE TABLE "SyncExcluido" ("Tabela" TEXT NOT NULL, "Uid" TEXT NOT NULL, "Em" TEXT NOT NULL, PRIMARY KEY ("Tabela", "Uid"));
                CREATE TABLE "SyncAlias" ("Tabela" TEXT NOT NULL, "UidRemoto" TEXT NOT NULL, "UidLocal" TEXT NOT NULL, PRIMARY KEY ("Tabela", "UidRemoto"));
                CREATE TABLE "SyncAdiada" ("Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, "Dados" TEXT NOT NULL);
                CREATE TABLE "SyncRefPendente" ("Tabela" TEXT NOT NULL, "Uid" TEXT NOT NULL, "Coluna" TEXT NOT NULL, "TabelaRef" TEXT NOT NULL, "UidRef" TEXT NOT NULL, PRIMARY KEY ("Tabela", "Uid", "Coluna"));
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Transferencias_Uid",
                table: "Transferencias",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_Uid",
                table: "Transacoes",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subcategorias_Uid",
                table: "Subcategorias",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Regras_Uid",
                table: "Regras",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_Uid",
                table: "Recorrencias",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_Uid",
                table: "Orcamentos",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Metas_Uid",
                table: "Metas",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItensImportacao_Uid",
                table: "ItensImportacao",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Importacoes_Uid",
                table: "Importacoes",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Dividas_Uid",
                table: "Dividas",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contas_Uid",
                table: "Contas",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Categorias_Uid",
                table: "Categorias",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cartoes_Uid",
                table: "Cartoes",
                column: "Uid",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS "SyncEstado";
                DROP TABLE IF EXISTS "SyncPendente";
                DROP TABLE IF EXISTS "SyncBase";
                DROP TABLE IF EXISTS "SyncExcluido";
                DROP TABLE IF EXISTS "SyncAlias";
                DROP TABLE IF EXISTS "SyncAdiada";
                DROP TABLE IF EXISTS "SyncRefPendente";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Transferencias_Uid",
                table: "Transferencias");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_Uid",
                table: "Transacoes");

            migrationBuilder.DropIndex(
                name: "IX_Subcategorias_Uid",
                table: "Subcategorias");

            migrationBuilder.DropIndex(
                name: "IX_Regras_Uid",
                table: "Regras");

            migrationBuilder.DropIndex(
                name: "IX_Recorrencias_Uid",
                table: "Recorrencias");

            migrationBuilder.DropIndex(
                name: "IX_Orcamentos_Uid",
                table: "Orcamentos");

            migrationBuilder.DropIndex(
                name: "IX_Metas_Uid",
                table: "Metas");

            migrationBuilder.DropIndex(
                name: "IX_ItensImportacao_Uid",
                table: "ItensImportacao");

            migrationBuilder.DropIndex(
                name: "IX_Importacoes_Uid",
                table: "Importacoes");

            migrationBuilder.DropIndex(
                name: "IX_Dividas_Uid",
                table: "Dividas");

            migrationBuilder.DropIndex(
                name: "IX_Contas_Uid",
                table: "Contas");

            migrationBuilder.DropIndex(
                name: "IX_Categorias_Uid",
                table: "Categorias");

            migrationBuilder.DropIndex(
                name: "IX_Cartoes_Uid",
                table: "Cartoes");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Transferencias");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Subcategorias");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Regras");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Recorrencias");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Orcamentos");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Metas");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Importacoes");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Dividas");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Contas");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Cartoes");
        }
    }
}
