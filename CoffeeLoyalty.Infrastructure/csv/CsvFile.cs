using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeeLoyalty.Core.Interfaces.Services;
using Microsoft.VisualBasic.FileIO;
using R = CoffeeLoyalty.Core.resources.CoreResources;

namespace CoffeeLoyalty.Infrastructure.Csv;

internal sealed record CsvRow(long Number, string[] Cells)
{
    public CsvValidationException Error(string reason) =>
        new(string.Format(R.CsvRowError, Number, reason));
}

internal static class CsvFile
{
    internal static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    internal static string Number(decimal value) => value.ToString("0.00##########################", Culture).Replace('.', ',');
    internal static string Id(int? value) => value?.ToString(Culture) ?? "";
    internal static string Flag(bool value) => value ? "1" : "0";
    internal static string Version(string[] values) =>
        "v" + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values)));

    internal static string Header(CsvCategory category) => category switch
    {
        CsvCategory.Drinks => "Id;DrinkName;DrinkType;DrinkPrice;IsActive;Version",
        CsvCategory.Customers => "Id;CustomerName;BirthDate;CategoryId;IsActive;BonusBalance;Version",
        CsvCategory.LoyaltyCards => "Id;CustomerId;IsActive;Version",
        CsvCategory.Purchases => "PurchaseId;TimeStampUtc;CardId;EmployeeId;TotalAmount;BonusesSpent;BonusesEarned;ItemId;DrinkId;Quantity;UnitPrice",
        CsvCategory.AuditLogs => "Id;TimeStampUtc;EmployeeId;ObjectType;ObjectId;ActionType;Description",
        _ => throw new CsvValidationException(R.CsvInvalidHeader)
    };

    internal static string CheckPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new CsvValidationException(R.CsvExtension);
        return Path.GetFullPath(path);
    }

    // Prefix risky text and escape an existing prefix so a round trip preserves literal apostrophes.
    private static bool Sensitive(string text) => text.TrimStart() is ['=', ..] or ['+', ..] or ['-', ..] or ['@', ..]
        || text is ['\t', ..] or ['\r', ..] or ['\n', ..] or ['\'', ..];

    private static string Encode(string text)
    {
        if (Sensitive(text)) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    internal static string Decode(string text) =>
        text.StartsWith('\'') && Sensitive(text[1..]) ? text[1..] : text;

    internal static async Task WriteAsync(string path, CsvCategory category, List<string[]> rows,
        Action checkSession, CancellationToken token)
    {
        string target = CheckPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (stream)
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(true)) { NewLine = "\r\n" })
            {
                await writer.WriteLineAsync(Header(category));
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    await writer.WriteLineAsync(string.Join(";", row.Select(Encode)));
                }
            }
            token.ThrowIfCancellationRequested();
            checkSession();
            File.Move(temporary, target, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static (string Fingerprint, List<CsvRow> Rows) Read(CsvCategory category, string path, CancellationToken token)
    {
        string content;
        try { content = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(CheckPath(path))).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new CsvValidationException(R.CsvEncoding); }
        var rows = new List<CsvRow>();
        var header = Header(category).Split(';');
        using var parser = new TextFieldParser(new StringReader(content))
        {
            TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false
        };
        parser.SetDelimiters(content.Split('\n', 2)[0].Contains(';') ? ";" : ",");
        try
        {
            var names = parser.ReadFields();
            if (names == null || !names.Select(n => n.Trim()).SequenceEqual(header, StringComparer.OrdinalIgnoreCase))
                throw new CsvValidationException(string.Format(R.CsvRowError, 1, R.CsvInvalidHeader + " " + Header(category)));
            while (!parser.EndOfData)
            {
                token.ThrowIfCancellationRequested();
                long line = parser.LineNumber;
                var cells = parser.ReadFields();
                if (cells == null) break;
                if (cells.All(string.IsNullOrWhiteSpace)) continue;
                var row = new CsvRow(line, cells.Select(c => Decode(c).Trim()).ToArray());
                if (cells.Length != header.Length) throw row.Error(R.CsvColumns);
                rows.Add(row);
            }
        }
        catch (MalformedLineException ex)
        {
            throw new CsvValidationException(string.Format(R.CsvRowError, ex.LineNumber, R.CsvMalformed));
        }
        if (rows.Count == 0) throw new CsvValidationException(R.CsvEmpty);
        return (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))), rows);
    }
}
