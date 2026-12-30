using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class StatementReviewService(
    KanakkupillaDbContext db,
    ICurrentUserProvider currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ICategoryPresentationService? categoryPresentation = null,
    DatabaseRequestConnection? databaseRequest = null) : IStatementReviewService
{
    private const int MaximumQueueLimit = 500;
    private const int MaximumBulkCount = 100;
    private const int MaximumSearchLength = 100;
    private const int MaximumAliasLength = 120;
    private const int MaximumCategoryLength = 50;
    private const int MaximumLabelCount = 20;
    private const int MaximumLabelsSnapshotLength = 500;
    private const int MaximumCorrectionDepth = 64;
    private const string ApplyCorrectionReason =
        "Statement review: confirmed local category and labels.";
    private const string UndoCorrectionReason =
        "Statement review undo: restored the prior local category and labels.";

    public async Task<StatementReviewQueueDto> GetQueueAsync(
        string? searchText = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > MaximumQueueLimit)
            throw new ArgumentOutOfRangeException(nameof(limit), $"Queue limit must be between 1 and {MaximumQueueLimit}.");
        var normalizedSearch = NormalizeOptionalText(searchText, MaximumSearchLength, nameof(searchText));
        var userId = await currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return new StatementReviewQueueDto(0, [], [], []);

        var aliases = await db.MerchantAliases.AsNoTracking()
            .Where(alias => alias.UserId == userId.Value)
            .OrderByDescending(alias => alias.IsActive)
            .ThenBy(alias => alias.AliasText)
            .ThenBy(alias => alias.Id)
            .Take(MaximumQueueLimit)
            .ToListAsync(ct);
        var rules = aliases
            .Where(alias => alias.IsActive)
            .Select(ToRule)
            .ToList();

        var pendingQuery = db.StatementImportRows.AsNoTracking()
            .Include(row => row.StatementImport)
                .ThenInclude(statement => statement.Account)
            .Where(row =>
                row.StatementImport.UserId == userId.Value &&
                (row.StatementImport.SchemaVersion == OfxStatementParser.SgmlSchemaVersion ||
                 row.StatementImport.SchemaVersion == OfxStatementParser.XmlSchemaVersion) &&
                row.Resolution != StatementImportRowResolution.SkippedDuplicate &&
                !row.ReviewDecisions.Any(decision =>
                    decision.Action != StatementReviewAction.Undone &&
                    !db.StatementReviewDecisions.Any(undo => undo.ReversesDecisionId == decision.Id)));
        if (normalizedSearch is not null)
        {
            var search = normalizedSearch.ToLowerInvariant();
            pendingQuery = pendingQuery.Where(row =>
                row.SourceReference.ToLower().Contains(search) ||
                row.StatementImport.Account.Name.ToLower().Contains(search) ||
                row.Note != null && row.Note.ToLower().Contains(search));
        }

        var pendingCount = await pendingQuery.CountAsync(ct);
        var rows = await pendingQuery
            .OrderByDescending(row => row.TransactionDate)
            .ThenByDescending(row => row.CreatedAtUtc)
            .ThenBy(row => row.Id)
            .Take(limit)
            .ToListAsync(ct);
        var itemContexts = new List<(StatementImportRow Row, Transaction Transaction)>(rows.Count);
        foreach (var row in rows)
        {
            var transaction = await LoadActiveTransactionAsync(row.TransactionId, tracking: false, ct);
            if (transaction is null)
                continue;
            itemContexts.Add((row, transaction));
        }

        var recentEntities = await db.StatementReviewDecisions.AsNoTracking()
            .Include(decision => decision.StatementImportRow)
            .Where(decision => decision.UserId == userId.Value)
            .OrderByDescending(decision => decision.RecordedAtUtc)
            .ThenByDescending(decision => decision.Id)
            .Take(20)
            .ToListAsync(ct);
        var latestUndoableId = await db.StatementReviewDecisions.AsNoTracking()
            .Where(decision =>
                decision.UserId == userId.Value &&
                decision.Action != StatementReviewAction.Undone &&
                !db.StatementReviewDecisions.Any(undo => undo.ReversesDecisionId == decision.Id))
            .OrderByDescending(decision => decision.RecordedAtUtc)
            .ThenByDescending(decision => decision.Id)
            .Select(decision => (Guid?)decision.Id)
            .FirstOrDefaultAsync(ct);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            categoryPresentation,
            itemContexts.Select(context => context.Row.TransactionType)
                .Concat(aliases.Select(alias => alias.TransactionType))
                .Concat(recentEntities.Select(decision => decision.StatementImportRow.TransactionType)),
            ct);
        var items = itemContexts
            .Select(context => MapItem(context.Row, context.Transaction, rules, categories))
            .ToList();

        return new StatementReviewQueueDto(
            pendingCount,
            items,
            recentEntities.Select(decision => MapDecision(
                decision,
                decision.Id == latestUndoableId)).ToList(),
            aliases.Select(alias => MapAlias(alias, categories)).ToList());
    }

    public Task ApplyAsync(
        StatementReviewApplyRequest request,
        CancellationToken ct = default)
        => unitOfWork.ExecuteAsync(async transactionCt =>
        {
            var userId = await RequireUserIdAsync(transactionCt);
            var context = await LoadReviewContextAsync(request.StatementImportRowId, userId, transactionCt);
            await EnsurePendingAsync(context.Row.Id, transactionCt);
            var category = NormalizeCategory(request.Category, context.Row.TransactionType);
            var labels = NormalizeLabels(request.Labels);
            var matchReason = "Category and labels were chosen explicitly during local statement review.";
            MerchantAlias? alias = null;
            if (request.SaveAlias)
            {
                alias = await UpsertAliasAsync(
                    userId,
                    context,
                    request.AliasText,
                    category,
                    labels,
                    transactionCt);
                matchReason = $"Saved local alias '{alias.AliasText}' from this explicit review choice.";
            }

            await ApplyCorrectionAsync(
                userId,
                context,
                category,
                labels,
                alias,
                matchReason,
                transactionCt);
            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);
        }, ct);

    public Task ApplySuggestedBulkAsync(
        IReadOnlyList<Guid> statementImportRowIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statementImportRowIds);
        var rowIds = statementImportRowIds.Distinct().ToList();
        if (rowIds.Count is < 1 or > MaximumBulkCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(statementImportRowIds),
                $"Choose between 1 and {MaximumBulkCount} suggested rows.");
        }

        return unitOfWork.ExecuteAsync(async transactionCt =>
        {
            var userId = await RequireUserIdAsync(transactionCt);
            var aliasEntities = await db.MerchantAliases
                .Where(alias => alias.UserId == userId && alias.IsActive)
                .OrderBy(alias => alias.Id)
                .ToListAsync(transactionCt);
            var aliases = aliasEntities.Select(ToRule).ToList();
            foreach (var rowId in rowIds)
            {
                var context = await LoadReviewContextAsync(rowId, userId, transactionCt);
                await EnsurePendingAsync(rowId, transactionCt);
                var match = MerchantAliasMatcher.Match(
                    context.Row.Note,
                    context.Row.TransactionType,
                    aliases);
                if (!match.HasSuggestion || !match.AliasId.HasValue || match.Category is null)
                    throw new InvalidOperationException($"Statement row {context.Row.SourceReference} has no unambiguous local suggestion.");

                var category = NormalizeCategory(match.Category, context.Row.TransactionType);
                var labels = NormalizeLabels(SplitLabels(match.Labels));
                var alias = await db.MerchantAliases.FirstAsync(
                    item => item.Id == match.AliasId.Value && item.UserId == userId,
                    transactionCt);
                await ApplyCorrectionAsync(
                    userId,
                    context,
                    category,
                    labels,
                    alias,
                    match.Reason,
                    transactionCt);
            }

            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);
        }, ct);
    }

    public Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default)
        => unitOfWork.ExecuteAsync(async transactionCt =>
        {
            var userId = await RequireUserIdAsync(transactionCt);
            var context = await LoadReviewContextAsync(statementImportRowId, userId, transactionCt);
            await EnsurePendingAsync(statementImportRowId, transactionCt);
            var labels = CanonicalLabels(GetTagNames(context.Transaction));
            db.StatementReviewDecisions.Add(new StatementReviewDecision
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                StatementImportRowId = context.Row.Id,
                TransactionId = context.Transaction.Id,
                Action = StatementReviewAction.Dismissed,
                PreviousCategory = context.Transaction.Category,
                PreviousLabels = labels,
                SelectedCategory = context.Transaction.Category,
                SelectedLabels = labels,
                MatchReason = "Dismissed explicitly; no category or label change was made.",
                RecordedAtUtc = await NextReviewTimestampAsync(userId, context.Transaction.CreatedAtUtc, transactionCt),
            });
            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);
        }, ct);

    public Task UndoLatestAsync(CancellationToken ct = default)
        => unitOfWork.ExecuteAsync(async transactionCt =>
        {
            var userId = await RequireUserIdAsync(transactionCt);
            var decision = await db.StatementReviewDecisions
                .Include(item => item.StatementImportRow)
                .Where(item =>
                    item.UserId == userId &&
                    item.Action != StatementReviewAction.Undone &&
                    !db.StatementReviewDecisions.Any(undo => undo.ReversesDecisionId == item.Id))
                .OrderByDescending(item => item.RecordedAtUtc)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(transactionCt)
                ?? throw new InvalidOperationException("There is no active statement-review decision to undo.");

            var resultingTransactionId = decision.TransactionId;
            if (decision.Action == StatementReviewAction.Applied)
            {
                var transaction = await LoadTransactionAsync(decision.TransactionId, tracking: true, transactionCt)
                    ?? throw new InvalidOperationException("The reviewed transaction no longer exists.");
                if (transaction.ReversalTransaction is not null)
                    throw new InvalidOperationException("The latest reviewed transaction changed. Use its transaction correction history instead.");
                var replacement = await CreateCorrectionAsync(
                    transaction,
                    decision.PreviousCategory,
                    SplitLabels(decision.PreviousLabels),
                    UndoCorrectionReason,
                    transactionCt);
                resultingTransactionId = replacement.Id;
            }

            db.StatementReviewDecisions.Add(new StatementReviewDecision
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                StatementImportRowId = decision.StatementImportRowId,
                TransactionId = resultingTransactionId,
                Action = StatementReviewAction.Undone,
                ReversesDecisionId = decision.Id,
                PreviousCategory = decision.SelectedCategory,
                PreviousLabels = decision.SelectedLabels,
                SelectedCategory = decision.PreviousCategory,
                SelectedLabels = decision.PreviousLabels,
                MatchReason = $"Undid the latest {decision.Action.ToString().ToLowerInvariant()} statement-review decision.",
                RecordedAtUtc = await NextReviewTimestampAsync(userId, decision.RecordedAtUtc, transactionCt),
            });
            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);
        }, ct);

    public Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default)
        => unitOfWork.ExecuteAsync(async transactionCt =>
        {
            var userId = await RequireUserIdAsync(transactionCt);
            var alias = await db.MerchantAliases.FirstOrDefaultAsync(
                item => item.Id == aliasId,
                transactionCt)
                ?? throw new KeyNotFoundException($"Merchant alias {aliasId} not found.");
            if (alias.UserId != userId)
                throw new UnauthorizedAccessException("The merchant alias does not belong to the current profile.");
            if (alias.IsActive == isActive)
                return;

            alias.IsActive = isActive;
            alias.UpdatedAtUtc = NextTimestamp(alias.UpdatedAtUtc);
            databaseRequest?.RevalidateAtEffect();
            await db.SaveChangesAsync(transactionCt);
        }, ct);

    private async Task ApplyCorrectionAsync(
        Guid userId,
        ReviewContext context,
        string category,
        IReadOnlyList<string> labels,
        MerchantAlias? alias,
        string matchReason,
        CancellationToken ct)
    {
        var previousLabels = GetTagNames(context.Transaction);
        if (context.Transaction.Category.Equals(category, StringComparison.OrdinalIgnoreCase) &&
            previousLabels.SequenceEqual(labels, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Choose a different category or label set before applying this review.");
        }

        var replacement = await CreateCorrectionAsync(
            context.Transaction,
            category,
            labels,
            ApplyCorrectionReason,
            ct);
        db.StatementReviewDecisions.Add(new StatementReviewDecision
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            StatementImportRowId = context.Row.Id,
            TransactionId = replacement.Id,
            Action = StatementReviewAction.Applied,
            MerchantAlias = alias,
            MerchantAliasId = alias?.Id,
            PreviousCategory = context.Transaction.Category,
            PreviousLabels = CanonicalLabels(previousLabels),
            SelectedCategory = category,
            SelectedLabels = CanonicalLabels(labels),
            MatchReason = matchReason,
            RecordedAtUtc = replacement.CreatedAtUtc,
        });
    }

    private async Task<Transaction> CreateCorrectionAsync(
        Transaction original,
        string category,
        IReadOnlyList<string> labels,
        string correctionReason,
        CancellationToken ct)
    {
        EnsureReviewCorrectable(original);
        var recordedAtUtc = await NextReviewTimestampAsync(await RequireUserIdAsync(ct), original.CreatedAtUtc, ct);
        var reversal = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = original.AccountId,
            Amount = original.Amount,
            Currency = original.Currency,
            TransactionType = original.TransactionType,
            Category = original.Category,
            Note = original.Note,
            TransactionDate = original.TransactionDate,
            ReversalOfTransactionId = original.Id,
            CorrectionReason = correctionReason,
            CorrectionRecordedAtUtc = recordedAtUtc,
            CreatedAtUtc = recordedAtUtc,
        };
        foreach (var entry in LedgerEntryFactory.CreateReversal(original, reversal))
            reversal.LedgerEntries.Add(entry);
        foreach (var link in original.TransactionTags)
        {
            reversal.TransactionTags.Add(new TransactionTag
            {
                TransactionId = reversal.Id,
                TagId = link.TagId,
            });
        }

        var replacement = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = original.AccountId,
            Amount = original.Amount,
            Currency = original.Currency,
            TransactionType = original.TransactionType,
            Category = category,
            Note = original.Note,
            TransactionDate = original.TransactionDate,
            SupersedesTransactionId = original.Id,
            CorrectionReason = correctionReason,
            CorrectionRecordedAtUtc = recordedAtUtc,
            CreatedAtUtc = recordedAtUtc,
        };
        foreach (var entry in LedgerEntryFactory.Create(replacement))
            replacement.LedgerEntries.Add(entry);
        foreach (var label in labels)
        {
            var tag = await GetOrCreateTagAsync(label, recordedAtUtc, ct);
            replacement.TransactionTags.Add(new TransactionTag
            {
                TransactionId = replacement.Id,
                TagId = tag.Id,
                Tag = tag,
            });
        }

        db.Transactions.Add(reversal);
        db.Transactions.Add(replacement);
        return replacement;
    }

    private async Task<Tag> GetOrCreateTagAsync(string name, DateTime createdAtUtc, CancellationToken ct)
    {
        var local = db.Tags.Local.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (local is not null)
            return local;
        var existing = await db.Tags.FirstOrDefaultAsync(item => item.Name.ToLower() == name.ToLower(), ct);
        if (existing is not null)
            return existing;

        var tag = new Tag { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = createdAtUtc };
        db.Tags.Add(tag);
        return tag;
    }

    private async Task<MerchantAlias> UpsertAliasAsync(
        Guid userId,
        ReviewContext context,
        string? aliasText,
        string category,
        IReadOnlyList<string> labels,
        CancellationToken ct)
    {
        var normalizedAliasText = NormalizeRequiredText(aliasText, MaximumAliasLength, nameof(aliasText));
        var normalizedAlias = MerchantAliasMatcher.Normalize(normalizedAliasText);
        if (normalizedAlias.Length is < 2 or > MaximumAliasLength)
            throw new ArgumentException("A merchant alias must contain at least two letters or digits.", nameof(aliasText));
        var normalizedSource = MerchantAliasMatcher.Normalize(context.Row.Note);
        if (!MerchantAliasMatcher.IsWholePhraseMatch(normalizedSource, normalizedAlias))
        {
            throw new ArgumentException(
                "The alias must match a complete phrase in this statement description.",
                nameof(aliasText));
        }

        var alias = await db.MerchantAliases.FirstOrDefaultAsync(item =>
            item.UserId == userId &&
            item.TransactionType == context.Row.TransactionType &&
            item.NormalizedAlias == normalizedAlias,
            ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (alias is null)
        {
            alias = new MerchantAlias
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TransactionType = context.Row.TransactionType,
                AliasText = normalizedAliasText,
                NormalizedAlias = normalizedAlias,
                Category = category,
                Labels = CanonicalLabels(labels),
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };
            db.MerchantAliases.Add(alias);
        }
        else
        {
            alias.AliasText = normalizedAliasText;
            alias.Category = category;
            alias.Labels = CanonicalLabels(labels);
            alias.IsActive = true;
            alias.UpdatedAtUtc = NextTimestamp(alias.UpdatedAtUtc);
        }
        return alias;
    }

    private async Task<ReviewContext> LoadReviewContextAsync(Guid rowId, Guid userId, CancellationToken ct)
    {
        if (rowId == Guid.Empty)
            throw new ArgumentException("A statement row is required.", nameof(rowId));
        var row = await db.StatementImportRows
            .Include(item => item.StatementImport)
                .ThenInclude(statement => statement.Account)
            .FirstOrDefaultAsync(item => item.Id == rowId, ct)
            ?? throw new KeyNotFoundException($"Statement row {rowId} not found.");
        if (row.StatementImport.UserId != userId)
            throw new UnauthorizedAccessException("The statement row does not belong to the current profile.");
        if (row.StatementImport.SchemaVersion is not (
                OfxStatementParser.SgmlSchemaVersion or OfxStatementParser.XmlSchemaVersion))
        {
            throw new InvalidOperationException("Only a validated OFX statement row belongs in this review queue.");
        }
        if (row.Resolution == StatementImportRowResolution.SkippedDuplicate)
            throw new InvalidOperationException("A skipped duplicate cannot be reviewed twice.");

        var transaction = await LoadActiveTransactionAsync(row.TransactionId, tracking: true, ct)
            ?? throw new InvalidOperationException("The statement transaction was voided and cannot be reviewed.");
        if (!MatchesSourceFinancialSnapshot(row, transaction))
            throw new InvalidOperationException("The transaction's financial details changed. Category-only statement review is unavailable; use transaction correction history.");
        EnsureReviewCorrectable(transaction);
        return new ReviewContext(row, transaction);
    }

    private Task<bool> HasActiveDecisionAsync(Guid rowId, CancellationToken ct)
        => db.StatementReviewDecisions.AnyAsync(decision =>
            decision.StatementImportRowId == rowId &&
            decision.Action != StatementReviewAction.Undone &&
            !db.StatementReviewDecisions.Any(undo => undo.ReversesDecisionId == decision.Id),
            ct);

    private async Task EnsurePendingAsync(Guid rowId, CancellationToken ct)
    {
        if (await HasActiveDecisionAsync(rowId, ct))
            throw new InvalidOperationException("This statement row has already been reviewed. Refresh the queue.");
    }

    private async Task<Transaction?> LoadActiveTransactionAsync(
        Guid rootTransactionId,
        bool tracking,
        CancellationToken ct)
    {
        var currentId = rootTransactionId;
        for (var depth = 0; depth < MaximumCorrectionDepth; depth++)
        {
            var transaction = await LoadTransactionAsync(currentId, tracking, ct)
                ?? throw new InvalidDataException("Statement correction history references a missing transaction.");
            if (transaction.ReplacementTransaction is not null)
            {
                currentId = transaction.ReplacementTransaction.Id;
                continue;
            }
            return transaction.ReversalTransaction is null ? transaction : null;
        }
        throw new InvalidDataException("Statement correction history exceeds the supported depth.");
    }

    private async Task<Transaction?> LoadTransactionAsync(Guid id, bool tracking, CancellationToken ct)
    {
        var query = db.Transactions
            .Include(transaction => transaction.TransactionTags)
                .ThenInclude(link => link.Tag)
            .Include(transaction => transaction.Splits)
            .Include(transaction => transaction.RecurringContribution)
            .Include(transaction => transaction.SubscriptionRenewal)
            .Include(transaction => transaction.LoanEmiServicingEvent)
            .Include(transaction => transaction.ReversalTransaction)
            .Include(transaction => transaction.ReplacementTransaction)
            .AsQueryable();
        if (!tracking)
            query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(transaction => transaction.Id == id, ct);
    }

    private static bool IsReviewCorrectable(Transaction transaction)
        => (transaction.TransactionType is TransactionType.Income or TransactionType.Expense) &&
           !transaction.IsOpeningBalance && !transaction.RecurringTransactionId.HasValue &&
           transaction.RecurringContribution is null && transaction.SubscriptionRenewal is null &&
           transaction.LoanEmiServicingEvent is null && !transaction.ReversalOfTransactionId.HasValue &&
           transaction.ReversalTransaction is null && transaction.Splits.Count == 0 &&
           GetTagNames(transaction).Count <= MaximumLabelCount &&
           GetTagNames(transaction).All(CanonicalLabelPolicy.IsValid) &&
           CanonicalLabels(GetTagNames(transaction)).Length <= MaximumLabelsSnapshotLength;

    private static void EnsureReviewCorrectable(Transaction transaction)
    {
        if (!IsReviewCorrectable(transaction))
            throw new InvalidOperationException("Only an active, unsplit statement income or expense can be reviewed here.");
    }

    private async Task<Guid> RequireUserIdAsync(CancellationToken ct)
        => await currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

    private DateTime NextTimestamp(DateTime prior)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return now > prior ? now : prior.AddTicks(1);
    }

    private async Task<DateTime> NextReviewTimestampAsync(Guid userId, DateTime prior, CancellationToken ct)
    {
        var latest = await db.StatementReviewDecisions
            .Where(decision => decision.UserId == userId)
            .Select(decision => (DateTime?)decision.RecordedAtUtc).MaxAsync(ct);
        var pending = db.StatementReviewDecisions.Local
            .Where(decision => decision.UserId == userId)
            .Select(decision => decision.RecordedAtUtc).DefaultIfEmpty(prior).Max();
        return NextTimestamp(new[] { prior, latest ?? prior, pending }.Max());
    }

    private static bool MatchesSourceFinancialSnapshot(StatementImportRow row, Transaction transaction)
        => transaction.AccountId == row.AccountId && transaction.TransactionType == row.TransactionType &&
           transaction.Amount == row.Amount && transaction.Currency == row.Currency &&
           transaction.TransactionDate == row.TransactionDate && transaction.Note == row.Note;

    private static StatementReviewItemDto MapItem(
        StatementImportRow row,
        Transaction transaction,
        IReadOnlyList<MerchantAliasRule> rules,
        CategoryPresentationSnapshot categories)
    {
        var match = MerchantAliasMatcher.Match(row.Note, row.TransactionType, rules);
        return new StatementReviewItemDto(
            row.Id,
            transaction.Id,
            row.StatementImport.Account.Name,
            row.TransactionDate,
            row.TransactionType,
            row.Amount,
            row.Currency,
            row.SourceReference,
            row.Note,
            transaction.Category,
            categories.Resolve(row.TransactionType, transaction.Category).DisplayName,
            GetTagNames(transaction),
            match.AliasId,
            match.AliasText,
            match.Category,
            match.Category is null
                ? null
                : categories.Resolve(row.TransactionType, match.Category).DisplayName,
            SplitLabels(match.Labels),
            match.Reason,
            match.IsAmbiguous)
        {
            IsReviewEligible = MatchesSourceFinancialSnapshot(row, transaction) && IsReviewCorrectable(transaction),
            UnavailableReason = MatchesSourceFinancialSnapshot(row, transaction) && IsReviewCorrectable(transaction)
                ? null
                : "The transaction changed. Use its correction history; category-only statement review is unavailable.",
        };
    }

    private static StatementReviewDecisionDto MapDecision(
        StatementReviewDecision decision,
        bool canUndo)
        => new StatementReviewDecisionDto(
            decision.Id,
            decision.StatementImportRowId,
            decision.TransactionId,
            decision.Action,
            decision.StatementImportRow.SourceReference,
            decision.StatementImportRow.Note,
            decision.PreviousCategory,
            SplitLabels(decision.PreviousLabels),
            decision.SelectedCategory,
            SplitLabels(decision.SelectedLabels),
            decision.MatchReason,
            decision.RecordedAtUtc,
            canUndo)
        {
            TransactionType = decision.StatementImportRow.TransactionType,
        };

    private static MerchantAliasDto MapAlias(
        MerchantAlias alias,
        CategoryPresentationSnapshot categories)
        => new(
            alias.Id,
            alias.TransactionType,
            alias.AliasText,
            alias.Category,
            categories.Resolve(alias.TransactionType, alias.Category).DisplayName,
            SplitLabels(alias.Labels),
            alias.IsActive,
            alias.UpdatedAtUtc);

    private static MerchantAliasRule ToRule(MerchantAlias alias)
        => new(
            alias.Id,
            alias.TransactionType,
            alias.AliasText,
            alias.NormalizedAlias,
            alias.Category,
            alias.Labels);

    private static string NormalizeCategory(string value, TransactionType type)
    {
        var category = NormalizeRequiredText(value, MaximumCategoryLength, nameof(value)).ToLowerInvariant();
        if (!CategoryThemeConfig.GetTransactionCategoryKeys(type).Contains(category, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a canonical category for this transaction type.", nameof(value));
        return category;
    }

    private static IReadOnlyList<string> NormalizeLabels(IEnumerable<string>? values)
    {
        if (values is null)
            return [];
        var labels = values
            .Select(value => CanonicalLabelPolicy.Normalize(value, nameof(values)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (labels.Count > MaximumLabelCount)
            throw new ArgumentException($"A review cannot exceed {MaximumLabelCount} labels.", nameof(values));
        if (CanonicalLabels(labels).Length > MaximumLabelsSnapshotLength)
            throw new ArgumentException("The combined review labels are too long.", nameof(values));
        return labels;
    }

    private static string NormalizeRequiredText(string? value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength || normalized.Any(character =>
                char.IsControl(character) && character is not '\t' and not '\r' and not '\n'))
        {
            throw new ArgumentException($"Value cannot exceed {maximumLength} valid characters.", parameterName);
        }
        return normalized;
    }

    private static string? NormalizeOptionalText(string? value, int maximumLength, string parameterName)
        => string.IsNullOrWhiteSpace(value)
            ? null
            : NormalizeRequiredText(value, maximumLength, parameterName);

    private static IReadOnlyList<string> GetTagNames(Transaction transaction)
        => transaction.TransactionTags
            .Where(link => link.Tag is not null)
            .Select(link => link.Tag.Name)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static IReadOnlyList<string> SplitLabels(string value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static string CanonicalLabels(IEnumerable<string> labels)
        => string.Join('|', labels.Order(StringComparer.OrdinalIgnoreCase));

    private sealed record ReviewContext(
        StatementImportRow Row,
        Transaction Transaction);
}
