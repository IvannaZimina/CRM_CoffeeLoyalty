using System.Globalization;
using System.Diagnostics;
using CoffeeLoyalty.Core.Interfaces.Data;
using CoffeeLoyalty.Core.resources;
using System.Data.Common;
using System.Data;
using System.Text.Json;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Validation;

namespace CoffeeLoyalty.Core.Services;

// Service class that handles exporting data to JSON, validating import files, and importing records into repositories.
public class DataTransferService : IDataTransferService
{
    // ==========================================
    // CONFIGURATION (Payload version, serialization and dependencies)
    // ==========================================

    // Expected JSON payload schema version supported by this service.
    private const string SupportedPayloadVersion = "1.0";

    // Object category name passed to ILogService for all audit and error entries produced by this service.
    private const string LogObjectType = "DataTransfer";

    // Shared JSON serializer settings: pretty-printed output and case-insensitive property matching on read.
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly IDrinkRepository _drinkRepository;
    private readonly ICustomerRepository _customerRepository;
    private readonly ICardRepository _cardRepository;
    private readonly IPurchaseRepository _purchaseRepository;
    private readonly ILogRepository _logRepository;
    private readonly IAuthService _authService;
    private readonly ILogService _logService;
    private readonly ITransactionFactory _transactionFactory;
    private readonly ICategoryRepository _categoryRepository;

    public DataTransferService(
        IDrinkRepository drinkRepository,
        ICustomerRepository customerRepository,
        ICardRepository cardRepository,
        IPurchaseRepository purchaseRepository,
        ILogRepository logRepository,
        IAuthService authService,
        ILogService logService,
        ITransactionFactory transactionFactory,
        ICategoryRepository categoryRepository)
    {
        _drinkRepository = drinkRepository ?? throw new ArgumentNullException(nameof(drinkRepository));
        _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
        _cardRepository = cardRepository ?? throw new ArgumentNullException(nameof(cardRepository));
        _purchaseRepository = purchaseRepository ?? throw new ArgumentNullException(nameof(purchaseRepository));
        _logRepository = logRepository ?? throw new ArgumentNullException(nameof(logRepository));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _logService = logService ?? throw new ArgumentNullException(nameof(logService));
        _transactionFactory = transactionFactory ?? throw new ArgumentNullException(nameof(transactionFactory));
        _categoryRepository = categoryRepository ?? throw new ArgumentNullException(nameof(categoryRepository));
    }

    // ==========================================
    // JSON EXPORT (Manager access and serialization)
    // ==========================================

    // Exports all domain datasets (Drinks, Customers, Cards, Purchases, Logs) to a JSON file at filePath.
    public async Task<OperationResult<int>> ExportToJsonAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        OperationResult accessCheck = await EnsureManagerAccessAsync(
            nameof(ExportToJsonAsync),
            cancellationToken);

        if (!accessCheck.IsSuccess)
        {
            return OperationResult<int>.Failure(
                accessCheck.ErrorMessage ?? CoreResources.ErrorJsonTransferAccessDenied,
                accessCheck.ErrorCode);
        }

        OperationResult pathCheck = ValidateTargetFilePath(filePath, requireExistingFile: false);
        if (!pathCheck.IsSuccess)
        {
            await _logService.LogErrorAsync(
                objectType: LogObjectType,
                actionType: LogActionType.ErrorExportInvalidPath,
                description: pathCheck.ErrorMessage ?? CoreResources.ErrorJsonExportInvalidPath,
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult<int>.Failure(
                pathCheck.ErrorMessage ?? CoreResources.ErrorJsonExportInvalidPath,
                pathCheck.ErrorCode);
        }

        try
        {
            OperationResult<IReadOnlyList<Drink>> drinksResult =
                await _drinkRepository.GetAllAsync(cancellationToken);

            if (!drinksResult.IsSuccess)
            {
                return await FailExportRepositoryAsync("Drinks", cancellationToken);
            }

            OperationResult<IReadOnlyList<Purchase>> purchasesResult =
                await _purchaseRepository.GetAllAsync(cancellationToken);

            if (!purchasesResult.IsSuccess)
            {
                return await FailExportRepositoryAsync("Purchases", cancellationToken);
            }

            IReadOnlyList<Drink> drinks = drinksResult.Value ?? [];
            IReadOnlyList<Purchase> purchases = purchasesResult.Value ?? [];

            IReadOnlyList<Customer> customers = await _customerRepository.GetAllAsync(cancellationToken);
            IReadOnlyList<LoyaltyCard> cards = await _cardRepository.GetAllAsync(cancellationToken);
            IReadOnlyList<LogEntry> logs = await _logRepository.GetAllAsync(cancellationToken);

            DataTransferPayloadDto payload = new()
            {
                Version = SupportedPayloadVersion,
                ExportedAtUtc = DateTime.UtcNow,
                Drinks = drinks.Select(MapDrinkToDto).ToList(),
                Customers = customers.Select(MapCustomerToDto).ToList(),
                Cards = cards.Select(MapCardToDto).ToList(),
                Purchases = purchases.Select(MapPurchaseToDto).ToList(),
                Logs = logs.Select(MapLogToDto).ToList()
            };

            string? directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            await File.WriteAllTextAsync(filePath, json, cancellationToken);

            int exportedCount =
                payload.Drinks.Count +
                payload.Customers.Count +
                payload.Cards.Count +
                payload.Purchases.Count +
                payload.Logs.Count;

            await _logService.LogInfoAsync(
                objectType: LogObjectType,
                actionType: LogActionType.LogExportJson,
                description: string.Format(CoreResources.LogJsonExportCompleted, exportedCount, Path.GetFileName(filePath), payload.Drinks.Count,
                    payload.Customers.Count, payload.Cards.Count, payload.Purchases.Count, payload.Logs.Count),
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult<int>.Success(exportedCount);
        }
        catch (DbException ex)
        {
            Trace.TraceWarning("JSON export database: {0}", ex.GetType().Name);
            await _logService.LogErrorAsync(LogObjectType, LogActionType.ErrorExportJson,
                CoreResources.ErrorDatabaseConnection, null, cancellationToken);
            return OperationResult<int>.Failure(CoreResources.ErrorDatabaseConnection, "EXPORT_REPOSITORY_ERROR");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("JSON export: {0}", ex.GetType().Name);
            string message = CoreResources.ErrorJsonExportFailed;

            await _logService.LogErrorAsync(
                objectType: LogObjectType,
                actionType: LogActionType.ErrorExportJson,
                description: message,
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult<int>.Failure(message, "EXPORT_IO_ERROR");
        }
    }

    // ==========================================
    // IMPORT VALIDATION (Schema, fields, duplicates and references)
    // ==========================================

    // Validates an import JSON file (existence, syntax, schema version, fields, duplicates, references) without writing to DB.
    public async Task<OperationResult<IReadOnlyList<string>>> ValidateImportAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ValidatedImport> result = await ReadValidatedImportAsync(filePath, cancellationToken);
        return result.IsSuccess && result.Value is not null
            ? OperationResult<IReadOnlyList<string>>.Success(result.Value.Warnings)
            : OperationResult<IReadOnlyList<string>>.Failure(
                result.ErrorMessage ?? CoreResources.ErrorJsonImportPersistence, result.ErrorCode);
    }

    // The exact parsed payload and pre-existing customer IDs used for validation.
    private sealed record ValidatedImport(DataTransferPayloadDto Payload,
        IReadOnlyList<string> Warnings, HashSet<int> ExistingCustomerIds);

    private async Task<OperationResult<ValidatedImport>> ReadValidatedImportAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        OperationResult accessCheck = await EnsureManagerAccessAsync(
            nameof(ValidateImportAsync),
            cancellationToken);

        if (!accessCheck.IsSuccess)
        {
            return OperationResult<ValidatedImport>.Failure(
                accessCheck.ErrorMessage ?? CoreResources.ErrorJsonTransferAccessDenied,
                accessCheck.ErrorCode);
        }

        OperationResult pathCheck = ValidateTargetFilePath(filePath, requireExistingFile: true);
        if (!pathCheck.IsSuccess)
        {
            await _logService.LogErrorAsync(
                objectType: LogObjectType,
                actionType: LogActionType.ErrorImportValidation,
                description: pathCheck.ErrorMessage ?? CoreResources.ErrorJsonImportInvalidPath,
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult<ValidatedImport>.Failure(
                pathCheck.ErrorMessage ?? CoreResources.ErrorJsonImportInvalidPath,
                pathCheck.ErrorCode);
        }

        try
        {
            string content = await File.ReadAllTextAsync(filePath, cancellationToken);
            if (!ValidationHelper.HasText(content))
            {
                string emptyError = CoreResources.ErrorJsonImportEmpty;

                await _logService.LogErrorAsync(
                    objectType: LogObjectType,
                    actionType: LogActionType.ErrorImportValidation,
                    description: emptyError,
                    objectId: null,
                    cancellationToken: cancellationToken);

                return OperationResult<ValidatedImport>.Failure(emptyError, "INVALID_JSON");
            }

            DataTransferPayloadDto? payload = JsonSerializer.Deserialize<DataTransferPayloadDto>(
                content,
                SerializerOptions);

            if (payload is null)
            {
                string nullPayloadError = CoreResources.ErrorJsonImportInvalidPayload;

                await _logService.LogErrorAsync(
                    objectType: LogObjectType,
                    actionType: LogActionType.ErrorImportValidation,
                    description: nullPayloadError,
                    objectId: null,
                    cancellationToken: cancellationToken);

                return OperationResult<ValidatedImport>.Failure(nullPayloadError, "INVALID_PAYLOAD");
            }

            List<string> errors = [];
            List<string> warnings = [];

            if (!string.Equals(payload.Version, SupportedPayloadVersion, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(string.Format(CoreResources.ErrorJsonImportVersion, payload.Version ?? "<null>", SupportedPayloadVersion));
            }

            List<DrinkTransferDto>? drinksList = payload.Drinks;
            List<CustomerTransferDto>? customersList = payload.Customers;
            List<CardTransferDto>? cardsList = payload.Cards;

            if (drinksList is null || customersList is null || cardsList is null)
            {
                errors.Add(CoreResources.ErrorJsonImportCollections);
            }

            if (errors.Count > 0)
            {
                string joinedSchemaErrors = string.Join(" ", errors);

                await _logService.LogErrorAsync(
                    objectType: LogObjectType,
                    actionType: LogActionType.ErrorImportValidation,
                    description: joinedSchemaErrors,
                    objectId: null,
                    cancellationToken: cancellationToken);

                return OperationResult<ValidatedImport>.Failure(joinedSchemaErrors, "SCHEMA_VALIDATION_FAILED");
            }

            OperationResult<IReadOnlyList<Drink>> existingDrinksResult =
                await _drinkRepository.GetAllAsync(cancellationToken);

            if (!existingDrinksResult.IsSuccess)
            {
                string readErr = CoreResources.ErrorJsonImportReadFailed;

                await _logService.LogErrorAsync(
                    objectType: LogObjectType,
                    actionType: LogActionType.ErrorImportValidation,
                    description: readErr,
                    objectId: null,
                    cancellationToken: cancellationToken);

                return OperationResult<ValidatedImport>.Failure(readErr, "REPOSITORY_READ_FAILED");
            }

            IReadOnlyList<Drink> existingDrinks = existingDrinksResult.Value ?? [];
            IReadOnlyList<Customer> existingCustomers = await _customerRepository.GetAllAsync(cancellationToken);
            IReadOnlyList<LoyaltyCard> existingCards = await _cardRepository.GetAllAsync(cancellationToken);

            // Validate category references against the destination database, not the source file.
            HashSet<int> existingCategoryIds = customersList!.Count == 0
                ? []
                : (await _categoryRepository.GetAllAsync(cancellationToken))
                    .Select(category => category.Id).ToHashSet();
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);

            HashSet<string> existingDrinkNames = existingDrinks
                .Select(d => d.DrinkName.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            HashSet<int> existingCustomerIds = existingCustomers
                .Select(c => c.Id)
                .ToHashSet();

            HashSet<int> existingCardIds = existingCards
                .Select(c => c.Id)
                .ToHashSet();

            HashSet<string> batchDrinkNames = new(StringComparer.OrdinalIgnoreCase);
            HashSet<int> batchCustomerIds = [];
            HashSet<int> batchCardIds = [];

            for (int i = 0; i < drinksList!.Count; i++)
            {
                DrinkTransferDto drink = drinksList[i];
                if (drink is null) { errors.Add(string.Format(CoreResources.ErrorJsonImportNullRecord, "Drinks", i)); continue; }

                if (!ValidationHelper.HasText(drink.DrinkName))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportFieldRequired, "Drinks", i, "DrinkName"));
                }
                else
                {
                    string normalizedName = drink.DrinkName!.Trim();

                    if (!batchDrinkNames.Add(normalizedName))
                    {
                        errors.Add(string.Format(CoreResources.ErrorJsonImportDuplicateDrink, i, normalizedName));
                    }

                    if (existingDrinkNames.Contains(normalizedName))
                    {
                        errors.Add(string.Format(CoreResources.ErrorJsonImportDrinkExists, i, normalizedName));
                    }
                }

                if (!drink.DrinkPrice.HasValue || !ValidationHelper.IsPositive(drink.DrinkPrice.Value))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportDrinkPrice, i));
                }

                if (!ValidationHelper.HasText(drink.DrinkType))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportFieldRequired, "Drinks", i, "DrinkType"));
                }
            }

            for (int i = 0; i < customersList!.Count; i++)
            {
                CustomerTransferDto customer = customersList[i];
                if (customer is null) { errors.Add(string.Format(CoreResources.ErrorJsonImportNullRecord, "Customers", i)); continue; }

                if (!ValidationHelper.HasText(customer.CustomerName))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportFieldRequired, "Customers", i, "CustomerName"));
                }

                if (!customer.CategoryId.HasValue || !ValidationHelper.IsPositive(customer.CategoryId.Value))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportCategoryId, i));
                }
                else if (!existingCategoryIds.Contains(customer.CategoryId.Value))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportCategoryNotFound,
                        i, customer.CategoryId.Value));
                }

                // Match regular customer registration: birth date is optional, but cannot be in the future.
                if (customer.BirthDate.HasValue && customer.BirthDate.Value > today)
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportBirthDateFuture, i));
                }

                if (customer.BonusBalance.HasValue && !ValidationHelper.IsNonNegative(customer.BonusBalance.Value))
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportBonusBalance, i));
                }

                if (customer.Id.HasValue)
                {
                    if (!ValidationHelper.IsPositive(customer.Id.Value))
                    {
                        errors.Add(string.Format(CoreResources.ErrorJsonImportIdPositive, "Customers", i));
                    }
                    else
                    {
                        if (!batchCustomerIds.Add(customer.Id.Value))
                        {
                            errors.Add(string.Format(CoreResources.ErrorJsonImportDuplicateId, "Customers", i, customer.Id.Value));
                        }

                        if (existingCustomerIds.Contains(customer.Id.Value))
                        {
                            errors.Add(string.Format(CoreResources.ErrorJsonImportIdExists, "Customers", i, "Customer", customer.Id.Value));
                        }
                    }
                }
            }

            for (int i = 0; i < cardsList!.Count; i++)
            {
                CardTransferDto card = cardsList[i];
                if (card is null) { errors.Add(string.Format(CoreResources.ErrorJsonImportNullRecord, "Cards", i)); continue; }
                bool hasValidCustomerRef = false;

                if (card.CustomerId.HasValue && ValidationHelper.IsPositive(card.CustomerId.Value))
                {
                    if (existingCustomerIds.Contains(card.CustomerId.Value) || batchCustomerIds.Contains(card.CustomerId.Value))
                    {
                        hasValidCustomerRef = true;
                    }
                }

                if (!hasValidCustomerRef)
                {
                    errors.Add(string.Format(CoreResources.ErrorJsonImportCardCustomer, i, card.CustomerId?.ToString(CultureInfo.InvariantCulture) ?? "<null>"));
                }

                if (card.Id.HasValue)
                {
                    if (!ValidationHelper.IsPositive(card.Id.Value))
                    {
                        errors.Add(string.Format(CoreResources.ErrorJsonImportIdPositive, "Cards", i));
                    }
                    else
                    {
                        if (!batchCardIds.Add(card.Id.Value))
                        {
                            errors.Add(string.Format(CoreResources.ErrorJsonImportDuplicateId, "Cards", i, card.Id.Value));
                        }

                        if (existingCardIds.Contains(card.Id.Value))
                        {
                            errors.Add(string.Format(CoreResources.ErrorJsonImportIdExists, "Cards", i, "Card", card.Id.Value));
                        }
                    }
                }
            }

            if ((payload.Purchases?.Count ?? 0) > 0 || (payload.Logs?.Count ?? 0) > 0)
            {
                warnings.Add(CoreResources.WarningJsonImportIgnoredHistory);
            }

            if (errors.Count > 0)
            {
                string combinedErrors = string.Join(" ", errors);

                await _logService.LogErrorAsync(
                    objectType: LogObjectType,
                    actionType: LogActionType.ErrorImportValidation,
                    description: string.Format(CoreResources.LogJsonImportValidationFailed, Path.GetFileName(filePath), combinedErrors),
                    objectId: null,
                    cancellationToken: cancellationToken);

                return OperationResult<ValidatedImport>.Failure(combinedErrors, "VALIDATION_FAILED");
            }

            return OperationResult<ValidatedImport>.Success(new(payload, warnings.AsReadOnly(), existingCustomerIds));
        }
        catch (DbException ex)
        {
            Trace.TraceWarning("JSON import validation database: {0}", ex.GetType().Name);
            await _logService.LogErrorAsync(LogObjectType, LogActionType.ErrorImportValidation,
                CoreResources.ErrorDatabaseConnection, null, cancellationToken);
            return OperationResult<ValidatedImport>.Failure(CoreResources.ErrorDatabaseConnection, "REPOSITORY_READ_FAILED");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("JSON import validation: {0}", ex.GetType().Name);
            string message = CoreResources.ErrorJsonImportReadFailed;

            await _logService.LogErrorAsync(
                objectType: LogObjectType,
                actionType: LogActionType.ErrorImportValidation,
                description: message,
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult<ValidatedImport>.Failure(message, "IMPORT_READ_ERROR");
        }
    }

    // ==========================================
    // JSON IMPORT (Atomic persistence and customer ID mapping)
    // ==========================================

    // Imports the exact validated payload using one mandatory database transaction.
    public async Task<OperationResult<int>> ImportFromJsonAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OperationResult accessCheck = await EnsureManagerAccessAsync(
            nameof(ImportFromJsonAsync), cancellationToken);
        if (accessCheck.IsFailure)
            return OperationResult<int>.Failure(accessCheck.ErrorMessage!, accessCheck.ErrorCode);

        int importedCount = 0;
        DataTransferPayloadDto payload;
        try
        {
            OperationResult<ValidatedImport> validation = await ReadValidatedImportAsync(filePath, cancellationToken);
            if (validation.IsFailure || validation.Value is null)
                return OperationResult<int>.Failure(
                    validation.ErrorMessage ?? CoreResources.ErrorJsonImportPersistence, validation.ErrorCode);

            payload = validation.Value.Payload;
            HashSet<int> existingCustomerIds = validation.Value.ExistingCustomerIds;
            Dictionary<int, int> customerIdMap = [];

            // Disposing an uncommitted transaction rolls back all inserts, including cancellation.
            await using (var transaction = await _transactionFactory.BeginAsync(cancellationToken, IsolationLevel.Serializable))
            {
                // All repository writes enlist in the shared transaction.
                var sharedTransaction = transaction.RepositoryTransaction;

                foreach (DrinkTransferDto dto in payload.Drinks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Drink drink = new(dto.DrinkName!.Trim(), dto.DrinkPrice!.Value,
                        dto.DrinkType!.Trim(), dto.IsActive ?? true, dto.DrinkImageLink);
                    OperationResult<Drink> added = await _drinkRepository.AddAsync(drink, sharedTransaction, cancellationToken);
                    if (added.IsFailure || added.Value is null || added.Value.Id <= 0)
                        throw new InvalidOperationException(added.ErrorMessage);
                    importedCount++;
                }

                foreach (CustomerTransferDto dto in payload.Customers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Customer customer = new(categoryId: dto.CategoryId!.Value,
                        customerName: dto.CustomerName!.Trim(), bonusBalance: dto.BonusBalance ?? 0,
                        birthDate: dto.BirthDate, isActive: dto.IsActive ?? true,
                        timeStamp: dto.TimeStamp ?? DateTime.UtcNow);
                    int id = await _customerRepository.AddAsync(customer, sharedTransaction, cancellationToken);
                    if (id <= 0) throw new InvalidOperationException();
                    if (dto.Id.HasValue) customerIdMap.Add(dto.Id.Value, id);
                    importedCount++;
                }

                // Only resolve references to customers that existed before import or were mapped in this batch.
                // Do not query a separate connection for uncommitted customer rows.
                // Insert all explicitly numbered cards first so generated IDs cannot take their numbers.
                foreach (CardTransferDto dto in payload.Cards.OrderByDescending(card => card.Id.HasValue))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int sourceId = dto.CustomerId!.Value;
                    if (!customerIdMap.TryGetValue(sourceId, out int customerId))
                    {
                        if (!existingCustomerIds.Contains(sourceId)) throw new InvalidOperationException();
                        customerId = sourceId;
                    }
                    LoyaltyCard card = new(customerId, dto.IsActive ?? true);
                    int id = dto.Id is int explicitId
                        ? await _cardRepository.AddWithExplicitIdAsync(card, explicitId, sharedTransaction, cancellationToken)
                        : await _cardRepository.AddAsync(card, sharedTransaction, cancellationToken);

                    // Treat a repository that does not honor the explicit ID as an import failure.
                    if (id <= 0 || (dto.Id.HasValue && id != dto.Id.Value))
                        throw new InvalidOperationException();
                    importedCount++;
                }

                cancellationToken.ThrowIfCancellationRequested();
                // Finish commit once the final cancellation check has passed.
                await transaction.CommitAsync(CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await AuditImportAsync(true, LogActionType.ErrorImportCancelled, CoreResources.LogJsonImportCancelled);
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(ex.GetType().Name);
            await AuditImportAsync(true, LogActionType.ErrorImportJson, CoreResources.ErrorJsonImportPersistence);
            return OperationResult<int>.Failure(CoreResources.ErrorJsonImportPersistence, "IMPORT_PERSISTENCE_ERROR");
        }

        // Log after the transaction closes. Audit failure cannot undo or misreport a committed import.
        await AuditImportAsync(false, LogActionType.LogImportJson, string.Format(CultureInfo.InvariantCulture,
            CoreResources.LogJsonImportCompleted, importedCount, Path.GetFileName(filePath),
            payload.Drinks.Count, payload.Customers.Count, payload.Cards.Count));
        return OperationResult<int>.Success(importedCount);
    }

    // ==========================================
    // AUDIT (Best-effort import logging and export failure reporting)
    // ==========================================

    private async Task AuditImportAsync(bool error, LogActionType action, string message)
    {
        try
        {
            OperationResult result = error
                ? await _logService.LogErrorAsync(LogObjectType, action, message, null, CancellationToken.None)
                : await _logService.LogInfoAsync(LogObjectType, action, message, null, CancellationToken.None);
            if (result.IsFailure) Trace.TraceWarning(CoreResources.ErrorJsonImportAuditFailed);
        }
        catch (Exception)
        {
            Trace.TraceWarning(CoreResources.ErrorJsonImportAuditFailed);
        }
    }

    private async Task<OperationResult<int>> FailExportRepositoryAsync(
        string sectionName,
        CancellationToken cancellationToken)
    {
        string message = string.Format(CoreResources.ErrorJsonExportRepository, sectionName);

        await _logService.LogErrorAsync(
            objectType: LogObjectType,
            actionType: LogActionType.ErrorExportJson,
            description: message,
            objectId: null,
            cancellationToken: cancellationToken);

        return OperationResult<int>.Failure(message, "EXPORT_REPOSITORY_ERROR");
    }



    // ==========================================
    // ACCESS AND PATH VALIDATION (Manager-only operations and JSON files)
    // ==========================================

    private async Task<OperationResult> EnsureManagerAccessAsync(
        string operationName,
        CancellationToken cancellationToken)
    {
        if (!_authService.IsAuthenticated || !_authService.HasPermission(UserRole.Manager))
        {
            string currentRoleText = _authService.CurrentRole?.ToString() ?? CoreResources.JsonTransferUnauthenticated;

            await _logService.LogErrorAsync(
                objectType: LogObjectType,
                actionType: LogActionType.ErrorAccessDenied,
                description: string.Format(CoreResources.LogJsonTransferAccessDenied, operationName, UserRole.Manager, currentRoleText),
                objectId: null,
                cancellationToken: cancellationToken);

            return OperationResult.Failure(
                CoreResources.ErrorJsonTransferAccessDenied,
                "ACCESS_DENIED");
        }

        return OperationResult.Success();
    }

    private static OperationResult ValidateTargetFilePath(string filePath, bool requireExistingFile)
    {
        if (!ValidationHelper.HasText(filePath))
        {
            return OperationResult.Failure(CoreResources.ErrorJsonPathEmpty, "INVALID_FILE_PATH");
        }

        if (filePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return OperationResult.Failure(CoreResources.ErrorJsonPathInvalidCharacters, "INVALID_FILE_PATH");
        }

        string extension = Path.GetExtension(filePath);
        if (!string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult.Failure(CoreResources.ErrorJsonFileExtension, "INVALID_FILE_EXTENSION");
        }

        if (requireExistingFile && !File.Exists(filePath))
        {
            return OperationResult.Failure(CoreResources.ErrorJsonFileNotFound, "FILE_NOT_FOUND");
        }

        return OperationResult.Success();
    }

    // ==========================================
    // DTO MAPPING (Preserve the existing JSON format)
    // ==========================================

    private static DrinkTransferDto MapDrinkToDto(Drink drink) => new()
    {
        Id = drink.Id,
        DrinkName = drink.DrinkName,
        DrinkPrice = drink.DrinkPrice,
        DrinkType = drink.DrinkType,
        IsActive = drink.IsActive,
        DrinkImageLink = drink.DrinkImageLink
    };

    private static CustomerTransferDto MapCustomerToDto(Customer customer) => new()
    {
        Id = customer.Id,
        CategoryId = customer.CategoryId,
        CustomerName = customer.CustomerName,
        BonusBalance = customer.BonusBalance,
        BirthDate = customer.BirthDate,
        IsActive = customer.IsActive,
        TimeStamp = customer.TimeStamp
    };

    private static CardTransferDto MapCardToDto(LoyaltyCard card) => new()
    {
        Id = card.Id,
        CustomerId = card.CustomerId,
        IsActive = card.IsActive
    };

    private static PurchaseTransferDto MapPurchaseToDto(Purchase purchase) => new()
    {
        Id = purchase.Id,
        CardId = purchase.CardId,
        EmployeeId = purchase.EmployeeId,
        TotalAmount = purchase.TotalAmount,
        BonusesSpent = purchase.BonusesSpent,
        BonusesEarned = purchase.BonusesEarned,
        TimeStamp = purchase.TimeStamp
    };

    private static LogTransferDto MapLogToDto(LogEntry log) => new()
    {
        Id = log.Id,
        ObjectId = log.ObjectId,
        EmployeeId = log.EmployeeId,
        ObjectType = log.ObjectType,
        ActionType = log.ActionType,
        Description = log.Description,
        TimeStamp = log.TimeStamp
    };
}
