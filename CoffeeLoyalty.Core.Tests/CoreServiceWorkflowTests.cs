using CoffeeLoyalty.Infrastructure.Data;
// Overview of what is checked in this file:
// 1. Customer registration and purchase using the generated loyalty card.
// 2. Manager card blocking and rejection of checkout with a blocked card.
// 3. Cashier export denial and Manager import of a replacement card for the same customer.
// 4. Bonus redemption and accrual on the replacement card without losing the existing balance.
// 5. JSON export of committed records and audit attribution to the correct employee.

// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CoreServiceWorkflowTests" --logger "console;verbosity=detailed"

using System.Text.Json;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Tests the interaction of all three transactional Core services against one migrated SQLite database.
public sealed class CoreServiceWorkflowTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // END-TO-END CORE WORKFLOW (Customer, checkout, import, export and audit)
    // ==========================================

    [Fact]
    public async Task CustomerPurchaseAndDataTransfer_ShareCommittedStateAndRespectRoles()
    {
        using EfTestDatabase database = new();
        string importPath = Path.ChangeExtension(database.DatabasePath, ".import.json");
        string exportPath = Path.ChangeExtension(database.DatabasePath, ".export.json");

        try
        {
            // Create a migrated database with exactly the reference records needed for this scenario.
            CustomerCategory basic = new("Basic");
            Drink espresso = new("Espresso", 2.50m, "Coffee");
            Employee cashier = new("Test Cashier", UserRole.Cashier, "unused-test-hash");
            Employee manager = new("Test Manager", UserRole.Manager, "unused-test-hash");

            await using (var context = database.Factory.CreateDbContext())
            {
                await context.Database.MigrateAsync();
                context.Categories.Add(basic);
                context.Drinks.Add(espresso);
                context.Employees.AddRange(cashier, manager);
                await context.SaveChangesAsync();
            }

            // All services share the same factory and session, but use short-lived contexts.
            var factory = database.Factory;
            CustomerRepository customers = new(factory);
            CardRepository cards = new(factory);
            DrinkRepository drinks = new(factory);
            PurchaseRepository purchases = new(factory);
            LogRepository logs = new(factory);

            EmployeeSession session = new();
            LogService logService = new(logs, session);
            AuthService auth = new(new EmployeeRepository(factory), logService, session);
            CustomerService customerService = new(customers, cards, new CategoryRepository(factory),
                auth, logService, new EfTransactionFactory(factory));
            PurchaseService purchaseService = new(purchases, new PurchaseItemRepository(factory),
                new UserDrinkRepository(factory), drinks, cards, customers, new BonusService(),
                auth, logService, new EfTransactionFactory(factory));
            DataTransferService transferService = new(drinks, customers, cards, purchases,
                logs, auth, logService, new EfTransactionFactory(factory), new CategoryRepository(factory));

            // Cashier registers a new customer and performs the first purchase.
            session.SetCurrentEmployee(cashier);
            var registration = await customerService.RegisterCustomerAsync("Workflow Customer");
            Assert.True(registration.IsSuccess, registration.ErrorMessage);
            LoyaltyCard original = Assert.IsType<LoyaltyCard>(registration.Value);

            var first = await purchaseService.ProcessPurchaseAsync(
                new PurchaseRequest(cashier.Id, [new CartItem(espresso, 2)], cardId: original.Id));
            Assert.True(first.IsSuccess, first.ErrorMessage);
            Assert.Equal(5.00m, first.TotalAmount);
            Assert.Equal(25, first.BonusesEarned);
            Assert.Equal(25, first.UpdatedBonusBalance);

            // Manager blocks the original card; a later Cashier checkout must see the committed status.
            session.SetCurrentEmployee(manager);
            var blocked = await customerService.SetCardActiveStatusAsync(original.Id, false);
            Assert.True(blocked.IsSuccess, blocked.ErrorMessage);

            session.SetCurrentEmployee(cashier);
            var rejected = await purchaseService.ProcessPurchaseAsync(
                new PurchaseRequest(cashier.Id, [new CartItem(espresso, 1)], cardId: original.Id));
            Assert.False(rejected.IsSuccess);
            Assert.Equal("CARD_INACTIVE", rejected.ErrorCode);
            Assert.Equal(CoreResources.BonusCardInactive, rejected.ErrorMessage);

            var deniedExport = await transferService.ExportToJsonAsync(exportPath);
            Assert.False(deniedExport.IsSuccess);
            Assert.Equal("ACCESS_DENIED", deniedExport.ErrorCode);
            Assert.False(File.Exists(exportPath));

            // Manager imports another card for the existing customer, not a duplicate profile.
            session.SetCurrentEmployee(manager);
            DataTransferPayloadDto import = new()
            {
                Cards = [new CardTransferDto { CustomerId = original.CustomerId, IsActive = true }]
            };
            await File.WriteAllTextAsync(importPath, JsonSerializer.Serialize(import));

            var imported = await transferService.ImportFromJsonAsync(importPath);
            Assert.True(imported.IsSuccess, imported.ErrorMessage);
            Assert.Equal(1, imported.Value);
            LoyaltyCard replacement = Assert.Single(await cards.GetByCustomerIdAsync(original.CustomerId),
                card => card.Id != original.Id);
            Assert.True(replacement.IsActive);

            // The replacement card retains the customer balance and uses the existing bonus formulas.
            session.SetCurrentEmployee(cashier);
            var second = await purchaseService.ProcessPurchaseAsync(
                new PurchaseRequest(cashier.Id, [new CartItem(espresso, 1)],
                    bonusesToSpend: 10, cardId: replacement.Id));
            Assert.True(second.IsSuccess, second.ErrorMessage);
            Assert.Equal(2.40m, second.TotalAmount);
            Assert.Equal(10, second.BonusesSpent);
            Assert.Equal(12, second.BonusesEarned);
            Assert.Equal(27, second.UpdatedBonusBalance);

            // Verify persisted receipt history, both cards, counters and customer balance.
            await using var saved = factory.CreateDbContext();
            Customer customer = await saved.Customers.AsNoTracking().SingleAsync();
            Assert.Equal(original.CustomerId, customer.Id);
            Assert.Equal(basic.Id, customer.CategoryId);
            Assert.Equal(27, customer.BonusBalance);
            Assert.Equal(2, await saved.Cards.CountAsync());
            Assert.False((await saved.Cards.SingleAsync(c => c.Id == original.Id)).IsActive);
            var receipts = await saved.Purchases.AsNoTracking().ToListAsync();
            Assert.Equal(2, receipts.Count);
            Assert.Contains(receipts, p => p.Id == first.PurchaseId && p.CardId == original.Id);
            Assert.Contains(receipts, p => p.Id == second.PurchaseId && p.CardId == replacement.Id);
            Assert.Equal(2, await saved.PurchaseItems.CountAsync());
            var counters = await saved.UserDrinks.AsNoTracking().ToListAsync();
            Assert.Equal(2, counters.Count);
            Assert.Contains(counters, c => c.CardId == original.Id && c.DrinkId == espresso.Id && c.Quantity == 2);
            Assert.Contains(counters, c => c.CardId == replacement.Id && c.DrinkId == espresso.Id && c.Quantity == 1);

            // Manager exports the committed state, including receipts and audit history.
            session.SetCurrentEmployee(manager);
            var exported = await transferService.ExportToJsonAsync(exportPath);
            Assert.True(exported.IsSuccess, exported.ErrorMessage);
            var payload = JsonSerializer.Deserialize<DataTransferPayloadDto>(await File.ReadAllTextAsync(exportPath));
            Assert.NotNull(payload);
            Assert.Equal("1.0", payload.Version);
            Assert.Single(payload.Customers);
            Assert.Equal(27, payload.Customers[0].BonusBalance);
            Assert.Equal(2, payload.Cards.Count);
            Assert.Equal(2, payload.Purchases.Count);
            Assert.Equal(payload.Drinks.Count + payload.Customers.Count + payload.Cards.Count +
                payload.Purchases.Count + payload.Logs.Count, exported.Value);

            // Audit actors must match the employee performing each operation.
            var audit = await logs.GetAllAsync();
            Assert.Contains(audit, l => l.ActionType == "LogCustomerRegistered" &&
                l.EmployeeId == cashier.Id && l.ObjectId == customer.Id);
            Assert.Contains(audit, l => l.ActionType == "LogCardBlocked" &&
                l.EmployeeId == manager.Id && l.ObjectId == original.Id);
            Assert.Equal(2, audit.Count(l => l.ActionType == "LogPurchase"));
            Assert.Contains(audit, l => l.ActionType == "LogPurchase" &&
                l.EmployeeId == cashier.Id && l.ObjectId == first.PurchaseId);
            Assert.Contains(audit, l => l.ActionType == "LogPurchase" &&
                l.EmployeeId == cashier.Id && l.ObjectId == second.PurchaseId);
            Assert.Contains(audit, l => l.ActionType == "ErrorPurchaseFailed" && l.EmployeeId == cashier.Id);
            Assert.Contains(audit, l => l.ActionType == "ErrorAccessDenied" && l.EmployeeId == cashier.Id);
            Assert.Contains(audit, l => l.ActionType == "LogImportJson" && l.EmployeeId == manager.Id);
            Assert.Contains(audit, l => l.ActionType == "LogExportJson" && l.EmployeeId == manager.Id);

            _output.WriteLine(TestReportTableBuilder.Build("Integrated Core Service Workflow Check",
            [
                ("Registered customer / card", $"{customer.Id} / {original.Id}", "CREATED OK"),
                ("First payable / earned", $"{first.TotalAmount:F2} / {first.BonusesEarned}", "5.00 / 25 OK"),
                ("Blocked card checkout", rejected.ErrorCode!, "REJECTED OK"),
                ("Cashier export", deniedExport.ErrorCode!, "DENIED OK"),
                ("Imported card / owner", $"{replacement.Id} / {replacement.CustomerId}", "MATCHED OK"),
                ("Second payable / spent / earned", $"{second.TotalAmount:F2} / 10 / 12", "2.40 / 10 / 12 OK"),
                ("Final bonus balance", customer.BonusBalance.ToString(), "27 OK"),
                ("Receipts / items / counters", $"{receipts.Count} / 2 / {counters.Count}", "PERSISTED OK"),
                ("Manager export records", exported.Value.ToString(), "EXPORTED OK"),
                ("Audit entries", audit.Count.ToString(), "ACTORS MATCHED OK")
            ]));
        }
        finally
        {
            if (File.Exists(importPath)) File.Delete(importPath);
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }
    }
}
