// Overview of what is checked in this file:
// 1. Commit persists customer and card records together.
// 2. Explicit rollback and disposal both undo the complete transaction.
// 3. A cancelled transaction request does not prevent later transactions.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~EfTransactionFactoryTests" --logger "console;verbosity=detailed"

using System.Data;
using CoffeeLoyalty.Core.Interfaces.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Infrastructure.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Tests the EF Core implementation through the database transaction interfaces.
public sealed class EfTransactionFactoryTests(ITestOutputHelper output)
{
    // ==========================================
    // TRANSACTION COMPLETION (Commit and rollback)
    // ==========================================

    [Theory]
    [InlineData("Commit", true)]
    [InlineData("Rollback", false)]
    [InlineData("Dispose", false)]
    public async Task TransactionCompletion_ControlsBothRepositoryWrites(
        string completion, bool expectedPersisted)
    {
        using EfTestDatabase database = new();
        new DatabaseInitializer(database.Factory, new SeedDataFactory()).Initialize();

        ITransactionFactory factory = new EfTransactionFactory(database.Factory);
        CustomerRepository customers = new(database.Factory);
        CardRepository cards = new(database.Factory);
        CategoryRepository categories = new(database.Factory);
        int categoryId = (await categories.GetAllAsync()).First().Id;

        int initialCustomers = (await customers.GetAllAsync()).Count;
        int initialCards = (await cards.GetAllAsync()).Count;
        int customerId;
        int cardId;

        // Both repositories participate in the same transaction.
        await using (IDatabaseTransaction transaction =
            await factory.BeginAsync(isolationLevel: IsolationLevel.Serializable))
        {
            customerId = await customers.AddAsync(
                new Customer(categoryId, "Transaction test customer"),
                transaction.RepositoryTransaction);
            cardId = await cards.AddAsync(
                new LoyaltyCard(customerId),
                transaction.RepositoryTransaction);

            Assert.True(customerId > 0);
            Assert.True(cardId > 0);

            if (completion == "Commit")
                await transaction.CommitAsync();
            else if (completion == "Rollback")
                await transaction.RollbackAsync();

            // The Dispose case deliberately leaves the transaction uncommitted.
        }

        // Read from new repository contexts after the transaction closes.
        Customer? savedCustomer = await customers.GetByIdAsync(customerId);
        LoyaltyCard? savedCard = await cards.GetByIdAsync(cardId);
        int finalCustomers = (await customers.GetAllAsync()).Count;
        int finalCards = (await cards.GetAllAsync()).Count;
        int expectedIncrease = expectedPersisted ? 1 : 0;

        Assert.Equal(expectedPersisted, savedCustomer is not null);
        Assert.Equal(expectedPersisted, savedCard is not null);
        Assert.Equal(initialCustomers + expectedIncrease, finalCustomers);
        Assert.Equal(initialCards + expectedIncrease, finalCards);
        if (expectedPersisted)
            Assert.Equal(customerId, savedCard!.CustomerId);

        output.WriteLine(TestReportTableBuilder.Build(
            $"Transaction Completion: {completion}",
            [
                ("Generated customer ID", customerId.ToString(), "CREATED OK"),
                ("Generated card ID", cardId.ToString(), "CREATED OK"),
                ("Customer persisted", (savedCustomer is not null).ToString(), expectedPersisted ? "COMMITTED OK" : "ROLLED BACK OK"),
                ("Card persisted", (savedCard is not null).ToString(), expectedPersisted ? "COMMITTED OK" : "ROLLED BACK OK"),
                ("Customer count", $"{initialCustomers} -> {finalCustomers}", "EXPECTED OK"),
                ("Card count", $"{initialCards} -> {finalCards}", "EXPECTED OK")
            ]));
    }

    // ==========================================
    // CANCELLATION (Reject a cancelled request and recover)
    // ==========================================

    [Fact]
    public async Task CancelledBegin_DoesNotPreventNextTransaction()
    {
        using EfTestDatabase database = new();
        new DatabaseInitializer(database.Factory, new SeedDataFactory()).Initialize();

        ITransactionFactory factory = new EfTransactionFactory(database.Factory);
        CustomerRepository customers = new(database.Factory);
        CategoryRepository categories = new(database.Factory);
        int categoryId = (await categories.GetAllAsync()).First().Id;
        int originalCount = (await customers.GetAllAsync()).Count;

        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Exception exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => factory.BeginAsync(cancellation.Token));

        int countAfterCancellation = (await customers.GetAllAsync()).Count;
        Assert.Equal(originalCount, countAfterCancellation);

        int customerId;

        // A fresh transaction must still be able to write and commit.
        await using (IDatabaseTransaction transaction = await factory.BeginAsync())
        {
            customerId = await customers.AddAsync(
                new Customer(categoryId, "Customer after cancellation"),
                transaction.RepositoryTransaction);
            await transaction.CommitAsync();
        }

        Customer? saved = await customers.GetByIdAsync(customerId);
        int finalCount = (await customers.GetAllAsync()).Count;

        Assert.NotNull(saved);
        Assert.Equal(originalCount + 1, finalCount);

        output.WriteLine(TestReportTableBuilder.Build(
            "Cancelled Transaction Request",
            [
                ("Cancellation exception", exception.GetType().Name, "CANCELLED OK"),
                ("Count after cancellation", countAfterCancellation.ToString(), "UNCHANGED OK"),
                ("Next transaction", customerId.ToString(), "COMMITTED OK"),
                ("Final customer count", finalCount.ToString(), "EXPECTED OK")
            ]));
    }
}
