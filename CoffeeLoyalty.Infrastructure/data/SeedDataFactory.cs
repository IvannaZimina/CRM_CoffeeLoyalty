using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Validation;

namespace CoffeeLoyalty.Infrastructure.Data;

// Populates the SQLite database with reference and demonstration data
// using EF Core entities and DbSet operations.
public sealed class SeedDataFactory
{
    // ==========================================
    // MAIN SEED METHOD (Database population)
    // ==========================================

    // Adds missing reference data and optionally demonstration records.
    // DatabaseInitializer manages the transaction for the full operation.
    internal void Seed(
        CoffeeLoyaltyDbContext context,
        bool includeDemonstrationData)
    {
        ArgumentNullException.ThrowIfNull(context);

        SeedReferenceData(context);

        if (includeDemonstrationData)
        {
            SeedDemonstrationData(context);
        }
    }

    // ==========================================
    // REFERENCE DATA (Categories, drinks, and employees)
    // ==========================================

    // Adds missing reference records without overwriting existing data.
    private static void SeedReferenceData(
        CoffeeLoyaltyDbContext context)
    {
        // Seeds loyalty categories.
        foreach (string name in new[] { "Basic", "Silver", "Gold" })
        {
            // Any() checks whether a matching record already exists.
            if (!context.Categories.Any(x => x.CategoryName == name))
            {
                context.Categories.Add(new CustomerCategory(name));
            }
        }

        // Defines the original drink menu.
        // Defines the original drink menu.
        Drink[] drinks =
        [
            new("Cappuccino", 3.80m, "Coffee",
                drinkImageLink: "assets/images/drinks/cappuccino.png"),

            new("Latte", 4.20m, "Coffee",
                drinkImageLink: "assets/images/drinks/latte.png"),

            new("Americano", 3.00m, "Coffee",
                drinkImageLink: "assets/images/drinks/americano.png"),

            new("Tea", 2.80m, "Tea",
                drinkImageLink: "assets/images/drinks/tea.png"),

            new("Mocha", 4.50m, "Coffee",
                drinkImageLink: "assets/images/drinks/mocha.png")
        ];

        // Adds only drinks that are not already stored in the database.
        foreach (Drink drink in drinks)
        {
            if (!context.Drinks.Any(x => x.DrinkName == drink.DrinkName))
            {
                context.Drinks.Add(drink);
            }
        }

        // Creates default educational employee accounts.
        SeedEmployee(
            context,
            "manager",
            UserRole.Manager,
            "ChangeMe!Manager123");

        SeedEmployee(
            context,
            "cashier",
            UserRole.Cashier,
            "ChangeMe!Cashier123");

        // Persists reference records and obtains generated identifiers.
        context.SaveChanges();
    }

    // ==========================================
    // DEMONSTRATION DATA (Customers, cards, and purchases)
    // ==========================================

    // Populates a new empty database with the original demonstration records.
    private static void SeedDemonstrationData(
        CoffeeLoyaltyDbContext context)
    {
        // Single() retrieves exactly one matching database entity.
        // Generated identifiers are obtained from the entity Id properties.
        int basic = context.Categories
            .Single(x => x.CategoryName == "Basic").Id;

        int silver = context.Categories
            .Single(x => x.CategoryName == "Silver").Id;

        int cashier = context.Employees
            .Single(x => x.EmployeeName == "cashier").Id;

        int cappuccino = context.Drinks
            .Single(x => x.DrinkName == "Cappuccino").Id;

        int latte = context.Drinks
            .Single(x => x.DrinkName == "Latte").Id;

        int americano = context.Drinks
            .Single(x => x.DrinkName == "Americano").Id;

        // ==========================================
        // CUSTOMERS (Active and inactive demo accounts)
        // ==========================================

        Customer anna = new(
            basic,
            "Anna Tamm",
            15,
            new DateOnly(1996, 5, 14),
            true,
            Utc(1, 9, 0));

        Customer mark = new(
            silver,
            "Mark Kask",
            40,
            null,
            true,
            Utc(1, 9, 10));

        Customer liis = new(
            basic,
            "Liis Saar",
            0,
            new DateOnly(1991, 11, 20),
            false,
            Utc(1, 9, 20));

        // AddRange() registers multiple entities for insertion.
        context.Customers.AddRange(anna, mark, liis);

        // Saves customers and generates their primary keys.
        context.SaveChanges();

        // ==========================================
        // CARDS (Active and blocked loyalty cards)
        // ==========================================

        // Anna owns one active and one blocked card.
        // Mark owns one active card.
        LoyaltyCard annaCard = new(anna.Id);

        context.Cards.AddRange(
            annaCard,
            new LoyaltyCard(anna.Id, false),
            new LoyaltyCard(mark.Id));

        context.SaveChanges();

        // ==========================================
        // PURCHASES (Card and walk-in purchases)
        // ==========================================

        Purchase purchase = new(
            cashier,
            8.00m,
            0,
            8,
            annaCard.Id,
            Utc(2, 10, 0));

        Purchase walkIn = new(
            cashier,
            3.00m,
            0,
            0,
            null,
            Utc(2, 10, 15));

        context.Purchases.AddRange(purchase, walkIn);
        context.SaveChanges();

        // ==========================================
        // PURCHASE ITEMS (Receipt line items)
        // ==========================================

        context.PurchaseItems.AddRange(
            new PurchaseItem(purchase.Id, cappuccino, 1, 3.80m),
            new PurchaseItem(purchase.Id, latte, 1, 4.20m),
            new PurchaseItem(walkIn.Id, americano, 1, 3.00m));

        // ==========================================
        // USER_DRINK (Customer drink counters)
        // ==========================================

        context.UserDrinks.AddRange(
            new UserDrink(annaCard.Id, cappuccino, 1),
            new UserDrink(annaCard.Id, latte, 1));

        // ==========================================
        // LOGS (Demonstration audit records)
        // ==========================================

        context.Logs.AddRange(
            new LogEntry(
                "System",
                LogActionType.LogStartup.ToString(),
                "Database initialization and seed completed.",
                timeStamp: Utc(2, 9, 55)),

            new LogEntry(
                "PURCHASES",
                LogActionType.LogPurchase.ToString(),
                "Seeded sample purchase receipt.",
                objectId: purchase.Id,
                timeStamp: Utc(2, 10, 0)));

        // Persists all remaining demonstration records.
        context.SaveChanges();
    }

    // ==========================================
    // EMPLOYEE SEEDING (Default accounts)
    // ==========================================

    // Creates an employee only if the account does not already exist.
    // Passwords are hashed before being stored in the database.
    private static void SeedEmployee(
        CoffeeLoyaltyDbContext context,
        string name,
        UserRole role,
        string password)
    {
        if (!context.Employees.Any(x => x.EmployeeName == name))
        {
            context.Employees.Add(
                new Employee(
                    name,
                    role,
                    PasswordHasher.HashPassword(password)));
        }
    }

    // ==========================================
    // DATE HELPER (Consistent demo timestamps)
    // ==========================================

    // Creates deterministic UTC timestamps for demonstration records.
    private static DateTime Utc(int day, int hour, int minute) =>
        new(2026, 1, day, hour, minute, 0, DateTimeKind.Utc);
}