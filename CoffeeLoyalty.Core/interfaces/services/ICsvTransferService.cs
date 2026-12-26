namespace CoffeeLoyalty.Core.Interfaces.Services;

public enum CsvCategory { Drinks, Customers, LoyaltyCards, Purchases, AuditLogs }

public sealed record CsvPreview(CsvCategory Category, string Fingerprint, int Added, int Updated, int Unchanged)
{
    public int Changes => Added + Updated;
}

public sealed class CsvValidationException(string message) : Exception(message) { }

public interface ICsvTransferService
{
    Task<int> ExportAsync(CsvCategory category, string path, CancellationToken token = default);
    Task<CsvPreview> PreviewAsync(CsvCategory category, string path, CancellationToken token = default);
    Task ImportAsync(CsvPreview confirmed, string path, CancellationToken token = default);
}
