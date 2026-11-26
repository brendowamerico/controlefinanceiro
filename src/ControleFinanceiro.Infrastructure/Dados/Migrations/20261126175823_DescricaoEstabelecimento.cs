using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Infrastructure.Dados.Migrations
{
    /// <summary>
    /// A descrição dos lançamentos importados passou a ser apenas o estabelecimento/favorecido
    /// ("MP*RIBEIROSHAMBU" em vez de "COMPRA CARTAO VISA - MP*RIBEIROSHAMBU").
    /// Atualiza somente as descrições ainda no formato automático "Histórico - Complemento";
    /// descrições editadas pelo usuário e lançamentos manuais conciliados não são alterados.
    /// </summary>
    public partial class DescricaoEstabelecimento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Transações geradas por importação (não as manuais conciliadas, que têm descrição do usuário).
            migrationBuilder.Sql("""
                UPDATE "Transacoes"
                SET "Descricao" = (
                    SELECT i."Complemento" FROM "ItensImportacao" i
                    WHERE i."TransacaoId" = "Transacoes"."Id")
                WHERE "ImportacaoId" IS NOT NULL
                  AND EXISTS (
                    SELECT 1 FROM "ItensImportacao" i
                    WHERE i."TransacaoId" = "Transacoes"."Id"
                      AND (i."TransacaoCorrespondenteId" IS NULL OR i."TransacaoCorrespondenteId" <> "Transacoes"."Id")
                      AND i."Complemento" IS NOT NULL AND trim(i."Complemento") <> ''
                      AND length("Transacoes"."Descricao") > length(i."Complemento") + 3
                      AND substr("Transacoes"."Descricao", -(length(i."Complemento") + 3)) = ' - ' || i."Complemento");
                """);

            migrationBuilder.Sql("""
                UPDATE "ItensImportacao"
                SET "Descricao" = "Complemento"
                WHERE "Complemento" IS NOT NULL AND trim("Complemento") <> ''
                  AND length("Descricao") > length("Complemento") + 3
                  AND substr("Descricao", -(length("Complemento") + 3)) = ' - ' || "Complemento";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Atualização de dados sem volta: o formato antigo não é restaurado.
        }
    }
}
