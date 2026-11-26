using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class Subcategorias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SubcategoriaId",
                table: "Transacoes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubcategoriaId",
                table: "ItensImportacao",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Subcategorias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CategoriaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    PalavrasChave = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subcategorias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Subcategorias_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transacoes_SubcategoriaId",
                table: "Transacoes",
                column: "SubcategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_ItensImportacao_SubcategoriaId",
                table: "ItensImportacao",
                column: "SubcategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Subcategorias_CategoriaId_Nome",
                table: "Subcategorias",
                columns: new[] { "CategoriaId", "Nome" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ItensImportacao_Subcategorias_SubcategoriaId",
                table: "ItensImportacao",
                column: "SubcategoriaId",
                principalTable: "Subcategorias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Transacoes_Subcategorias_SubcategoriaId",
                table: "Transacoes",
                column: "SubcategoriaId",
                principalTable: "Subcategorias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Bancos já existentes recebem as subcategorias iniciais nas categorias padrão de despesa (Tipo = 1).
            // Em bancos novos as categorias ainda não existem aqui; o InicializadorBanco as cria já com subcategorias.
            foreach (var (categoria, nome, palavras) in SubcategoriasIniciais)
            {
                migrationBuilder.Sql($"""
                    INSERT INTO "Subcategorias" ("CategoriaId", "Nome", "PalavrasChave", "CriadoEm")
                    SELECT "Id", '{nome}', '{palavras}', datetime('now', 'localtime')
                    FROM "Categorias" WHERE "Tipo" = 1 AND "Nome" = '{categoria}';
                    """);
            }
        }

        private static readonly (string Categoria, string Nome, string PalavrasChave)[] SubcategoriasIniciais =
        [
            ("Mercado", "Supermercado", "SUPERMERCADO; MERCADO; ATACADAO; ASSAI"),
            ("Mercado", "Padaria", "PANIFICADORA; PADARIA; PAES"),
            ("Mercado", "Açougue", "ACOUGUE"),
            ("Mercado", "Hortifruti", "HORTIFRUTI"),
            ("Restaurantes e Lanches", "Restaurantes", "RESTAURANTE; CHURRASC; ESPETINHO; JANTINHA"),
            ("Restaurantes e Lanches", "Lanches", "LANCHONETE; LANCHES; COXINHA; BURGER; PIZZA; SORVETERIA"),
            ("Restaurantes e Lanches", "Delivery", "IFOOD"),
            ("Transporte", "Combustível", "POSTO; AUTO POSTO; COMBUSTIVEL"),
            ("Transporte", "Aplicativos", "UBER"),
            ("Transporte", "Estacionamento e Pedágio", "ESTACIONAMENTO; PEDAGIO"),
            ("Moradia", "Aluguel", "ALUGUEL"),
            ("Moradia", "Condomínio", "CONDOMINIO"),
            ("Moradia", "Energia", "EQUATORIAL; ENERGIA"),
            ("Moradia", "Água", "SANEAMENTO"),
            ("Moradia", "Manutenção", "MATERIAIS DE CON; MATERIAL DE CONSTRUCAO"),
            ("Internet e Telefone", "Internet", "INTERNET"),
            ("Internet e Telefone", "Celular", "CLARO; VIVO; TIM CELULAR"),
            ("Saúde", "Farmácia", "DROGARIA; FARMACIA; DROGASIL"),
            ("Saúde", "Consultas e Exames", "HOSPITAL; CLINICA; LABORATORIO"),
        ];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ItensImportacao_Subcategorias_SubcategoriaId",
                table: "ItensImportacao");

            migrationBuilder.DropForeignKey(
                name: "FK_Transacoes_Subcategorias_SubcategoriaId",
                table: "Transacoes");

            migrationBuilder.DropTable(
                name: "Subcategorias");

            migrationBuilder.DropIndex(
                name: "IX_Transacoes_SubcategoriaId",
                table: "Transacoes");

            migrationBuilder.DropIndex(
                name: "IX_ItensImportacao_SubcategoriaId",
                table: "ItensImportacao");

            migrationBuilder.DropColumn(
                name: "SubcategoriaId",
                table: "Transacoes");

            migrationBuilder.DropColumn(
                name: "SubcategoriaId",
                table: "ItensImportacao");
        }
    }
}
