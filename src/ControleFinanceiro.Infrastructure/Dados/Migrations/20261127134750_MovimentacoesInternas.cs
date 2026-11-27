using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <inheritdoc />
    public partial class MovimentacoesInternas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MovimentacaoInterna",
                table: "Subcategorias",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MovimentacaoInterna",
                table: "Categorias",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // ---- Bancos já existentes: cria as categorias de investimento e reclassifica os lançamentos ----
            // Em um banco novo a tabela está vazia aqui (as categorias padrão são criadas depois, pelo InicializadorBanco),
            // por isso tudo abaixo só age quando já existem categorias.
            CriarCategoriaInterna(migrationBuilder, InicializadorBanco.NomeAplicacoes, tipo: 1, InicializadorBanco.PalavrasAplicacoes);
            CriarCategoriaInterna(migrationBuilder, InicializadorBanco.NomeResgates, tipo: 0, InicializadorBanco.PalavrasResgates);

            // A "Rendimentos" padrão sugeria resgates como receita; passa a reconhecer só a rentabilidade.
            migrationBuilder.Sql("""
                UPDATE "Categorias" SET "PalavrasChave" = 'RENDIMENTO; RENTAB'
                WHERE "Tipo" = 0 AND "Nome" = 'Rendimentos' AND "PalavrasChave" = 'RENDIMENTO; RESGATE; INVEST FACIL; RESG.AUTOM';
                """);

            // Aplicações e resgates já lançados (em qualquer categoria que não seja interna) vão para as novas categorias.
            Reclassificar(migrationBuilder, InicializadorBanco.NomeAplicacoes, tipo: 1, sinal: "< 0", "APLIC.INVEST%", "APLICACAO INVEST%");
            Reclassificar(migrationBuilder, InicializadorBanco.NomeResgates, tipo: 0, sinal: "> 0", "RESGATE INVEST%", "RESG.AUTOM.INVEST%");
        }

        private static void CriarCategoriaInterna(MigrationBuilder migrationBuilder, string nome, int tipo, string palavras)
        {
            migrationBuilder.Sql($"""
                INSERT INTO "Categorias" ("Nome", "Tipo", "Cor", "PalavrasChave", "Sistema", "MovimentacaoInterna", "CriadoEm")
                SELECT '{nome}', {tipo}, '{InicializadorBanco.CorInvestimentos}', '{palavras}', 0, 1, datetime('now', 'localtime')
                WHERE EXISTS (SELECT 1 FROM "Categorias")
                  AND NOT EXISTS (SELECT 1 FROM "Categorias" WHERE "Tipo" = {tipo} AND "Nome" = '{nome}');
                """);

            // Se já existia uma categoria com esse nome, ela passa a ser interna.
            migrationBuilder.Sql($"""
                UPDATE "Categorias" SET "MovimentacaoInterna" = 1 WHERE "Tipo" = {tipo} AND "Nome" = '{nome}';
                """);
        }

        private static void Reclassificar(MigrationBuilder migrationBuilder, string nome, int tipo, string sinal, params string[] descricoes)
        {
            var categoria = $"""(SELECT "Id" FROM "Categorias" WHERE "Tipo" = {tipo} AND "Nome" = '{nome}')""";
            const string semCategoriaInterna =
                """("CategoriaId" IS NULL OR "CategoriaId" NOT IN (SELECT "Id" FROM "Categorias" WHERE "MovimentacaoInterna" = 1))""";
            var descricao = string.Join(" OR ", descricoes.Select(d => $"\"Descricao\" LIKE '{d}'"));

            migrationBuilder.Sql($"""
                UPDATE "Transacoes" SET "CategoriaId" = {categoria}, "SubcategoriaId" = NULL
                WHERE {categoria} IS NOT NULL AND "Tipo" = {tipo} AND "PagamentoFaturaCartaoId" IS NULL
                  AND ({descricao}) AND {semCategoriaInterna};
                """);

            migrationBuilder.Sql($"""
                UPDATE "ItensImportacao" SET "CategoriaId" = {categoria}, "SubcategoriaId" = NULL
                WHERE {categoria} IS NOT NULL AND CAST("Valor" AS REAL) {sinal}
                  AND ({descricao}) AND {semCategoriaInterna};
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As categorias criadas e a reclassificação são mantidas; só as colunas são removidas.
            migrationBuilder.DropColumn(
                name: "MovimentacaoInterna",
                table: "Subcategorias");

            migrationBuilder.DropColumn(
                name: "MovimentacaoInterna",
                table: "Categorias");
        }
    }
}
