using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeLoyalty.Infrastructure.data.migrations
{
    // Normalizes legacy Estonian drink names and types
    // without removing existing records or purchase history.
    public partial class NormalizeDrinkCatalog : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Deactivates an identical newer seeded Tea record
            // when the original legacy Tee record still exists.
            migrationBuilder.Sql(
                """
                UPDATE DRINKS AS candidate
                SET drinkName = 'Tea (duplicate #' || candidate.drinkID || ')',
                    isActive = 0
                WHERE candidate.drinkName = 'Tea'
                  AND candidate.drinkType = 'Tea'
                  AND candidate.drinkPrice = 2.80
                  AND candidate.drinkImageLink = 'assets/images/drinks/tea.png'
                  AND EXISTS (
                      SELECT 1
                      FROM DRINKS AS original
                      WHERE original.drinkName = 'Tee'
                        AND original.drinkType = 'Tee'
                        AND original.drinkID < candidate.drinkID
                        AND original.drinkPrice = candidate.drinkPrice
                        AND original.drinkImageLink = candidate.drinkImageLink
                  );
                """);

            // Renames legacy Tea records while avoiding name conflicts.
            migrationBuilder.Sql(
                """
                UPDATE DRINKS AS original
                SET drinkName = CASE
                    WHEN EXISTS (
                        SELECT 1
                        FROM DRINKS AS existing
                        WHERE existing.drinkID <> original.drinkID
                          AND existing.drinkName = 'Tea' COLLATE NOCASE
                    )
                    THEN 'Tea (legacy #' || original.drinkID || ')'
                    ELSE 'Tea'
                END
                WHERE original.drinkName = 'Tee'
                  AND original.drinkType = 'Tee';
                """);

            // Normalizes legacy coffee and tea categories.
            migrationBuilder.Sql(
                """
                UPDATE DRINKS
                SET drinkType = 'Coffee'
                WHERE drinkType = 'Kohv';

                UPDATE DRINKS
                SET drinkType = 'Tea'
                WHERE drinkType = 'Tee';
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Original values cannot be reliably reconstructed
            // after data normalization.
            throw new System.NotSupportedException(
                "Drink catalog normalization cannot be automatically reversed.");
        }
    }
}