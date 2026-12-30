using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualBasic.FileIO;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class StatementImportService(
    KanakkupillaDbContext db,
    ICurrentUserProvider currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    StatementImportPreviewStore? previewStore = null,
    DatabaseRequestConnection? databaseRequest = null) : IStatementImportService
{
    public const string SchemaVersion = "kanakkupilla-statement-csv-v1";

    public static bool IsSupportedSchemaVersion(string value)
        => value is SchemaVersion or OfxStatementParser.SgmlSchemaVersion or OfxStatementParser.XmlSchemaVersion;

    private const int MaximumFileBytes = 5 * 1024 * 1024;
    private const int MaximumRows = 10_000;
    private const int MaximumFileNameLength = 200;
    private const int MaximumReferenceLength = 120;
    private const int MaximumCategoryLength = 50;
    private const int MaximumNoteLength = 500;
    private const int MaximumTagCount = 20;
    private const int MaximumTagsSnapshotLength = 500;

    private static readonly string[] ExpectedHeaders =
    [
        "date",
        "reference",
        "type",
        "amount",
        "currency",
        "category",
        "note",
        "tags",
        "running_balance",
    ];

    private readonly StatementImportPreviewStore _previews = previewStore ?? new();

    public async Task<StatementImportPreviewDto> PreviewAsync(
        Stream source,
        string sourceFileName,
        StatementImportRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var generation = _previews.Generation;
        ValidateRequest(request);
        var fileName = NormalizeFileName(sourceFileName);
        var bytes = await ReadBoundedAsync(source, ct);
        var retained = false;
        try
        {
            var parsed = new ParsedStatement(
                request,
                Parse(bytes, request),
                SchemaVersion,
                StatementImportSourceFormat.KanakkupillaCsv,
                null,
                false);
            var preview = await BuildPreviewAsync(fileName, bytes, parsed, ct);

            var ownerId = await currentUser.GetUserIdAsync(ct)
                ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
            _previews.Store(preview.PreviewId, ownerId, generation, new PreviewState(fileName, bytes, parsed));
            retained = true;
            return preview;
        }
        finally
        {
            if (!retained)
                CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public async Task<StatementImportPreviewDto> PreviewOfxAsync(
        Stream source,
        string sourceFileName,
        Guid accountId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var generation = _previews.Generation;
        if (accountId == Guid.Empty)
            throw new ArgumentException("A statement account is required.", nameof(accountId));

        var fileName = NormalizeOfxFileName(sourceFileName);
        var bytes = await ReadBoundedAsync(source, ct);
        var retained = false;
        try
        {
            var ofx = OfxStatementParser.Parse(bytes);
            var request = new StatementImportRequest(
                accountId,
                ofx.PeriodStart,
                ofx.PeriodEnd,
                ofx.OpeningBalance,
                ofx.ClosingBalance);
            var rows = ofx.Transactions.Select((row, index) => CreateParsedRow(
                index + 2,
                accountId,
                row.SourceReference,
                row.TransactionDate,
                row.TransactionType,
                row.Amount,
                row.Currency,
                row.Category,
                row.Note,
                [],
                null)).ToList();
            var parsed = new ParsedStatement(
                request,
                rows,
                ofx.SchemaVersion,
                ofx.SourceFormat,
                ofx.SourceAccountDisplay,
                true);
            var preview = await BuildPreviewAsync(fileName, bytes, parsed, ct);

            var ownerId = await currentUser.GetUserIdAsync(ct)
                ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
            _previews.Store(preview.PreviewId, ownerId, generation, new PreviewState(fileName, bytes, parsed));
            retained = true;
            return preview;
        }
        finally
        {
            if (!retained)
                CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public async Task<StatementImportResultDto> CommitAsync(
        Guid previewId,
        CancellationToken ct = default)
    {
        var userId = await currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var stored = _previews.Take(previewId, userId)
            ?? throw new InvalidOperationException("The statement preview expired. Preview the file again before importing.");
        var state = stored.State;
        try
        {
            return await CommitPreviewAsync(previewId, stored, userId, ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(state.Bytes);
        }
    }

    private async Task<StatementImportResultDto> CommitPreviewAsync(
        Guid previewId,
        StatementImportPreviewStore.StoredPreview stored,
        Guid userId,
        CancellationToken ct)
    {
        var state = stored.State;
        // The final reconciliation and all writes belong to the same atomic UoW.
        StatementImportResultDto? result = null;
        await unitOfWork.ExecuteAsync(async transactionCt =>
        {
            if (!_previews.IsCurrentGeneration(stored.Generation))
                throw new InvalidOperationException("The statement preview expired. Preview the file again before importing.");
            var preview = await BuildPreviewAsync(
                state.FileName, state.Bytes, state.Statement, transactionCt, previewId);
            if (!preview.CanCommit)
                throw new InvalidOperationException(BuildCommitFailure(preview));
            var importedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            var statement = new StatementImport
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                AccountId = preview.AccountId,
                SourceFileName = preview.SourceFileName,
                ContentSha256 = preview.ContentSha256,
                SchemaVersion = preview.SchemaVersion,
                Currency = preview.Currency,
                PeriodStart = preview.PeriodStart,
                PeriodEnd = preview.PeriodEnd,
                OpeningBalance = preview.StatementOpeningBalance,
                ClosingBalance = preview.StatementClosingBalance,
                StatementCredits = preview.StatementCredits,
                StatementDebits = preview.StatementDebits,
                ImportedAtUtc = importedAtUtc,
            };

            var previewRows = preview.Rows.ToDictionary(row => row.RowNumber);
            foreach (var parsedRow in state.Statement.Rows)
            {
                var previewRow = previewRows[parsedRow.RowNumber];
                var transactionId = previewRow.MatchedTransactionId;
                if (previewRow.Resolution == StatementImportPreviewResolution.ImportNew)
                {
                    var transaction = CreateTransaction(state.Statement.Request.AccountId, parsedRow, importedAtUtc);
                    await AddTagsAsync(transaction, parsedRow.Tags, transactionCt);
                    db.Transactions.Add(transaction);
                    transactionId = transaction.Id;
                }

                if (!transactionId.HasValue)
                    throw new InvalidOperationException($"Statement row {parsedRow.RowNumber} has no reconciled transaction.");

                statement.Rows.Add(new StatementImportRow
                {
                    Id = Guid.NewGuid(),
                    StatementImportId = statement.Id,
                    AccountId = statement.AccountId,
                    TransactionId = transactionId.Value,
                    RowNumber = parsedRow.RowNumber,
                    SourceReference = parsedRow.SourceReference,
                    ReferenceKey = parsedRow.ReferenceKey,
                    DeduplicationKey = parsedRow.DeduplicationKey,
                    TransactionDate = parsedRow.TransactionDate,
                    TransactionType = parsedRow.TransactionType,
                    Amount = parsedRow.Amount,
                    Currency = parsedRow.Currency,
                    Category = parsedRow.Category,
                    Note = parsedRow.Note,
                    Tags = string.Join('|', parsedRow.Tags),
                    RunningBalance = parsedRow.RunningBalance,
                    Resolution = previewRow.Resolution switch
                    {
                        StatementImportPreviewResolution.ImportNew => StatementImportRowResolution.Imported,
                        StatementImportPreviewResolution.MatchExisting => StatementImportRowResolution.MatchedExisting,
                        StatementImportPreviewResolution.SkipDuplicate => StatementImportRowResolution.SkippedDuplicate,
                        _ => throw new InvalidOperationException($"Statement row {parsedRow.RowNumber} is unresolved."),
                    },
                    CreatedAtUtc = importedAtUtc,
                });
            }

            db.StatementImports.Add(statement);
            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);

            result = new StatementImportResultDto(
                statement.Id,
                preview.ImportCount,
                preview.MatchCount,
                preview.DuplicateCount,
                statement.ClosingBalance,
                statement.Currency,
                importedAtUtc);
        }, ct);
        return result ?? throw new InvalidOperationException("The statement import did not complete.");
    }

    private async Task<StatementImportPreviewDto> BuildPreviewAsync(
        string fileName,
        byte[] bytes,
        ParsedStatement statement,
        CancellationToken ct,
        Guid? previewId = null)
    {
        var request = statement.Request;
        var rows = statement.Rows;
        var userId = await currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var account = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == request.AccountId, ct)
            ?? throw new KeyNotFoundException($"Account {request.AccountId} not found.");
        if (account.UserId != userId)
            throw new UnauthorizedAccessException("The statement account does not belong to the current profile.");
        if (account.IsArchived)
            throw new InvalidOperationException("Statements can only be imported into an active account.");
        if (rows.Any(row => row.Currency != account.Currency))
            throw new InvalidDataException("Every statement row currency must match the selected account currency.");

        var contentHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var isPreviouslyImported = await db.StatementImports.AsNoTracking().AnyAsync(
            statement => statement.AccountId == account.Id && statement.ContentSha256 == contentHash,
            ct);

        var ledgerOpening = await GetLedgerBalanceAsync(account.Id, request.PeriodStart, inclusive: false, ct);
        var ledgerClosing = await GetLedgerBalanceAsync(account.Id, request.PeriodEnd, inclusive: true, ct);
        var existingRows = await db.StatementImportRows.AsNoTracking()
            .Where(row => row.AccountId == account.Id && rows.Select(item => item.ReferenceKey).Contains(row.ReferenceKey))
            .ToListAsync(ct);
        var existingTransactions = await db.Transactions.AsNoTracking()
            .Include(transaction => transaction.TransactionTags)
                .ThenInclude(link => link.Tag)
            .Include(transaction => transaction.StatementImportRows)
            .Where(transaction =>
                transaction.AccountId == account.Id &&
                transaction.TransactionDate >= request.PeriodStart &&
                transaction.TransactionDate <= request.PeriodEnd &&
                transaction.ReversalOfTransactionId == null &&
                transaction.ReversalTransaction == null &&
                !transaction.IsOpeningBalance &&
                !transaction.RecurringTransactionId.HasValue &&
                transaction.RecurringContribution == null &&
                transaction.SubscriptionRenewal == null &&
                transaction.LoanEmiServicingEvent == null &&
                (transaction.TransactionType == TransactionType.Income ||
                 transaction.TransactionType == TransactionType.Expense))
            .ToListAsync(ct);

        var previewRows = new List<StatementImportRowPreviewDto>(rows.Count);
        decimal newMovement = 0m;
        foreach (var row in rows)
        {
            var priorRows = existingRows.Where(item => item.ReferenceKey == row.ReferenceKey).ToList();
            if (priorRows.Count > 0)
            {
                var exact = priorRows.Where(item => item.DeduplicationKey == row.DeduplicationKey).ToList();
                if (exact.Count > 0 && exact.Select(item => item.TransactionId).Distinct().Count() == 1)
                {
                    previewRows.Add(ToPreview(
                        row,
                        StatementImportPreviewResolution.SkipDuplicate,
                        exact[0].TransactionId,
                        "Already reconciled from an earlier statement."));
                }
                else
                {
                    previewRows.Add(ToPreview(
                        row,
                        StatementImportPreviewResolution.Conflict,
                        null,
                        "This account already contains the same statement reference with different values."));
                }
                continue;
            }

            var candidates = existingTransactions.Where(transaction => IsExactMatch(transaction, row)).ToList();
            if (candidates.Count == 1 && candidates[0].StatementImportRows.Count == 0)
            {
                previewRows.Add(ToPreview(
                    row,
                    StatementImportPreviewResolution.MatchExisting,
                    candidates[0].Id,
                    "Matches one existing local transaction exactly."));
            }
            else if (candidates.Count == 0)
            {
                previewRows.Add(ToPreview(
                    row,
                    StatementImportPreviewResolution.ImportNew,
                    null,
                    statement.UsesFallbackCategories
                        ? "OFX has no canonical category; will create one local transaction using the visible fallback category."
                        : "Will create one canonical local transaction."));
                newMovement += SignedAmount(row.TransactionType, row.Amount);
            }
            else
            {
                previewRows.Add(ToPreview(
                    row,
                    StatementImportPreviewResolution.Conflict,
                    null,
                    "More than one existing transaction matches this row. Resolve the ledger ambiguity first."));
            }
        }

        var credits = rows.Where(row => row.TransactionType == TransactionType.Income).Sum(row => row.Amount);
        var debits = rows.Where(row => row.TransactionType == TransactionType.Expense).Sum(row => row.Amount);
        var errors = new List<string>();
        if (ledgerOpening != request.OpeningBalance)
            errors.Add("The local ledger opening balance does not match the statement opening balance.");
        if (ledgerClosing + newMovement != request.ClosingBalance)
            errors.Add("The projected local ledger closing balance does not match the statement closing balance.");
        if (previewRows.Any(row => row.Resolution == StatementImportPreviewResolution.Conflict))
            errors.Add("Resolve every conflicting statement row before import.");
        if (isPreviouslyImported)
            errors.Add("This exact file was already imported for the selected account.");

        return new StatementImportPreviewDto(
            previewId ?? Guid.NewGuid(),
            fileName,
            contentHash,
            statement.SchemaVersion,
            account.Id,
            account.Name,
            account.Currency,
            request.PeriodStart,
            request.PeriodEnd,
            request.OpeningBalance,
            request.ClosingBalance,
            credits,
            debits,
            ledgerOpening,
            ledgerClosing + newMovement,
            previewRows,
            errors,
            isPreviouslyImported)
        {
            SourceFormat = statement.SourceFormat,
            SourceAccountDisplay = statement.SourceAccountDisplay,
            UsesFallbackCategories = statement.UsesFallbackCategories,
        };
    }

    private async Task<decimal> GetLedgerBalanceAsync(
        Guid accountId,
        DateOnly boundary,
        bool inclusive,
        CancellationToken ct)
    {
        var entries = db.LedgerEntries.AsNoTracking().Where(entry =>
            entry.AccountId == accountId &&
            (inclusive
                ? entry.Transaction.TransactionDate <= boundary
                : entry.Transaction.TransactionDate < boundary));
        return await entries.SumAsync(
            entry => entry.Direction == LedgerDirection.Credit ? entry.Amount : -entry.Amount,
            ct);
    }

    private async Task AddTagsAsync(
        Transaction transaction,
        IReadOnlyList<string> names,
        CancellationToken ct)
    {
        foreach (var name in names)
        {
            var tag = db.Tags.Local.FirstOrDefault(
                item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            tag ??= await db.Tags.FirstOrDefaultAsync(
                item => item.Name.ToLower() == name.ToLower(),
                ct);
            if (tag is null)
            {
                tag = new Tag { Id = Guid.NewGuid(), Name = name };
                db.Tags.Add(tag);
            }

            transaction.TransactionTags.Add(new TransactionTag
            {
                TransactionId = transaction.Id,
                Tag = tag,
                TagId = tag.Id,
            });
        }
    }

    private static Transaction CreateTransaction(
        Guid accountId,
        ParsedRow row,
        DateTime createdAtUtc)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = row.Amount,
            Currency = row.Currency,
            TransactionType = row.TransactionType,
            Category = row.Category,
            Note = row.Note,
            TransactionDate = row.TransactionDate,
            CreatedAtUtc = createdAtUtc,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        return transaction;
    }

    private static StatementImportRowPreviewDto ToPreview(
        ParsedRow row,
        StatementImportPreviewResolution resolution,
        Guid? transactionId,
        string message)
        => new(
            row.RowNumber,
            row.SourceReference,
            row.TransactionDate,
            row.TransactionType,
            row.Amount,
            row.Currency,
            row.Category,
            row.Note,
            row.Tags,
            row.RunningBalance,
            resolution,
            transactionId,
            message);

    private static bool IsExactMatch(Transaction transaction, ParsedRow row)
    {
        var tags = transaction.TransactionTags
            .Select(link => link.Tag.Name)
            .Order(StringComparer.OrdinalIgnoreCase);
        return transaction.TransactionDate == row.TransactionDate &&
               transaction.TransactionType == row.TransactionType &&
               transaction.Amount == row.Amount &&
               transaction.Currency == row.Currency &&
               transaction.Category.Equals(row.Category, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(transaction.Note, row.Note, StringComparison.Ordinal) &&
               tags.SequenceEqual(row.Tags.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<ParsedRow> Parse(byte[] bytes, StatementImportRequest request)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var parser = new TextFieldParser(stream, new UTF8Encoding(false, true), detectEncoding: false)
            {
                TextFieldType = FieldType.Delimited,
                HasFieldsEnclosedInQuotes = true,
                TrimWhiteSpace = false,
            };
            parser.SetDelimiters(",");

            var headers = parser.ReadFields()
                ?? throw new InvalidDataException("The statement file is empty.");
            if (!headers.SequenceEqual(ExpectedHeaders, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"The CSV header must be exactly: {string.Join(',', ExpectedHeaders)}.");
            }

            var rows = new List<ParsedRow>();
            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rowNumber = 1;
            DateOnly? previousDate = null;
            while (!parser.EndOfData)
            {
                rowNumber++;
                if (rows.Count >= MaximumRows)
                    throw new InvalidDataException($"A statement cannot exceed {MaximumRows} rows.");

                var fields = parser.ReadFields()
                    ?? throw new InvalidDataException($"Statement row {rowNumber} is empty.");
                if (fields.Length != ExpectedHeaders.Length)
                    throw new InvalidDataException($"Statement row {rowNumber} must contain exactly {ExpectedHeaders.Length} fields.");

                var row = ParseRow(fields, rowNumber, request.AccountId);
                if (row.TransactionDate < request.PeriodStart || row.TransactionDate > request.PeriodEnd)
                    throw new InvalidDataException($"Statement row {rowNumber} is outside the declared period.");
                if (previousDate.HasValue && row.TransactionDate < previousDate.Value)
                    throw new InvalidDataException("Statement rows must be ordered from oldest to newest.");
                if (!references.Add(row.SourceReference))
                    throw new InvalidDataException($"Statement reference '{row.SourceReference}' appears more than once in the file.");
                previousDate = row.TransactionDate;
                rows.Add(row);
            }

            if (rows.Count == 0)
                throw new InvalidDataException("The statement must contain at least one transaction row.");

            var runningBalanceCount = rows.Count(row => row.RunningBalance.HasValue);
            if (runningBalanceCount != 0 && runningBalanceCount != rows.Count)
                throw new InvalidDataException("Running balance must be supplied for every row or left blank for every row.");

            var calculatedBalance = request.OpeningBalance;
            foreach (var row in rows)
            {
                calculatedBalance += SignedAmount(row.TransactionType, row.Amount);
                if (row.RunningBalance.HasValue && row.RunningBalance.Value != calculatedBalance)
                    throw new InvalidDataException($"Statement row {row.RowNumber} has an inconsistent running balance.");
            }
            if (calculatedBalance != request.ClosingBalance)
                throw new InvalidDataException("Statement opening balance plus row movement must equal the closing balance exactly.");

            return rows;
        }
        catch (MalformedLineException ex)
        {
            throw new InvalidDataException($"Malformed CSV near line {ex.LineNumber}.", ex);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("The statement must be valid UTF-8 text.", ex);
        }
    }

    private static ParsedRow ParseRow(string[] fields, int rowNumber, Guid accountId)
    {
        if (!DateOnly.TryParseExact(
                fields[0],
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            throw new InvalidDataException($"Statement row {rowNumber} has an invalid date.");
        }

        var reference = ValidateText(fields[1], MaximumReferenceLength, "reference", rowNumber);
        var type = fields[2].Trim().ToLowerInvariant() switch
        {
            "income" => TransactionType.Income,
            "expense" => TransactionType.Expense,
            _ => throw new InvalidDataException($"Statement row {rowNumber} type must be income or expense."),
        };
        var amount = ParseMoney(fields[3], "amount", rowNumber, requirePositive: true)
            ?? throw new InvalidDataException($"Statement row {rowNumber} amount is required.");
        if (!Enum.TryParse<Currency>(fields[4].Trim(), ignoreCase: true, out var currency) || !Enum.IsDefined(currency))
            throw new InvalidDataException($"Statement row {rowNumber} has an unknown currency.");

        var category = ValidateText(fields[5], MaximumCategoryLength, "category", rowNumber).ToLowerInvariant();
        if (!CategoryThemeConfig.GetTransactionCategoryKeys(type).Contains(category, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"Statement row {rowNumber} has an unsupported category.");
        var note = ValidateOptionalText(fields[6], MaximumNoteLength, "note", rowNumber);
        var tags = ParseTags(fields[7], rowNumber);
        var runningBalance = ParseMoney(fields[8], "running_balance", rowNumber, requirePositive: false);
        return CreateParsedRow(
            rowNumber,
            accountId,
            reference,
            date,
            type,
            amount,
            currency,
            category,
            note,
            tags,
            runningBalance);
    }

    private static ParsedRow CreateParsedRow(
        int rowNumber,
        Guid accountId,
        string reference,
        DateOnly date,
        TransactionType type,
        decimal amount,
        Currency currency,
        string category,
        string? note,
        IReadOnlyList<string> tags,
        decimal? runningBalance)
    {
        var canonicalTags = string.Join('|', tags.Order(StringComparer.OrdinalIgnoreCase));
        var referenceKey = HashCanonical(accountId.ToString("N"), reference.ToUpperInvariant());
        var deduplicationKey = HashCanonical(
            accountId.ToString("N"),
            reference.ToUpperInvariant(),
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            type.ToString(),
            amount.ToString("F2", CultureInfo.InvariantCulture),
            currency.ToString(),
            category,
            note ?? string.Empty,
            canonicalTags,
            runningBalance?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty);
        return new ParsedRow(
            rowNumber,
            reference,
            referenceKey,
            deduplicationKey,
            date,
            type,
            amount,
            currency,
            category,
            note,
            tags,
            runningBalance);
    }

    private static IReadOnlyList<string> ParseTags(string value, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(value))
            return [];
        var tags = value.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => NormalizeStatementTag(tag, rowNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.Count > MaximumTagCount)
            throw new InvalidDataException($"Statement row {rowNumber} cannot exceed {MaximumTagCount} tags.");
        if (string.Join('|', tags).Length > MaximumTagsSnapshotLength)
            throw new InvalidDataException($"Statement row {rowNumber} tags are too long.");
        return tags;
    }

    private static string NormalizeStatementTag(string value, int rowNumber)
    {
        try { return CanonicalLabelPolicy.Normalize(value, nameof(value)); }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException($"Statement row {rowNumber} has an invalid tag.", exception);
        }
    }

    private static decimal? ParseMoney(
        string value,
        string fieldName,
        int rowNumber,
        bool requirePositive)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (!decimal.TryParse(
                value,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var amount) ||
            decimal.Round(amount, 2) != amount ||
            amount is > 999_999_999_999_999.99m or < -999_999_999_999_999.99m ||
            requirePositive && amount <= 0m)
        {
            throw new InvalidDataException($"Statement row {rowNumber} has an invalid {fieldName}.");
        }
        return amount;
    }

    private static string ValidateText(string value, int maximumLength, string name, int rowNumber)
    {
        var normalized = value.Trim();
        if (normalized.Length == 0 || normalized.Length > maximumLength || ContainsUnsafeControl(normalized))
            throw new InvalidDataException($"Statement row {rowNumber} has an invalid {name}.");
        return normalized;
    }

    private static string? ValidateOptionalText(string value, int maximumLength, string name, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return ValidateText(value, maximumLength, name, rowNumber);
    }

    private static bool ContainsUnsafeControl(string value)
        => value.Any(character => char.IsControl(character) && character is not '\t' and not '\r' and not '\n');

    private static string HashCanonical(params string[] fields)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', fields))));

    private static decimal SignedAmount(TransactionType type, decimal amount)
        => type == TransactionType.Income ? amount : -amount;

    private static void ValidateRequest(StatementImportRequest request)
    {
        if (request.AccountId == Guid.Empty)
            throw new ArgumentException("A statement account is required.", nameof(request));
        if (request.PeriodStart > request.PeriodEnd)
            throw new ArgumentException("The statement start date cannot be after its end date.", nameof(request));
        if (decimal.Round(request.OpeningBalance, 2) != request.OpeningBalance ||
            decimal.Round(request.ClosingBalance, 2) != request.ClosingBalance)
        {
            throw new ArgumentException("Statement balances cannot exceed two decimal places.", nameof(request));
        }
    }

    private static string NormalizeFileName(string sourceFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFileName);
        var fileName = Path.GetFileName(sourceFileName.Trim());
        if (fileName.Length == 0 || fileName.Length > MaximumFileNameLength ||
            !fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || ContainsUnsafeControl(fileName))
        {
            throw new ArgumentException("Choose a CSV file with a valid file name.", nameof(sourceFileName));
        }
        return fileName;
    }

    private static string NormalizeOfxFileName(string sourceFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFileName);
        var fileName = Path.GetFileName(sourceFileName.Trim());
        var extension = Path.GetExtension(fileName);
        if (fileName.Length == 0 || fileName.Length > MaximumFileNameLength ||
            !(extension.Equals(".ofx", StringComparison.OrdinalIgnoreCase) ||
              extension.Equals(".qfx", StringComparison.OrdinalIgnoreCase)) ||
            ContainsUnsafeControl(fileName))
        {
            throw new ArgumentException("Choose an OFX or QFX file with a valid file name.", nameof(sourceFileName));
        }
        return fileName;
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, CancellationToken ct)
    {
        using var destination = new MemoryStream();
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer, ct);
                if (read == 0)
                    break;
                if (destination.Length + read > MaximumFileBytes)
                    throw new InvalidDataException($"A statement file cannot exceed {MaximumFileBytes / (1024 * 1024)} MiB.");
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            return destination.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            CryptographicOperations.ZeroMemory(destination.GetBuffer().AsSpan(0, (int)destination.Length));
        }
    }

    private static string BuildCommitFailure(StatementImportPreviewDto preview)
        => preview.Errors.Count > 0
            ? string.Join(" ", preview.Errors)
            : "The statement no longer reconciles. Preview it again after resolving local changes.";

    internal sealed record PreviewState(
        string FileName,
        byte[] Bytes,
        ParsedStatement Statement);

    internal sealed record ParsedStatement(
        StatementImportRequest Request,
        IReadOnlyList<ParsedRow> Rows,
        string SchemaVersion,
        StatementImportSourceFormat SourceFormat,
        string? SourceAccountDisplay,
        bool UsesFallbackCategories);

    internal sealed record ParsedRow(
        int RowNumber,
        string SourceReference,
        string ReferenceKey,
        string DeduplicationKey,
        DateOnly TransactionDate,
        TransactionType TransactionType,
        decimal Amount,
        Currency Currency,
        string Category,
        string? Note,
        IReadOnlyList<string> Tags,
        decimal? RunningBalance);
}
