using System.Globalization;
using CoffeeLoyalty.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CoffeeLoyalty.Infrastructure.Data;

// Represents the EF Core database context for CoffeeLoyalty.
// Provides access to entities and configures the SQLite database schema
// using Fluent API.
public sealed class CoffeeLoyaltyDbContext(
    DbContextOptions<CoffeeLoyaltyDbContext> options)
    : DbContext(options)
{
    // ==========================================
    // ENTITY SETS (Access to database entities)
    // ==========================================

    // DbSet<T> provides access to entities of a specific type.
    // Supports querying, adding, updating, and removing entities.
    // SaveChanges() or SaveChangesAsync() persists tracked changes.
    public DbSet<CustomerCategory> Categories => Set<CustomerCategory>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<LoyaltyCard> Cards => Set<LoyaltyCard>();
    public DbSet<Drink> Drinks => Set<Drink>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseItem> PurchaseItems => Set<PurchaseItem>();
    public DbSet<UserDrink> UserDrinks => Set<UserDrink>();
    public DbSet<LogEntry> Logs => Set<LogEntry>();

    // ==========================================
    // VALUE CONVERTERS (C# and SQLite type conversion)
    // ==========================================

    // Converts DateTime values to ISO 8601 strings before saving
    // and converts stored strings back to DateTime when reading.
    // Preserves the existing SQLite timestamp representation.
    private static readonly ValueConverter<DateTime, string> TimestampConverter = new(
        value => value.ToString("O", CultureInfo.InvariantCulture),
        value => DateTime.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind));

    // ==========================================
    // DATABASE MODEL CONFIGURATION (Fluent API)
    // ==========================================

    // OnModelCreating configures tables, columns, primary keys,
    // foreign keys, relationships, and database constraints.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Register SQLite date functions used in LINQ queries.
        SqliteDateFunctions.Configure(modelBuilder);

        // BaseEntity is a shared C# base class containing the Id property.
        // Each concrete entity is mapped to its own database table.
        modelBuilder.Ignore<BaseEntity>();

        // ==========================================
        // CATEGORIES (Customer loyalty categories)
        // ==========================================

        var categories = Entity<CustomerCategory>(
            modelBuilder, "CATEGORIES", "categoryID");

        // HasColumnName() maps a C# property to a database column.
        // IsRequired() configures the column as NOT NULL.
        categories.Property(x => x.CategoryName)
            .HasColumnName("categoryName")
            .IsRequired();

        // HasConversion() converts values between C# and database types.
        // HasColumnType() specifies the SQLite column type.
        // HasDefaultValue() defines the database default value.
        categories.Property(x => x.BonusAccrualRate)
            .HasColumnName("bonusAccrualRate")
            .HasConversion<double>()
            .HasColumnType("REAL")
            .HasDefaultValue(0m);

        categories.Property(x => x.UpgradeThreshold)
            .HasColumnName("upgradeThreshold")
            .HasDefaultValue(0);

        // Creates a unique index to prevent duplicate category names.
        categories.HasIndex(x => x.CategoryName)
            .IsUnique();

        // HasCheckConstraint() defines database-level validation rules.
        categories.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_CATEGORIES_Name",
                "length(trim(categoryName)) > 0");

            table.HasCheckConstraint(
                "CK_CATEGORIES_Rate",
                "bonusAccrualRate >= 0");

            table.HasCheckConstraint(
                "CK_CATEGORIES_Threshold",
                "upgradeThreshold >= 0");
        });

        // ==========================================
        // CUSTOMERS (Customer profiles and bonus balances)
        // ==========================================

        var customers = Entity<Customer>(
            modelBuilder, "CUSTOMERS", "customerID");

        customers.Property(x => x.CategoryId)
            .HasColumnName("categoryID");

        customers.Property(x => x.CustomerName)
            .HasColumnName("customerName")
            .IsRequired();

        customers.Property(x => x.BonusBalance)
            .HasColumnName("bonusBalance")
            .HasDefaultValue(0);

        // Stores the optional DateOnly property as SQLite TEXT.
        customers.Property(x => x.BirthDate)
            .HasColumnName("birthDate")
            .HasColumnType("TEXT");

        // Applies reusable active-status and timestamp configurations.
        Active(customers.Property(x => x.IsActive));
        Timestamp(customers.Property(x => x.TimeStamp));

        // Relationship: CATEGORIES (1) -> CUSTOMERS (N).
        // HasOne().WithMany() defines a one-to-many relationship.
        // HasForeignKey() identifies the foreign key property.
        // NoAction prevents automatic cascade deletion.
        customers.HasOne<CustomerCategory>()
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.NoAction);

        // Prevents negative bonus balances and invalid active flags.
        customers.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_CUSTOMERS_Balance",
                "bonusBalance >= 0");

            table.HasCheckConstraint(
                "CK_CUSTOMERS_Active",
                "isActive IN (0, 1)");
        });

        // ==========================================
        // CARDS (Customer loyalty cards)
        // ==========================================

        var cards = Entity<LoyaltyCard>(
            modelBuilder, "CARDS", "cardID");

        cards.Property(x => x.CustomerId)
            .HasColumnName("customerID");

        Active(cards.Property(x => x.IsActive));

        // Relationship: CUSTOMERS (1) -> CARDS (N).
        // One customer may own multiple loyalty cards.
        cards.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);

        // Restricts the active flag to valid Boolean values.
        cards.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_CARDS_Active",
                "isActive IN (0, 1)");
        });

        // ==========================================
        // DRINKS (Menu items, prices, and image links)
        // ==========================================

        var drinks = Entity<Drink>(
            modelBuilder, "DRINKS", "drinkID");

        drinks.Property(x => x.DrinkName)
            .HasColumnName("drinkName")
            .IsRequired();

        // Preserves decimal in C# and REAL in SQLite.
        drinks.Property(x => x.DrinkPrice)
            .HasColumnName("drinkPrice")
            .HasConversion<double>()
            .HasColumnType("REAL");

        drinks.Property(x => x.DrinkType)
            .HasColumnName("drinkType")
            .IsRequired();

        // The image link is optional because the UI supports a fallback image.
        drinks.Property(x => x.DrinkImageLink)
            .HasColumnName("drinkImageLink");

        Active(drinks.Property(x => x.IsActive));

        // Ensures positive drink prices and valid active flags.
        drinks.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_DRINKS_Price",
                "drinkPrice > 0");

            table.HasCheckConstraint(
                "CK_DRINKS_Active",
                "isActive IN (0, 1)");
        });

        // ==========================================
        // EMPLOYEES (Accounts, roles, and authentication)
        // ==========================================

        var employees = Entity<Employee>(
            modelBuilder, "EMPLOYEES", "employeeID");

        employees.Property(x => x.EmployeeName)
            .HasColumnName("employeeName")
            .IsRequired();

        // Converts the UserRole enum to its string representation.
        // Stores Cashier or Manager instead of an integer value.
        employees.Property(x => x.EmployeeRole)
            .HasColumnName("employeeRole")
            .HasConversion<string>()
            .HasColumnType("TEXT");

        // Stores the password hash used by the authentication service.
        employees.Property(x => x.EmployeePassword)
            .HasColumnName("employeePassword")
            .IsRequired();

        Active(employees.Property(x => x.IsActive));

        // Prevents duplicate employee names.
        employees.HasIndex(x => x.EmployeeName)
            .IsUnique();

        // Restricts employee roles and active flags to valid values.
        employees.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_EMPLOYEES_Role",
                "employeeRole IN ('Cashier', 'Manager')");

            table.HasCheckConstraint(
                "CK_EMPLOYEES_Active",
                "isActive IN (0, 1)");
        });

        // ==========================================
        // PURCHASES (Receipts and loyalty transactions)
        // ==========================================

        var purchases = Entity<Purchase>(
            modelBuilder, "PURCHASES", "purchaseID");

        // CardId is nullable to support purchases without a loyalty card.
        purchases.Property(x => x.CardId)
            .HasColumnName("cardID");

        purchases.Property(x => x.EmployeeId)
            .HasColumnName("employeeID");

        // Preserves the existing SQLite REAL representation.
        purchases.Property(x => x.TotalAmount)
            .HasColumnName("totalAmount")
            .HasConversion<double>()
            .HasColumnType("REAL");

        purchases.Property(x => x.BonusesSpent)
            .HasColumnName("bonusesSpent")
            .HasDefaultValue(0);

        purchases.Property(x => x.BonusesEarned)
            .HasColumnName("bonusesEarned")
            .HasDefaultValue(0);

        Timestamp(purchases.Property(x => x.TimeStamp));

        // Relationship: CARDS (1) -> PURCHASES (N).
        // A loyalty card may be associated with multiple purchases.
        // The relationship is optional because CardId is nullable.
        purchases.HasOne<LoyaltyCard>()
            .WithMany()
            .HasForeignKey(x => x.CardId)
            .OnDelete(DeleteBehavior.NoAction);

        // Relationship: EMPLOYEES (1) -> PURCHASES (N).
        // Each purchase must be processed by an employee.
        purchases.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.NoAction);

        // Prevents negative purchase amounts and bonus values.
        purchases.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_PURCHASES_Total",
                "totalAmount >= 0");

            table.HasCheckConstraint(
                "CK_PURCHASES_Spent",
                "bonusesSpent >= 0");

            table.HasCheckConstraint(
                "CK_PURCHASES_Earned",
                "bonusesEarned >= 0");
        });

        // ==========================================
        // PURCHASE_ITEM (Individual receipt line items)
        // ==========================================

        var items = Entity<PurchaseItem>(
            modelBuilder, "PURCHASE_ITEM", "purchaseItemID");

        items.Property(x => x.PurchaseId)
            .HasColumnName("purchaseID");

        items.Property(x => x.DrinkId)
            .HasColumnName("drinkID");

        items.Property(x => x.Quantity)
            .HasColumnName("quantity");

        // Preserves the drink price at the time of purchase.
        // Later menu price changes do not affect stored receipt prices.
        items.Property(x => x.UnitPrice)
            .HasColumnName("unitPrice")
            .HasConversion<double>()
            .HasColumnType("REAL");

        // Relationship: PURCHASES (1) -> PURCHASE_ITEM (N).
        // One purchase may contain multiple receipt line items.
        items.HasOne<Purchase>()
            .WithMany()
            .HasForeignKey(x => x.PurchaseId)
            .OnDelete(DeleteBehavior.NoAction);

        // Relationship: DRINKS (1) -> PURCHASE_ITEM (N).
        // One drink may appear in multiple receipt line items.
        items.HasOne<Drink>()
            .WithMany()
            .HasForeignKey(x => x.DrinkId)
            .OnDelete(DeleteBehavior.NoAction);

        // Ensures positive quantities and non-negative unit prices.
        items.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_PURCHASE_ITEM_Quantity",
                "quantity > 0");

            table.HasCheckConstraint(
                "CK_PURCHASE_ITEM_Price",
                "unitPrice >= 0");
        });

        // ==========================================
        // USER_DRINK (Aggregated customer drink counters)
        // ==========================================

        var counters = Entity<UserDrink>(
            modelBuilder, "USER_DRINK", "userDrinkID");

        counters.Property(x => x.CardId)
            .HasColumnName("cardID");

        counters.Property(x => x.DrinkId)
            .HasColumnName("drinkID");

        counters.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasDefaultValue(0);

        // Relationship: CARDS (1) -> USER_DRINK (N).
        // One loyalty card may have multiple drink counters.
        counters.HasOne<LoyaltyCard>()
            .WithMany()
            .HasForeignKey(x => x.CardId)
            .OnDelete(DeleteBehavior.NoAction);

        // Relationship: DRINKS (1) -> USER_DRINK (N).
        // One drink may be associated with multiple loyalty cards.
        counters.HasOne<Drink>()
            .WithMany()
            .HasForeignKey(x => x.DrinkId)
            .OnDelete(DeleteBehavior.NoAction);

        // Creates a composite unique index.
        // Each card and drink pair can have only one counter.
        counters.HasIndex(x => new { x.CardId, x.DrinkId })
            .IsUnique();

        // Prevents negative drink counters.
        counters.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_USER_DRINK_Quantity",
                "quantity >= 0");
        });

        // ==========================================
        // LOGS (Audit records, system events, and errors)
        // ==========================================

        var logs = Entity<LogEntry>(
            modelBuilder, "LOGS", "logID");

        // Identifies the affected business object.
        logs.Property(x => x.ObjectId)
            .HasColumnName("objectID");

        // Identifies the employee who performed the action.
        // EmployeeId is optional for system-generated events.
        logs.Property(x => x.EmployeeId)
            .HasColumnName("employeeID");

        logs.Property(x => x.ObjectType)
            .HasColumnName("objectType")
            .IsRequired();

        logs.Property(x => x.ActionType)
            .HasColumnName("actionType")
            .IsRequired();

        logs.Property(x => x.Description)
            .HasColumnName("description")
            .IsRequired();

        Timestamp(logs.Property(x => x.TimeStamp));

        // Relationship: EMPLOYEES (1) -> LOGS (N).
        // One employee may be associated with multiple audit records.
        logs.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.NoAction);

        // ObjectId is not a physical database foreign key.
        // ObjectId and ObjectType provide logical references
        // to different entities, such as Customers, Drinks, or Purchases.

        // Ensures required log text fields are not empty.
        logs.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_LOGS_ObjectType",
                "length(trim(objectType)) > 0");

            table.HasCheckConstraint(
                "CK_LOGS_ActionType",
                "length(trim(actionType)) > 0");

            table.HasCheckConstraint(
                "CK_LOGS_Description",
                "length(trim(description)) > 0");

            table.HasCheckConstraint(
                "CK_LOGS_Timestamp",
                "length(trim(timeStamp)) > 0");
        });
    }

    // ==========================================
    // SHARED ENTITY CONFIGURATION (Tables and primary keys)
    // ==========================================

    // Configures a concrete entity as an independent database table.
    // Reuses common table and primary key mappings for all entities.
    // T must be an entity type derived from BaseEntity.
    private static EntityTypeBuilder<T> Entity<T>(
        ModelBuilder modelBuilder,
        string tableName,
        string idColumn)
        where T : BaseEntity
    {
        // Registers the specified entity in the EF Core model.
        var entity = modelBuilder.Entity<T>();

        // Prevents EF Core from mapping the shared C# inheritance
        // hierarchy as a single database table.
        entity.HasBaseType((Type?)null);

        // ToTable() specifies the corresponding SQLite table name.
        entity.ToTable(tableName);

        // HasKey() defines the inherited Id property as the primary key.
        entity.HasKey(x => x.Id);

        // Maps Id to the original database column name.
        // ValueGeneratedOnAdd() configures generated identifiers.
        entity.Property(x => x.Id)
            .HasColumnName(idColumn)
            .ValueGeneratedOnAdd();

        return entity;
    }

    // ==========================================
    // SHARED PROPERTY CONFIGURATION (Reusable mappings)
    // ==========================================

    // Configures the common Boolean active-status property.
    // HasDefaultValue(true) defines the database default.
    // HasSentinel(true) allows explicitly assigned false values to be saved.
    private static void Active(PropertyBuilder<bool> property)
    {
        property.HasColumnName("isActive")
            .HasDefaultValue(true)
            .HasSentinel(true);
    }

    // Configures a timestamp property using the shared DateTime converter.
    // Preserves the existing SQLite TEXT storage format.
    private static void Timestamp(PropertyBuilder<DateTime> property)
    {
        property.HasColumnName("timeStamp")
            .HasConversion(TimestampConverter)
            .HasColumnType("TEXT");
    }
}