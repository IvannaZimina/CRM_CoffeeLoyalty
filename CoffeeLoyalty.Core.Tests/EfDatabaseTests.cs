// Overview of what is checked in this file:
// 1. Initial migrations, original seed data counts, and entity value mappings.
// 2. Repeated initialization preserves existing data and prevents duplicates.
// 3. Inactive flags are persisted and invalid foreign keys are rejected.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.EfDatabaseTests" --logger "console;verbosity=detailed"

using System.Globalization;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for EF Core database initialization and integrity.
public sealed class EfDatabaseTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // INITIAL MIGRATION AND SEED DATA (Schema and mappings)
    // ==========================================

    [Fact]
    public async Task InitialMigrationCreatesNineTablesAndSeedsAllOriginalRecordsOnce()
    {
        using var database = new EfTestDatabase();
        var initializer = new DatabaseInitializer(database.Factory, new SeedDataFactory());

        // Initializes the same database twice to check idempotency.
        initializer.Initialize();
        initializer.Initialize();

        await using var context = database.Factory.CreateDbContext();

        string[] appliedMigrations =
                (await context.Database.GetAppliedMigrationsAsync()).ToArray();

        int migrations = appliedMigrations.Length;
        int entities = context.Model.GetEntityTypes().Count();
        int categories = await context.Categories.CountAsync();
        int customers = await context.Customers.CountAsync();
        int cards = await context.Cards.CountAsync();
        int drinks = await context.Drinks.CountAsync();
        int employees = await context.Employees.CountAsync();
        int purchases = await context.Purchases.CountAsync();
        int purchaseItems = await context.PurchaseItems.CountAsync();
        int userDrinks = await context.UserDrinks.CountAsync();
        int logs = await context.Logs.CountAsync();

        Assert.Equal(2, migrations);
        Assert.Contains(
            "20261221090723_InitialCreate",
            appliedMigrations);

        Assert.Contains(
            "20261226202614_NormalizeDrinkCatalog",
            appliedMigrations);
        Assert.Equal(9, entities);
        Assert.Equal(3, categories);
        Assert.Equal(3, customers);
        Assert.Equal(3, cards);
        Assert.Equal(5, drinks);
        Assert.Equal(2, employees);
        Assert.Equal(2, purchases);
        Assert.Equal(3, purchaseItems);
        Assert.Equal(2, userDrinks);
        Assert.Equal(2, logs);

        // Reports the actual record counts and expected seed counts.
        _output.WriteLine(TestReportTableBuilder.Build(
            "EF Core Initial Migration and Seed Data",
            [
                ("Applied migrations", migrations.ToString(), "2 expected"),
                ("Mapped entities", entities.ToString(), "9 expected"),
                ("CATEGORIES", categories.ToString(), "3 expected"),
                ("CUSTOMERS", customers.ToString(), "3 expected"),
                ("CARDS", cards.ToString(), "3 expected"),
                ("DRINKS", drinks.ToString(), "5 expected"),
                ("EMPLOYEES", employees.ToString(), "2 expected"),
                ("PURCHASES", purchases.ToString(), "2 expected"),
                ("PURCHASE_ITEM", purchaseItems.ToString(), "3 expected"),
                ("USER_DRINK", userDrinks.ToString(), "2 expected"),
                ("LOGS", logs.ToString(), "2 expected")
            ]));

        // Verifies DateOnly, DateTime, decimal, Boolean, and nullable FK mappings.
        Customer anna = await context.Customers.SingleAsync(x => x.CustomerName == "Anna Tamm");
        Customer liis = await context.Customers.SingleAsync(x => x.CustomerName == "Liis Saar");
        Drink cappuccino = await context.Drinks.SingleAsync(x => x.DrinkName == "Cappuccino");

        int blockedCards = await context.Cards.CountAsync(x => !x.IsActive);
        int walkInPurchases = await context.Purchases.CountAsync(x => x.CardId == null);

        Assert.Equal(new DateOnly(1996, 5, 14), anna.BirthDate);
        Assert.Equal(DateTimeKind.Utc, anna.TimeStamp.Kind);
        Assert.Equal(15, anna.BonusBalance);
        Assert.False(liis.IsActive);
        Assert.Equal(1, blockedCards);
        Assert.Equal(1, walkInPurchases);
        Assert.Equal(3.80m, cappuccino.DrinkPrice);

        // Verifies English drink names and categories.
        Assert.Equal("Coffee", cappuccino.DrinkType);

        Drink tea = await context.Drinks
            .SingleAsync(x => x.DrinkName == "Tea");

        Assert.Equal("Tea", tea.DrinkType);
        Assert.Equal(2.80m, tea.DrinkPrice);

        Assert.Equal(
            4,
            await context.Drinks.CountAsync(x => x.DrinkType == "Coffee"));

        Assert.Equal(
            1,
            await context.Drinks.CountAsync(x => x.DrinkType == "Tea"));

        Assert.False(
            await context.Drinks.AnyAsync(
                x => x.DrinkType == "Kohv" ||
                     x.DrinkType == "Tee" ||
                     x.DrinkName == "Tee"));

        _output.WriteLine(TestReportTableBuilder.Build(
            "EF Core Entity Value Round Trip",
            [
                ("Anna birth date", anna.BirthDate?.ToString("yyyy-MM-dd") ?? "null", "1996-05-14 expected"),
                ("Anna timestamp kind", anna.TimeStamp.Kind.ToString(), "UTC preserved"),
                ("Anna bonus balance", anna.BonusBalance.ToString(), "15 expected"),
                ("Liis active status", liis.IsActive.ToString(), "False preserved"),
                ("Blocked loyalty cards", blockedCards.ToString(), "1 expected"),
                ("Walk-in purchases", walkInPurchases.ToString(), "1 expected"),
                ("Cappuccino price", cappuccino.DrinkPrice.ToString("0.00", CultureInfo.InvariantCulture), "3.80 expected")
            ]));
    }

    // ==========================================
    // DATA MIGRATION (Legacy drink normalization)
    // ==========================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalizeDrinkCatalogPreservesExistingDrinkRecords(
        bool includeDuplicate)
    {
        using var database = new EfTestDatabase();

        int coffeeId;
        int teaId;
        int? duplicateId = null;

        // Creates a database using only the original migration.
        await using (var context = database.Factory.CreateDbContext())
        {
            var migrator = context.GetService<IMigrator>();

            await migrator.MigrateAsync(
                "20261221090723_InitialCreate");

            Drink coffee = new(
                "Cappuccino",
                4.50m,
                "Kohv");

            Drink tea = new(
                "Tee",
                2.80m,
                "Tee",
                drinkImageLink: "assets/images/drinks/tea.png");

            context.Drinks.AddRange(coffee, tea);

            await context.SaveChangesAsync();

            coffeeId = coffee.Id;
            teaId = tea.Id;

            // Simulates a duplicate created by updated seed data.
            if (includeDuplicate)
            {
                Drink duplicate = new(
                    "Tea",
                    2.80m,
                    "Tea",
                    drinkImageLink: "assets/images/drinks/tea.png");

                context.Drinks.Add(duplicate);

                await context.SaveChangesAsync();

                duplicateId = duplicate.Id;
            }
        }

        // Applies the new data migration.
        await using (var context = database.Factory.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        // Verifies the migrated data using a new context.
        await using var verify = database.Factory.CreateDbContext();

        Drink savedCoffee = await verify.Drinks
            .SingleAsync(x => x.Id == coffeeId);

        Drink savedTea = await verify.Drinks
            .SingleAsync(x => x.Id == teaId);

        Assert.Equal("Cappuccino", savedCoffee.DrinkName);
        Assert.Equal("Coffee", savedCoffee.DrinkType);

        // Existing prices must not be overwritten.
        Assert.Equal(4.50m, savedCoffee.DrinkPrice);

        Assert.Equal("Tea", savedTea.DrinkName);
        Assert.Equal("Tea", savedTea.DrinkType);
        Assert.Equal(2.80m, savedTea.DrinkPrice);
        Assert.True(savedTea.IsActive);

        if (duplicateId.HasValue)
        {
            Drink savedDuplicate = await verify.Drinks
                .SingleAsync(x => x.Id == duplicateId.Value);

            Assert.False(savedDuplicate.IsActive);

            Assert.Equal(
                $"Tea (duplicate #{duplicateId.Value})",
                savedDuplicate.DrinkName);

            Assert.Equal("Tea", savedDuplicate.DrinkType);
        }

        Assert.Equal(
            includeDuplicate ? 3 : 2,
            await verify.Drinks.CountAsync());

        Assert.Equal(
            1,
            await verify.Drinks.CountAsync(
                x => x.DrinkName == "Tea" && x.IsActive));

        Assert.False(
            await verify.Drinks.AnyAsync(
                x => x.DrinkType == "Kohv" ||
                     x.DrinkType == "Tee" ||
                     x.DrinkName == "Tee"));
    }

    // ==========================================
    // REPEATED INITIALIZATION (Data preservation)
    // ==========================================

    [Fact]
    public async Task RepeatedInitializationDoesNotOverwriteExistingRecords()
    {
        using var database = new EfTestDatabase();
        var initializer = new DatabaseInitializer(database.Factory, new SeedDataFactory());

        initializer.Initialize();

        // Simulates business changes after the first initialization.
        await using (var context = database.Factory.CreateDbContext())
        {
            Customer anna = await context.Customers.SingleAsync(x => x.CustomerName == "Anna Tamm");
            Drink cappuccino = await context.Drinks.SingleAsync(x => x.DrinkName == "Cappuccino");

            anna.BonusBalance = 99;
            cappuccino.DrinkPrice = 4.50m;
            await context.SaveChangesAsync();
        }

        initializer.Initialize();

        // Uses a new context to verify persisted values.
        await using var verify = database.Factory.CreateDbContext();
        Customer savedCustomer = await verify.Customers.SingleAsync(x => x.CustomerName == "Anna Tamm");
        Drink savedDrink = await verify.Drinks.SingleAsync(x => x.DrinkName == "Cappuccino");
        int customerCount = await verify.Customers.CountAsync();
        int drinkCount = await verify.Drinks.CountAsync();

        Assert.Equal(99, savedCustomer.BonusBalance);
        Assert.Equal(4.50m, savedDrink.DrinkPrice);
        Assert.Equal(3, customerCount);
        Assert.Equal(5, drinkCount);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Repeated Initialization Preserves Existing Data",
            [
                ("Anna bonus balance", $"15 -> 99 -> {savedCustomer.BonusBalance}", "99 preserved"),
                ("Cappuccino price", $"3.80 -> 4.50 -> {savedDrink.DrinkPrice.ToString("0.00", CultureInfo.InvariantCulture)}", "4.50 preserved"),
                ("Customer count", customerCount.ToString(), "3, no duplicates"),
                ("Drink count", drinkCount.ToString(), "5, no duplicates")
            ]));
    }

    // ==========================================
    // DATABASE CONSTRAINTS (Inactive flags and foreign keys)
    // ==========================================

    [Fact]
    public async Task EfSchemaRejectsInvalidForeignKeyAndPreservesInactiveFlags()
    {
        using var database = new EfTestDatabase();
        new DatabaseInitializer(database.Factory, new SeedDataFactory()).Initialize();

        await using var context = database.Factory.CreateDbContext();

        int categoryId = (await context.Categories.FirstAsync()).Id;

        // Explicit false must not be replaced by the database default true.
        Customer customer = new(categoryId, "Inactive test", isActive: false);
        context.Customers.Add(customer);
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        Customer savedCustomer = await context.Customers.SingleAsync(x => x.Id == customer.Id);
        Assert.False(savedCustomer.IsActive);

        // Attempts to link a new card to a non-existent customer.
        const int invalidCustomerId = int.MaxValue;
        context.Cards.Add(new LoyaltyCard(invalidCustomerId));

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(
            () => context.SaveChangesAsync());

        SqliteException sqliteError = Assert.IsType<SqliteException>(error.InnerException);

        Assert.Equal(19, sqliteError.SqliteErrorCode);
        Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);

        // A new context verifies that the rejected row was not persisted.
        await using var verify = database.Factory.CreateDbContext();
        int invalidCards = await verify.Cards.CountAsync(x => x.CustomerId == invalidCustomerId);
        Assert.Equal(0, invalidCards);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Inactive Flag and Foreign Key Constraint",
            [
                ("Requested active status", "False", "Explicit inactive"),
                ("Stored active status", savedCustomer.IsActive.ToString(), "False preserved"),
                ("Invalid customer ID", invalidCustomerId.ToString(), "Rejected"),
                ("SQLite error code", sqliteError.SqliteErrorCode.ToString(), "19, constraint violation"),
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "787, foreign key"),
                ("Invalid cards persisted", invalidCards.ToString(), "0 expected")
            ]));
    }
}
