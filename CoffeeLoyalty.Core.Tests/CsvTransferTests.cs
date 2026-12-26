using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Csv;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CoffeeLoyalty.Core.Tests;

public sealed class CsvTransferTests : IDisposable
{
    private readonly EfTestDatabase _database = new();
    private readonly Session _session = new();
    private readonly CsvTransferService _service;
    private string FileName => _database.DatabasePath + ".csv";

    public CsvTransferTests()
    {
        _service = new CsvTransferService(_database.Factory, _session);
        using var db = _database.Factory.CreateDbContext();
        db.Database.EnsureCreated();
        db.Employees.Add(_session.Actor);
        db.Categories.Add(new CustomerCategory("General") { Id = 1 });
        db.Drinks.Add(new Drink("Šokolaad; \"õun\"", 3.80m, "Kohv") { Id = 1 });
        db.Customers.Add(new Customer(1, "Õie", 55, new DateOnly(1998, 3, 5)) { Id = 1 });
        db.Cards.Add(new LoyaltyCard(1) { Id = 1 });
        db.Purchases.Add(new Purchase(1, 7.60m, cardId: 1) { Id = 1 });
        db.PurchaseItems.Add(new PurchaseItem(1, 1, 2, 3.80m));
        db.Logs.Add(new LogEntry("CUSTOMERS", "LogLogin", "Test\nentry", employeeId: 1));
        db.SaveChanges();
    }

    [Theory]
    [InlineData(CsvCategory.Drinks, "Id;DrinkName;")]
    [InlineData(CsvCategory.Customers, "Id;CustomerName;")]
    [InlineData(CsvCategory.LoyaltyCards, "Id;CustomerId;")]
    [InlineData(CsvCategory.Purchases, "PurchaseId;TimeStampUtc;")]
    [InlineData(CsvCategory.AuditLogs, "Id;TimeStampUtc;")]
    public async Task ExportsOneCategoryAndNeverReplaysHistory(CsvCategory category, string start)
    {
        Assert.Equal(1, await _service.ExportAsync(category, FileName));
        Assert.Equal(new byte[] { 239, 187, 191 }, File.ReadAllBytes(FileName).Take(3).ToArray());
        var text = File.ReadAllText(FileName);
        Assert.StartsWith(start, text);
        if (category == CsvCategory.Purchases) Assert.Contains("\"2\";\"3,80\"", text);
        var preview = await _service.PreviewAsync(category, FileName);
        Assert.Equal(0, preview.Changes);
        Assert.Equal(1, preview.Unchanged);
        await _service.ImportAsync(preview, FileName);
        using var db = _database.Factory.CreateDbContext();
        Assert.Equal(55, db.Customers.Single().BonusBalance);
        Assert.Single(db.Purchases);
        Assert.Single(db.PurchaseItems);
        Assert.Equal(2, db.Logs.Count());
    }

    private const string ReceiptHeader = "PurchaseId;TimeStampUtc;CardId;EmployeeId;TotalAmount;BonusesSpent;BonusesEarned;ItemId;DrinkId;Quantity;UnitPrice\n";
    private const string AuditHeader = "Id;TimeStampUtc;EmployeeId;ObjectType;ObjectId;ActionType;Description\n";
    private const string FirstLine = "51;2026-01-03T10:00:00Z;1;1;7,10;50;35;81;1;1;3,80\n";
    private const string SecondLine = "51;2026-01-03T10:00:00Z;1;1;7.10;50;35;82;1;1;3.80\n";
    private const string EventLine = "50;2026-01-03T10:00:00Z;1;SYSTEM;;LogLogin;Imported test\n";

    [Fact]
    public async Task ReceiptWithTwoItemsImportsOnlyOnceWithoutChangingBalance()
    {
        File.WriteAllText(FileName, ReceiptHeader + SecondLine + FirstLine);
        var preview = await _service.PreviewAsync(CsvCategory.Purchases, FileName);
        Assert.Equal(1, preview.Added);
        await _service.ImportAsync(preview, FileName);
        var repeat = await _service.PreviewAsync(CsvCategory.Purchases, FileName);
        Assert.Equal((0, 1), (repeat.Changes, repeat.Unchanged));
        await _service.ImportAsync(repeat, FileName);
        using var db = _database.Factory.CreateDbContext();
        Assert.Equal(55, db.Customers.Single().BonusBalance);
        Assert.Equal(2, db.Purchases.Count());
        Assert.Equal(2, db.PurchaseItems.Count(i => i.PurchaseId == 51));
        Assert.Equal(7.10m, db.Purchases.Single(p => p.Id == 51).TotalAmount);
        Assert.Single(db.Logs.Where(l => l.ActionType == "LogImportCsv"));
        File.WriteAllText(FileName, ReceiptHeader + FirstLine);
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.Purchases, FileName));
    }

    [Fact]
    public async Task ImportedAuditIsMarkedAndExistingEventsAreImmutable()
    {
        File.WriteAllText(FileName, AuditHeader + EventLine);
        var preview = await _service.PreviewAsync(CsvCategory.AuditLogs, FileName);
        await _service.ImportAsync(preview, FileName);
        var repeat = await _service.PreviewAsync(CsvCategory.AuditLogs, FileName);
        Assert.Equal((0, 1), (repeat.Changes, repeat.Unchanged));
        File.WriteAllText(FileName, AuditHeader + EventLine.Replace("Imported test", "Changed"));
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.AuditLogs, FileName));
        using var db = _database.Factory.CreateDbContext();
        Assert.Equal("[Imported CSV] Imported test", db.Logs.Single(x => x.Id == 50).Description);
        Assert.Equal(3, db.Logs.Count());
    }

    [Fact]
    public async Task FailedLocalAuditRollsBackImportedEvents()
    {
        File.WriteAllText(FileName, AuditHeader + EventLine);
        var preview = await _service.PreviewAsync(CsvCategory.AuditLogs, FileName);
        using (var setup = _database.Factory.CreateDbContext())
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER stop_audit BEFORE INSERT ON LOGS WHEN NEW.actionType='LogImportCsv' BEGIN SELECT RAISE(ABORT,'blocked'); END;");
        await Assert.ThrowsAsync<DbUpdateException>(() => _service.ImportAsync(preview, FileName));
        using var db = _database.Factory.CreateDbContext();
        Assert.Single(db.Logs);
    }

    [Fact]
    public async Task HistoryRejectsConflictingIdsReferencesAndTotals()
    {
        foreach (string value in new[] { FirstLine, FirstLine + FirstLine,
            FirstLine + SecondLine.Replace(";82;", ";1;"),
            FirstLine + SecondLine.Replace(";82;1;", ";82;999;"),
            FirstLine + SecondLine.Replace("7.10", "9.20") })
        {
            File.WriteAllText(FileName, ReceiptHeader + value);
            await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.Purchases, FileName));
        }
        File.WriteAllText(FileName, AuditHeader + EventLine + EventLine);
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.AuditLogs, FileName));
    }

    [Fact]
    public async Task EditedExcelFileInsertsUpdatesAndRejectsSecondImport()
    {
        await _service.ExportAsync(CsvCategory.Drinks, FileName);
        var text = File.ReadAllText(FileName).Replace("3,80", "4.25") + ";Чай;Tee;2,40;1;\r\n";
        File.WriteAllText(FileName, text);
        var preview = await _service.PreviewAsync(CsvCategory.Drinks, FileName);
        Assert.Equal((1, 1), (preview.Added, preview.Updated));
        using (var before = _database.Factory.CreateDbContext())
            Assert.Equal(3.80m, before.Drinks.Single().DrinkPrice);
        await _service.ImportAsync(preview, FileName);
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.ImportAsync(preview, FileName));
        using var db = _database.Factory.CreateDbContext();
        Assert.Equal(4.25m, db.Drinks.Single(d => d.Id == 1).DrinkPrice);
        Assert.Equal(2.40m, db.Drinks.Single(d => d.DrinkName == "Чай").DrinkPrice);
        Assert.Equal(3.80m, db.PurchaseItems.Single().UnitPrice);
    }

    [Fact]
    public async Task CustomerAndCardUpdatesKeepBalancesAndOwnership()
    {
        await _service.ExportAsync(CsvCategory.Customers, FileName);
        File.WriteAllText(FileName, File.ReadAllText(FileName).Replace("1998-03-05", "25.02.2000").Replace("Õie", "Åsa"));
        await _service.ImportAsync(await _service.PreviewAsync(CsvCategory.Customers, FileName), FileName);
        await _service.ExportAsync(CsvCategory.LoyaltyCards, FileName);
        File.WriteAllText(FileName, File.ReadAllText(FileName).Replace("\"1\";\"1\";\"1\"", "\"1\";\"1\";\"0\"") + "88;1;1;\n");
        await _service.ImportAsync(await _service.PreviewAsync(CsvCategory.LoyaltyCards, FileName), FileName);
        using var db = _database.Factory.CreateDbContext();
        var customer = db.Customers.Single();
        Assert.Equal("Åsa", customer.CustomerName);
        Assert.Equal(new DateOnly(2000, 2, 25), customer.BirthDate);
        Assert.Equal(55, customer.BonusBalance);
        Assert.False(db.Cards.Single(c => c.Id == 1).IsActive);
        Assert.Equal(1, db.Cards.Single(c => c.Id == 88).CustomerId);
    }

    [Theory]
    [InlineData(CsvCategory.LoyaltyCards, "55;999;1;")]
    [InlineData(CsvCategory.LoyaltyCards, "55;1;1;\n55;1;0;")]
    [InlineData(CsvCategory.Customers, ";Anna;;999;1;0;")]
    [InlineData(CsvCategory.Customers, ";Anna;;1;1;55;")]
    [InlineData(CsvCategory.Drinks, ";Tea;Tee;0;1;")]
    [InlineData(CsvCategory.Drinks, ";Tea;Tee;1;1;\n;TEA;Tee;2;1;")]
    public async Task ReportsBadRowWithoutSaving(CsvCategory category, string data)
    {
        await _service.ExportAsync(category, FileName);
        File.WriteAllText(FileName, File.ReadLines(FileName).First() + "\n" + data);
        var error = await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(category, FileName));
        Assert.Contains(data.Contains('\n') ? "Row 3" : "Row 2", error.Message);
        using var db = _database.Factory.CreateDbContext();
        Assert.Single(db.Drinks);
        Assert.Single(db.Customers);
        Assert.Single(db.Cards);
    }

    [Fact]
    public async Task FileChangeRequiresNewPreviewAndDatabaseFailureRollsBack()
    {
        File.WriteAllText(FileName, "Id,DrinkName,DrinkType,DrinkPrice,IsActive,Version\n,Tea,Tee,2.50,1,\n");
        var preview = await _service.PreviewAsync(CsvCategory.Drinks, FileName);
        File.AppendAllText(FileName, ",Latte,Kohv,4.50,1,\n");
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.ImportAsync(preview, FileName));
        var latest = await _service.PreviewAsync(CsvCategory.Drinks, FileName);
        using (var setup = _database.Factory.CreateDbContext())
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER reject_latte BEFORE INSERT ON DRINKS WHEN NEW.drinkName='Latte' BEGIN SELECT RAISE(ABORT,'rollback'); END;");
        await Assert.ThrowsAsync<DbUpdateException>(() => _service.ImportAsync(latest, FileName));
        using var db = _database.Factory.CreateDbContext();
        Assert.Single(db.Drinks);
        Assert.Single(db.Logs);
    }

    [Fact]
    public async Task StaleRecordCannotOverwriteNewPrice()
    {
        await _service.ExportAsync(CsvCategory.Drinks, FileName);
        File.WriteAllText(FileName, File.ReadAllText(FileName).Replace("3,80", "5,00"));
        var preview = await _service.PreviewAsync(CsvCategory.Drinks, FileName);
        using (var another = _database.Factory.CreateDbContext())
        {
            another.Drinks.Single().DrinkPrice = 4m;
            await another.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.ImportAsync(preview, FileName));
        using var db = _database.Factory.CreateDbContext();
        Assert.Equal(4m, db.Drinks.Single().DrinkPrice);
    }

    [Fact]
    public async Task InsertedCustomerCanReceiveCardButExistingCardCannotMove()
    {
        File.WriteAllText(FileName, "Id;CustomerName;BirthDate;CategoryId;IsActive;BonusBalance;Version\n;Mari;;1;1;0;\n");
        await _service.ImportAsync(await _service.PreviewAsync(CsvCategory.Customers, FileName), FileName);
        using var db = _database.Factory.CreateDbContext();
        int id = db.Customers.Single(c => c.CustomerName == "Mari").Id;
        await _service.ExportAsync(CsvCategory.LoyaltyCards, FileName);
        var original = File.ReadAllText(FileName);
        File.WriteAllText(FileName, original.Replace("\"1\";\"1\";\"1\"", $"\"1\";\"{id}\";\"1\""));
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.LoyaltyCards, FileName));
        File.WriteAllText(FileName, original + $"91;{id};1;\n");
        await _service.ImportAsync(await _service.PreviewAsync(CsvCategory.LoyaltyCards, FileName), FileName);
        Assert.Equal(id, db.Cards.Single(c => c.Id == 91).CustomerId);
        Assert.Equal(1, db.Cards.Single(c => c.Id == 1).CustomerId);
    }

    [Fact]
    public async Task CashierCannotReadOrWrite()
    {
        _session.Actor.EmployeeRole = UserRole.Cashier;
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.ExportAsync(CsvCategory.Drinks, FileName));
        await Assert.ThrowsAsync<CsvValidationException>(() => _service.PreviewAsync(CsvCategory.Drinks, FileName));
        await Assert.ThrowsAsync<CsvValidationException>(() =>
            _service.ImportAsync(new CsvPreview(CsvCategory.Drinks, "", 1, 0, 0), FileName));
        Assert.False(File.Exists(FileName));
    }

    public void Dispose()
    {
        File.Delete(FileName);
        _database.Dispose();
    }

    private sealed class Session : IAuthService
    {
        public Employee Actor { get; } = new("manager", UserRole.Manager, "test-only") { Id = 1 };
        public Employee? CurrentEmployee => Actor;
        public UserRole? CurrentRole => Actor.EmployeeRole;
        public bool IsAuthenticated => true;
        public bool HasPermission(UserRole requiredRole) => Actor.EmployeeRole == requiredRole;
        public Task<OperationResult> LoginAsync(string employeeName, UserRole selectedRole,
            string? password = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
