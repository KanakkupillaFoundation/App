using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

internal static class DatabaseInvariantValidator
{
    public static async Task ValidateAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        await ValidateSupportedEnumsAsync(db, ct);

        var enabledPinCredentials = await db.Users
            .Where(user => user.IsPinEnabled)
            .Select(user => user.PinHash)
            .ToListAsync(ct);
        if (enabledPinCredentials.Any(credential =>
                !Argon2PinCredentialHasher.IsSupportedCredentialRepresentation(credential)))
            throw Failure("The enabled local PIN lock has a missing or unsupported credential. Restore a valid recovery backup; security cannot be silently disabled.");

        if (await db.Transactions.AnyAsync(
            transaction => transaction.Amount <= 0 || transaction.Category == string.Empty,
            ct))
        {
            throw Failure("Transactions require a positive amount and category.");
        }

        if (await db.Transactions.AnyAsync(
            transaction => transaction.IsOpeningBalance &&
                (transaction.Category != OpeningBalanceTransactionFactory.Category ||
                 transaction.TransactionType == TransactionType.Transfer ||
                 transaction.TransferToAccountId.HasValue ||
                 transaction.RecurringTransactionId.HasValue),
            ct))
        {
            throw Failure("Opening balances require the canonical immutable transaction shape.");
        }

        if (await db.Accounts.AnyAsync(
            account =>
                (account.InitialBalance == 0m &&
                 account.Transactions.Any(transaction => transaction.IsOpeningBalance)) ||
                (account.InitialBalance != 0m &&
                 (account.Transactions.Count(transaction => transaction.IsOpeningBalance) != 1 ||
                  !account.Transactions.Any(transaction =>
                      transaction.IsOpeningBalance &&
                      transaction.Currency == account.Currency &&
                      ((account.InitialBalance > 0m &&
                        transaction.TransactionType == TransactionType.Income &&
                        transaction.Amount == account.InitialBalance) ||
                       (account.InitialBalance < 0m &&
                        transaction.TransactionType == TransactionType.Expense &&
                        transaction.Amount == -account.InitialBalance))))),
            ct))
        {
            throw Failure("Every declared opening balance requires one matching canonical transaction.");
        }

        if (await db.Accounts.AnyAsync(
            account =>
                (account.MinimumBalanceThreshold.HasValue &&
                 (account.MinimumBalanceThreshold.Value < -AccountWorkspacePolicy.MaximumThresholdAmount ||
                  account.MinimumBalanceThreshold.Value > AccountWorkspacePolicy.MaximumThresholdAmount)) ||
                (account.MaximumBalanceThreshold.HasValue &&
                 (account.MaximumBalanceThreshold.Value < -AccountWorkspacePolicy.MaximumThresholdAmount ||
                  account.MaximumBalanceThreshold.Value > AccountWorkspacePolicy.MaximumThresholdAmount)) ||
                (account.MinimumBalanceThreshold.HasValue &&
                 account.MaximumBalanceThreshold.HasValue &&
                 account.MinimumBalanceThreshold.Value >= account.MaximumBalanceThreshold.Value),
            ct))
        {
            throw Failure("Account balance thresholds are invalid or out of order.");
        }

        if (await db.IncomeSources.AnyAsync(
            source =>
                source.Amount <= 0m ||
                (source.GrossAmount.HasValue &&
                 (source.GrossAmount.Value <= 0m || source.GrossAmount.Value < source.Amount)) ||
                (source.TaxWithheldAmount.HasValue &&
                 (!source.GrossAmount.HasValue ||
                  source.TaxWithheldAmount.Value < 0m ||
                  source.Amount + source.TaxWithheldAmount.Value > source.GrossAmount.Value)),
            ct))
        {
            throw Failure("Income sources contain inconsistent net, gross, or tax-withheld amounts.");
        }

        var transactionCurrencyMismatch = await (
            from transaction in db.Transactions
            join account in db.Accounts on transaction.AccountId equals account.Id
            where transaction.Currency != account.Currency
            select transaction.Id).AnyAsync(ct);
        if (transactionCurrencyMismatch)
            throw Failure("Transaction currency must match its source account.");

        if (await db.Transactions.AnyAsync(
            transaction =>
                transaction.TransactionType == TransactionType.Transfer &&
                (!transaction.TransferToAccountId.HasValue ||
                 transaction.TransferToAccountId == transaction.AccountId),
            ct))
        {
            throw Failure("Every transfer must have a different destination account.");
        }

        if (await db.Transactions.AnyAsync(
            transaction =>
                transaction.TransactionType != TransactionType.Transfer &&
                transaction.TransferToAccountId.HasValue,
            ct))
        {
            throw Failure("Only transfers may have a destination account.");
        }

        var invalidTransferOwnership = await (
            from transaction in db.Transactions
            join sourceAccount in db.Accounts on transaction.AccountId equals sourceAccount.Id
            join destinationAccount in db.Accounts
                on transaction.TransferToAccountId equals (Guid?)destinationAccount.Id
            where transaction.TransactionType == TransactionType.Transfer &&
                  (sourceAccount.UserId != destinationAccount.UserId ||
                   sourceAccount.Currency != destinationAccount.Currency)
            select transaction.Id).AnyAsync(ct);
        if (invalidTransferOwnership)
            throw Failure("Transfers must stay within one owner and currency.");

        await ValidateTransactionSplitsAsync(db, ct);
        await ValidateTransactionCorrectionsAsync(db, ct);
        await ValidateTransactionCaptureAsync(db, ct);
        await ValidateStatementImportsAsync(db, ct);
        await ValidateStatementReviewsAsync(db, ct);
        await ValidateCategoryPresentationAsync(db, ct);

        var invalidPostingValue = await (
            from entry in db.LedgerEntries
            join transaction in db.Transactions on entry.TransactionId equals transaction.Id
            join postingAccount in db.Accounts on entry.AccountId equals postingAccount.Id
            join sourceAccount in db.Accounts on transaction.AccountId equals sourceAccount.Id
            where entry.Amount <= 0 ||
                  entry.Amount != transaction.Amount ||
                  entry.Currency != transaction.Currency ||
                  postingAccount.Currency != entry.Currency ||
                  postingAccount.UserId != sourceAccount.UserId
            select entry.Id).AnyAsync(ct);
        if (invalidPostingValue)
            throw Failure("Ledger postings must match their transaction, account, owner, and currency.");

        var invalidIncomePostings = await db.Transactions
            .Where(transaction =>
                transaction.TransactionType == TransactionType.Income &&
                transaction.ReversalOfTransactionId == null)
            .AnyAsync(transaction =>
                transaction.LedgerEntries.Count != 1 ||
                !transaction.LedgerEntries.Any(entry =>
                    entry.Direction == LedgerDirection.Credit &&
                    entry.AccountId == transaction.AccountId),
                ct);
        if (invalidIncomePostings)
            throw Failure("Every income requires one matching credit posting.");

        var invalidExpensePostings = await db.Transactions
            .Where(transaction =>
                transaction.TransactionType == TransactionType.Expense &&
                transaction.ReversalOfTransactionId == null)
            .AnyAsync(transaction =>
                transaction.LedgerEntries.Count != 1 ||
                !transaction.LedgerEntries.Any(entry =>
                    entry.Direction == LedgerDirection.Debit &&
                    entry.AccountId == transaction.AccountId),
                ct);
        if (invalidExpensePostings)
            throw Failure("Every expense requires one matching debit posting.");

        var invalidInvestmentPostings = await db.Transactions
            .Where(transaction =>
                transaction.TransactionType == TransactionType.Investment &&
                transaction.ReversalOfTransactionId == null)
            .AnyAsync(transaction =>
                transaction.LedgerEntries.Count != 1 ||
                !transaction.LedgerEntries.Any(entry =>
                    entry.Direction == LedgerDirection.Debit &&
                    entry.AccountId == transaction.AccountId) ||
                transaction.RecurringContribution == null,
                ct);
        if (invalidInvestmentPostings)
            throw Failure("Every investment requires one matching debit posting and contribution record.");

        var invalidTransferPostings = await db.Transactions
            .Where(transaction =>
                transaction.TransactionType == TransactionType.Transfer &&
                transaction.ReversalOfTransactionId == null)
            .AnyAsync(transaction =>
                transaction.LedgerEntries.Count != 2 ||
                transaction.LedgerEntries.Count(entry =>
                    entry.Direction == LedgerDirection.Debit &&
                    entry.AccountId == transaction.AccountId) != 1 ||
                transaction.LedgerEntries.Count(entry =>
                    entry.Direction == LedgerDirection.Credit &&
                    entry.AccountId == transaction.TransferToAccountId) != 1,
                ct);
        if (invalidTransferPostings)
            throw Failure("Every transfer requires one source debit and one destination credit posting.");

        var duplicateRecurrence = await db.Transactions
            .Where(transaction => transaction.RecurringTransactionId.HasValue)
            .GroupBy(transaction => new
            {
                transaction.RecurringTransactionId,
                transaction.TransactionDate,
            })
            .AnyAsync(group => group.Count() > 1, ct);
        if (duplicateRecurrence)
            throw Failure("A recurring rule may generate only one transaction per date.");

        if (await db.RecurringTransactions.AnyAsync(
            rule =>
                rule.Amount <= 0 ||
                rule.Category == string.Empty ||
                rule.TransactionType == TransactionType.Transfer ||
                rule.TransactionType == TransactionType.Investment ||
                (rule.DayOfMonth.HasValue &&
                 (rule.DayOfMonth.Value < 1 || rule.DayOfMonth.Value > 28)) ||
                (rule.EndDate.HasValue && rule.EndDate.Value < rule.StartDate),
            ct))
        {
            throw Failure("Recurring transaction rules contain an invalid state.");
        }

        await ValidateBudgetsAsync(db, ct);
        await ValidateGoalsAsync(db, ct);

        var loanRows = await db.LoanEmis.AsNoTracking().ToListAsync(ct);
        if (loanRows.Any(item =>
                item.OutstandingAmount < 0m ||
                item.EmiAmount < 0m ||
                item.AnnualInterestRate is < 0m or > 100m ||
                item.RemainingMonths < 0 ||
                item.DueDayOfMonth is < 1 or > 28 ||
                item.IsArchived && item.IsActive ||
                !HasValidLoanClosureShape(item)) ||
            await db.Subscriptions.AnyAsync(item => item.IsArchived && item.IsActive, ct) ||
            await db.RecurringExpenses.AnyAsync(item => item.IsArchived && item.IsActive, ct) ||
            await db.RecurringInvestments.AnyAsync(item => item.IsArchived && item.IsActive, ct) ||
            await db.RecurringSavings.AnyAsync(item => item.IsArchived && item.IsActive, ct))
        {
            throw Failure("Recurring plan items contain an invalid active, balance, or closure state.");
        }

        var subscriptionRows = await db.Subscriptions.AsNoTracking().ToListAsync(ct);
        if (subscriptionRows.Any(item =>
                item.Amount <= 0m ||
                item.Name.Length is 0 or > 100 ||
                item.Category.Length is 0 or > 50 ||
                item.NextBillingDate < (item.StartDate ?? DateOnly.MinValue) ||
                (item.EndDate.HasValue && item.NextBillingDate > item.EndDate.Value) ||
                (item.TrialEndDate.HasValue &&
                 ((item.StartDate.HasValue && item.TrialEndDate.Value < item.StartDate.Value) ||
                  item.TrialEndDate.Value > item.NextBillingDate)) ||
                (item.CancellationEffectiveDate.HasValue &&
                 (item.CancellationEffectiveDate.Value == DateOnly.MinValue ||
                  (item.StartDate.HasValue && item.CancellationEffectiveDate.Value < item.StartDate.Value))) ||
                !HasValidCancellationShape(item)))
        {
            throw Failure("Subscriptions contain invalid dates, amounts, or cancellation state.");
        }

        var subscriptionsByIdForHistory = subscriptionRows.ToDictionary(item => item.Id);
        var subscriptionPrices = await db.SubscriptionPriceChanges.AsNoTracking().ToListAsync(ct);
        if (subscriptionPrices.Any(item =>
                item.NewAmount <= 0m ||
                string.IsNullOrWhiteSpace(item.Reason) ||
                item.Reason.Length > 300 ||
                !subscriptionsByIdForHistory.TryGetValue(item.SubscriptionId, out var subscription) ||
                subscription.UserId != item.UserId ||
                (item.IsInitial
                    ? item.PreviousAmount.HasValue || item.PreviousCurrency.HasValue
                    : item.PreviousAmount is null or <= 0m || !item.PreviousCurrency.HasValue)))
        {
            throw Failure("Subscription price history contains invalid or cross-household evidence.");
        }

        var priceGroups = subscriptionPrices.GroupBy(item => item.SubscriptionId).ToDictionary(group => group.Key);
        foreach (var subscription in subscriptionRows)
        {
            if (!priceGroups.TryGetValue(subscription.Id, out var priceGroup) ||
                priceGroup.Count(item => item.IsInitial) != 1)
            {
                throw Failure("Every subscription requires exactly one initial price record.");
            }

            var latest = priceGroup
                .OrderBy(item => item.RecordedAtUtc)
                .ThenBy(item => item.Id)
                .Last();
            if (latest.NewAmount != subscription.Amount || latest.NewCurrency != subscription.Currency)
                throw Failure("A subscription's current price must match its latest price-history record.");
        }

        var subscriptionEvents = await db.SubscriptionLifecycleEvents.AsNoTracking().ToListAsync(ct);
        if (subscriptionEvents.Any(item =>
                !Enum.IsDefined(item.EventType) ||
                string.IsNullOrWhiteSpace(item.Note) ||
                item.Note.Length > 300 ||
                !subscriptionsByIdForHistory.TryGetValue(item.SubscriptionId, out var subscription) ||
                subscription.UserId != item.UserId))
        {
            throw Failure("Subscription lifecycle history contains invalid or cross-household evidence.");
        }

        foreach (var subscription in subscriptionRows)
        {
            var latestCancellationEvent = subscriptionEvents
                .Where(item => item.SubscriptionId == subscription.Id && item.EventType is
                    SubscriptionLifecycleEventType.CancellationScheduled or
                    SubscriptionLifecycleEventType.CancellationReversed)
                .OrderBy(item => item.RecordedAtUtc)
                .ThenBy(item => item.Id)
                .LastOrDefault();
            if (subscription.CancellationEffectiveDate.HasValue !=
                (latestCancellationEvent?.EventType == SubscriptionLifecycleEventType.CancellationScheduled))
            {
                throw Failure("Subscription cancellation state must match its append-only lifecycle history.");
            }
        }

        var occurrenceSkips = await db.RecurringOccurrenceSkips.AsNoTracking().ToListAsync(ct);
        if (occurrenceSkips.Any(item =>
                string.IsNullOrWhiteSpace(item.Reason) ||
                item.Reason.Length > 200 ||
                CountScheduleLinks(item) != 1) ||
            occurrenceSkips.GroupBy(GetOccurrenceSkipKey).Any(group => group.Count() > 1))
        {
            throw Failure("Recurring occurrence skips require one unique schedule, date, and reason.");
        }

        if (occurrenceSkips.Count > 0)
        {
            var emisById = loanRows.ToDictionary(item => item.Id);
            var subscriptionsById = (await db.Subscriptions.AsNoTracking().ToListAsync(ct)).ToDictionary(item => item.Id);
            var expensesById = (await db.RecurringExpenses.AsNoTracking().ToListAsync(ct)).ToDictionary(item => item.Id);
            var investmentsById = (await db.RecurringInvestments.AsNoTracking().ToListAsync(ct)).ToDictionary(item => item.Id);
            var savingsById = (await db.RecurringSavings.AsNoTracking().ToListAsync(ct)).ToDictionary(item => item.Id);
            if (occurrenceSkips.Any(item => !IsValidOccurrenceSkip(
                    item,
                    emisById,
                    subscriptionsById,
                    expensesById,
                    investmentsById,
                    savingsById)))
            {
                throw Failure("A skipped occurrence must match its household and the anchored schedule cadence.");
            }
        }

        var loanEvents = await db.LoanEmiServicingEvents.AsNoTracking().ToListAsync(ct);
        var loansByIdForServicing = loanRows.ToDictionary(item => item.Id);
        if (loanEvents.Any(item =>
                !loansByIdForServicing.TryGetValue(item.LoanEmiId, out var loan) ||
                item.UserId != loan.UserId ||
                item.EffectiveDate < loan.StartDate ||
                string.IsNullOrWhiteSpace(item.Note) ||
                item.Note.Length > 300 ||
                !HasValidLoanServicingShape(item)))
        {
            throw Failure("Loan servicing history contains invalid or cross-household evidence.");
        }

        if (loanEvents.Count > 0)
        {
            var transactionsById = (await db.Transactions.AsNoTracking().ToListAsync(ct))
                .ToDictionary(item => item.Id);
            var accountsById = (await db.Accounts.AsNoTracking().ToListAsync(ct))
                .ToDictionary(item => item.Id);
            var reusedTransactionIds = (await db.RecurringContributions.AsNoTracking()
                    .Select(item => item.TransactionId)
                    .ToListAsync(ct))
                .Concat(await db.SubscriptionRenewals.AsNoTracking()
                    .Select(item => item.TransactionId)
                    .ToListAsync(ct))
                .ToHashSet();
            foreach (var item in loanEvents.Where(item => item.TransactionId.HasValue))
            {
                if (!transactionsById.TryGetValue(item.TransactionId!.Value, out var transaction) ||
                    !accountsById.TryGetValue(transaction.AccountId, out var account) ||
                    account.UserId != item.UserId ||
                    transaction.Amount != item.PaymentAmount ||
                    transaction.TransactionDate != item.EffectiveDate ||
                    transaction.TransactionType != TransactionType.Expense ||
                    transaction.TransferToAccountId.HasValue ||
                    transaction.Category != "loan-emi" ||
                    reusedTransactionIds.Contains(transaction.Id))
                {
                    throw Failure(
                        "Loan payments must match their owner and one dedicated canonical expense transaction.");
                }
            }
        }

        foreach (var loan in loanRows)
        {
            var history = loanEvents
                .Where(item => item.LoanEmiId == loan.Id)
                .OrderBy(item => item.RecordedAtUtc)
                .ThenBy(item => item.Id)
                .ToList();
            if (history.Count == 0)
            {
                if (loan.ClosureDate.HasValue)
                    throw Failure("A closed loan requires append-only servicing evidence.");
                continue;
            }

            for (var index = 1; index < history.Count; index++)
            {
                var previous = history[index - 1];
                var current = history[index];
                if (current.RecordedAtUtc <= previous.RecordedAtUtc ||
                    current.EffectiveDate < previous.EffectiveDate ||
                    !LoanSnapshotsMatch(previous, current))
                {
                    throw Failure("Loan servicing snapshots must form one chronological, unbroken chain.");
                }
            }

            var resolvedOccurrences = occurrenceSkips
                .Where(skip => skip.LoanEmiId == loan.Id)
                .Select(skip => skip.OccurrenceDate)
                .ToHashSet();
            foreach (var payment in history
                         .Where(item => item.EventType == LoanEmiEventType.ScheduledPayment)
                         .OrderBy(item => item.EffectiveDate))
            {
                var expected = RecurrenceCalculator.GetNextOutstandingOccurrence(
                    loan.StartDate,
                    Frequency.Monthly,
                    resolvedOccurrences,
                    1,
                    loan.DueDayOfMonth,
                    loan.EndDate);
                if (expected != payment.EffectiveDate)
                {
                    throw Failure("Scheduled EMI payments must resolve occurrences in anchored cadence order.");
                }
                resolvedOccurrences.Add(payment.EffectiveDate);
            }

            var latest = history[^1];
            if (loan.OutstandingAmount != latest.NewOutstandingAmount ||
                loan.AnnualInterestRate != latest.NewAnnualInterestRate ||
                loan.EmiAmount != latest.NewEmiAmount ||
                loan.RemainingMonths != latest.NewRemainingMonths ||
                loan.IsActive != latest.NewIsActive ||
                !LoanClosureMatchesLatestEvent(loan, latest))
            {
                throw Failure("A loan's current state must match its latest servicing evidence.");
            }
        }

        var subscriptionRenewals = await db.SubscriptionRenewals.AsNoTracking().ToListAsync(ct);
        if (subscriptionRenewals.Any(renewal =>
                renewal.Amount <= 0m ||
                !subscriptionsByIdForHistory.TryGetValue(renewal.SubscriptionId, out var subscription) ||
                renewal.UserId != subscription.UserId ||
                !IsScheduledDate(
                    subscription.NextBillingDate,
                    renewal.OccurrenceDate,
                    subscription.BillingFrequency,
                    PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                        subscription.EveryNMonths,
                        subscription.BillingFrequency),
                    subscription.NextBillingDate.Day,
                    SubscriptionLifecycleCalculator.GetLastBillableDate(
                        subscription.EndDate,
                        subscription.CancellationEffectiveDate))) ||
            subscriptionRenewals.GroupBy(renewal => new
            {
                renewal.SubscriptionId,
                renewal.OccurrenceDate,
            }).Any(group => group.Count() > 1))
        {
            throw Failure("Subscription renewals must be unique occurrences on their anchored schedule.");
        }

        var invalidSubscriptionRenewalTransaction = await (
            from renewal in db.SubscriptionRenewals
            join subscription in db.Subscriptions on renewal.SubscriptionId equals subscription.Id
            join transaction in db.Transactions on renewal.TransactionId equals transaction.Id
            join account in db.Accounts on transaction.AccountId equals account.Id
            where renewal.UserId != subscription.UserId ||
                  renewal.UserId != account.UserId ||
                  renewal.Amount != transaction.Amount ||
                  renewal.Currency != transaction.Currency ||
                  renewal.OccurrenceDate != transaction.TransactionDate ||
                  transaction.TransactionType != TransactionType.Expense ||
                  transaction.TransferToAccountId.HasValue
            select renewal.Id).AnyAsync(ct);
        var reusedSubscriptionRenewalTransaction = await (
            from renewal in db.SubscriptionRenewals
            join contribution in db.RecurringContributions
                on renewal.TransactionId equals contribution.TransactionId
            select renewal.Id).AnyAsync(ct);
        if (invalidSubscriptionRenewalTransaction || reusedSubscriptionRenewalTransaction)
        {
            throw Failure(
                "Subscription renewals must match their owner and one dedicated canonical expense transaction.");
        }

        foreach (var subscription in subscriptionRows)
        {
            var resolvedOccurrences = occurrenceSkips
                .Where(skip => skip.SubscriptionId == subscription.Id)
                .Select(skip => skip.OccurrenceDate)
                .ToHashSet();
            foreach (var renewal in subscriptionRenewals
                         .Where(renewal => renewal.SubscriptionId == subscription.Id)
                         .OrderBy(renewal => renewal.OccurrenceDate))
            {
                var expected = RecurrenceCalculator.GetNextOutstandingOccurrence(
                    subscription.NextBillingDate,
                    subscription.BillingFrequency,
                    resolvedOccurrences,
                    PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                        subscription.EveryNMonths,
                        subscription.BillingFrequency),
                    subscription.NextBillingDate.Day,
                    SubscriptionLifecycleCalculator.GetLastBillableDate(
                        subscription.EndDate,
                        subscription.CancellationEffectiveDate));
                if (expected != renewal.OccurrenceDate)
                {
                    throw Failure(
                        "Subscription renewal history must resolve occurrences in anchored cadence order.");
                }

                resolvedOccurrences.Add(renewal.OccurrenceDate);
            }

            if (subscription.CancellationEffectiveDate is { } cancellationDate)
            {
                var expectedCancellation = RecurrenceCalculator.GetNextOutstandingOccurrence(
                    subscription.NextBillingDate,
                    subscription.BillingFrequency,
                    resolvedOccurrences,
                    PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                        subscription.EveryNMonths,
                        subscription.BillingFrequency),
                    subscription.NextBillingDate.Day,
                    subscription.EndDate);
                if (expectedCancellation != cancellationDate)
                {
                    throw Failure(
                        "Subscription cancellation must stop the next outstanding renewal.");
                }
            }
        }

        if (await db.RecurringInvestments.AnyAsync(
                item => item.InstrumentName == string.Empty ||
                        (item.ExpectedAnnualReturnPercent.HasValue &&
                         (item.ExpectedAnnualReturnPercent.Value < 0m ||
                          item.ExpectedAnnualReturnPercent.Value > 100m)),
                ct) ||
            await db.RecurringSavings.AnyAsync(
                item => item.ExpectedAnnualReturnPercent.HasValue &&
                        (item.ExpectedAnnualReturnPercent.Value < 0m ||
                         item.ExpectedAnnualReturnPercent.Value > 100m),
                ct))
        {
            throw Failure("Recurring contribution plans contain invalid instrument or return assumptions.");
        }

        var invalidInvestmentAssetLink = await (
            from investment in db.RecurringInvestments
            join asset in db.Assets on investment.AssetId equals (Guid?)asset.Id
            where investment.UserId != asset.UserId ||
                  (asset.Category != AssetCategory.Investment && asset.Category != AssetCategory.Retirement)
            select investment.Id).AnyAsync(ct);
        var invalidInvestmentGoalLink = await (
            from investment in db.RecurringInvestments
            join goal in db.Goals on investment.GoalId equals (Guid?)goal.Id
            where investment.UserId != goal.UserId
            select investment.Id).AnyAsync(ct);
        var invalidSavingGoalLink = await (
            from saving in db.RecurringSavings
            join goal in db.Goals on saving.GoalId equals (Guid?)goal.Id
            where saving.UserId != goal.UserId
            select saving.Id).AnyAsync(ct);
        var invalidSavingAccounts = await (
            from saving in db.RecurringSavings
            join source in db.Accounts on saving.SourceAccountId equals (Guid?)source.Id
            join destination in db.Accounts on saving.BankAccountId equals (Guid?)destination.Id
            where source.Id == destination.Id ||
                  saving.UserId != source.UserId ||
                  saving.UserId != destination.UserId ||
                  source.Currency != destination.Currency ||
                  saving.Currency != source.Currency
            select saving.Id).AnyAsync(ct);
        if (invalidInvestmentAssetLink || invalidInvestmentGoalLink || invalidSavingGoalLink || invalidSavingAccounts)
            throw Failure("Recurring contribution links must remain inside one household and currency.");

        if (await db.RecurringContributions.AnyAsync(
            contribution =>
                contribution.Amount <= 0m ||
                (contribution.RecurringInvestmentId.HasValue == contribution.RecurringSavingId.HasValue) ||
                (contribution.GoalName == null) != (contribution.GoalAmount == null) ||
                (contribution.GoalAmount.HasValue && contribution.GoalAmount.Value <= 0m),
            ct))
        {
            throw Failure("Recurring contribution evidence contains an invalid schedule or goal snapshot.");
        }

        var invalidContributionTransaction = await (
            from contribution in db.RecurringContributions
            join transaction in db.Transactions on contribution.TransactionId equals transaction.Id
            join source in db.Accounts on transaction.AccountId equals source.Id
            where contribution.UserId != source.UserId ||
                  contribution.Amount != transaction.Amount ||
                  contribution.Currency != transaction.Currency ||
                  contribution.OccurrenceDate != transaction.TransactionDate
            select contribution.Id).AnyAsync(ct);
        var invalidInvestmentContribution = await (
            from contribution in db.RecurringContributions
            join investment in db.RecurringInvestments
                on contribution.RecurringInvestmentId equals (Guid?)investment.Id
            join transaction in db.Transactions on contribution.TransactionId equals transaction.Id
            where contribution.UserId != investment.UserId ||
                  transaction.TransactionType != TransactionType.Investment ||
                  transaction.AccountId != investment.DebitAccountId ||
                  transaction.TransferToAccountId.HasValue
            select contribution.Id).AnyAsync(ct);
        var invalidSavingContribution = await (
            from contribution in db.RecurringContributions
            join saving in db.RecurringSavings on contribution.RecurringSavingId equals (Guid?)saving.Id
            join transaction in db.Transactions on contribution.TransactionId equals transaction.Id
            where contribution.UserId != saving.UserId ||
                  transaction.TransactionType != TransactionType.Transfer ||
                  transaction.AccountId != saving.SourceAccountId ||
                  transaction.TransferToAccountId != saving.BankAccountId
            select contribution.Id).AnyAsync(ct);
        var invalidContributionGoal = await (
            from contribution in db.RecurringContributions
            join goal in db.Goals on contribution.GoalId equals (Guid?)goal.Id
            where contribution.UserId != goal.UserId ||
                  contribution.GoalCurrency != goal.Currency
            select contribution.Id).AnyAsync(ct);
        if (invalidContributionTransaction || invalidInvestmentContribution ||
            invalidSavingContribution || invalidContributionGoal)
        {
            throw Failure("Recurring contributions must match their owner, schedule, goal, and canonical transaction.");
        }

        var recurringCurrencyMismatch = await (
            from rule in db.RecurringTransactions
            join account in db.Accounts on rule.AccountId equals account.Id
            where rule.Currency != account.Currency
            select rule.Id).AnyAsync(ct);
        if (recurringCurrencyMismatch)
            throw Failure("Recurring transaction currency must match its account.");

        var invalidAccountOwner = await (
            from account in db.Accounts
            join owner in db.HouseholdMembers on account.OwnerId equals (Guid?)owner.Id
            where account.UserId != owner.UserId
            select account.Id).AnyAsync(ct);
        if (invalidAccountOwner)
            throw Failure("Account ownership must remain inside its user profile.");

        var tagNames = await db.Tags
            .Select(tag => tag.Name)
            .ToListAsync(ct);
        if (tagNames.Any(name => !CanonicalLabelPolicy.IsValid(name)) ||
            tagNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != tagNames.Count)
        {
            throw Failure("Tag names must be non-empty and unique ignoring case.");
        }

        if (await db.SetupProgress.AnyAsync(
            progress => progress.SchemaVersion != SetupProgress.CurrentSchemaVersion,
            ct))
        {
            throw Failure("The setup state uses an unsupported schema.");
        }

        if (await db.AssetValuationSnapshots.AnyAsync(
            valuation => valuation.Amount < 0 || valuation.Source == string.Empty,
            ct))
        {
            throw Failure("Asset valuations require a non-negative amount and provenance source.");
        }

        var invalidSupersession = await (
            from valuation in db.AssetValuationSnapshots
            join prior in db.AssetValuationSnapshots
                on valuation.SupersedesSnapshotId equals (Guid?)prior.Id
            where valuation.AssetId != prior.AssetId
            select valuation.Id).AnyAsync(ct);
        if (invalidSupersession)
            throw Failure("A valuation correction must supersede a snapshot of the same asset.");

        var ownershipRows = await db.AssetOwnerships
            .Select(ownership => new
            {
                ownership.AssetId,
                ownership.HouseholdMemberId,
                ownership.SharePercentage,
            })
            .ToListAsync(ct);
        foreach (var ownership in ownershipRows)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                AssetOwnership.ValidateSharePercentage(ownership.SharePercentage);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw Failure("Asset ownership shares require positive, at most 100 percent, four-decimal values.");
            }
        }
        var assetIds = await db.Assets.Select(asset => asset.Id).ToListAsync(ct);
        if (assetIds.Any(assetId =>
                ownershipRows.Where(ownership => ownership.AssetId == assetId).Sum(ownership => ownership.SharePercentage) != 100m) ||
            ownershipRows.GroupBy(ownership => new { ownership.AssetId, ownership.HouseholdMemberId }).Any(group => group.Count() > 1))
        {
            throw Failure("Every asset requires unique ownership shares totaling 100 percent.");
        }

        var invalidAssetOwner = await (
            from ownership in db.AssetOwnerships
            join asset in db.Assets on ownership.AssetId equals asset.Id
            join member in db.HouseholdMembers
                on ownership.HouseholdMemberId equals (Guid?)member.Id
            where asset.UserId != member.UserId
            select ownership.Id).AnyAsync(ct);
        if (invalidAssetOwner)
            throw Failure("Asset ownership must remain inside its household.");

        if (await db.Liabilities.AnyAsync(
            liability =>
                liability.OutstandingAmount < 0 ||
                liability.AnnualInterestRate < 0 ||
                liability.AnnualInterestRate > 100,
            ct))
        {
            throw Failure("Liability balances and interest rates are outside their valid range.");
        }

        var invalidSecuredAsset = await (
            from liability in db.Liabilities
            join asset in db.Assets on liability.SecuredAssetId equals (Guid?)asset.Id
            where liability.UserId != asset.UserId
            select liability.Id).AnyAsync(ct);
        var invalidLinkedEmi = await (
            from liability in db.Liabilities
            join emi in db.LoanEmis on liability.LoanEmiId equals (Guid?)emi.Id
            where liability.UserId != emi.UserId
            select liability.Id).AnyAsync(ct);
        if (invalidSecuredAsset || invalidLinkedEmi)
            throw Failure("Liability links must remain inside their household.");
    }

    private static async Task ValidateSupportedEnumsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        // Query mapped provider values before materialization can accept numeric or case aliases.
        var accountTypeValues = Enum.GetValues<AccountType>();
        var alertSeverityValues = Enum.GetValues<AlertSeverity>();
        var alertTypeValues = Enum.GetValues<AlertType>();
        var assetCategoryValues = Enum.GetValues<AssetCategory>();
        var assetValuationMethodValues = Enum.GetValues<AssetValuationMethod>();
        var budgetRevisionKindValues = Enum.GetValues<BudgetRevisionKind>();
        var currencyValues = Enum.GetValues<Currency>();
        var frequencyValues = Enum.GetValues<Frequency>();
        var goalRevisionKindValues = Enum.GetValues<GoalRevisionKind>();
        var investmentInstrumentTypeValues = Enum.GetValues<InvestmentInstrumentType>();
        var ledgerDirectionValues = Enum.GetValues<LedgerDirection>();
        var liabilityCategoryValues = Enum.GetValues<LiabilityCategory>();
        var loanClosureKindValues = Enum.GetValues<LoanClosureKind>();
        var loanEmiEventTypeValues = Enum.GetValues<LoanEmiEventType>();
        var loanPrepaymentStrategyValues = Enum.GetValues<LoanPrepaymentStrategy>();
        var loanRateChangeStrategyValues = Enum.GetValues<LoanRateChangeStrategy>();
        var quickStartMethodValues = Enum.GetValues<QuickStartMethod>();
        var quickStartStepFlagsValues = Enumerable.Range(0, (int)QuickStartStepFlags.All + 1)
            .Where(value => (value & ~(int)QuickStartStepFlags.All) == 0)
            .Select(value => (QuickStartStepFlags)value).ToArray();
        var savingInstrumentTypeValues = Enum.GetValues<SavingInstrumentType>();
        var setupStateValues = Enum.GetValues<SetupState>();
        var setupStepFlagsValues = Enumerable.Range(0, (int)SetupStepFlags.All + 1)
            .Where(value => (value & ~(int)SetupStepFlags.All) == 0)
            .Select(value => (SetupStepFlags)value).ToArray();
        var spendingNatureValues = Enum.GetValues<SpendingNature>();
        var statementImportRowResolutionValues = Enum.GetValues<StatementImportRowResolution>();
        var statementReviewActionValues = Enum.GetValues<StatementReviewAction>();
        var subscriptionLifecycleEventTypeValues = Enum.GetValues<SubscriptionLifecycleEventType>();
        var themePreferenceValues = Enum.GetValues<ThemePreference>();
        var transactionTypeValues = Enum.GetValues<TransactionType>();
        var valuationConfidenceValues = Enum.GetValues<ValuationConfidence>();

        if (await db.Accounts.AnyAsync(
            row => !accountTypeValues.Contains(row.AccountType) ||
                !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("Accounts contain an unsupported persisted enum representation.");

        if (await db.Assets.AnyAsync(
            row => !assetCategoryValues.Contains(row.Category),
            ct))
            throw Failure("Assets contain an unsupported persisted enum representation.");

        if (await db.AssetValuationSnapshots.AnyAsync(
            row => !valuationConfidenceValues.Contains(row.Confidence) ||
                !currencyValues.Contains(row.Currency) ||
                !assetValuationMethodValues.Contains(row.Method),
            ct))
            throw Failure("AssetValuationSnapshots contain an unsupported persisted enum representation.");

        if (await db.Budgets.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !frequencyValues.Contains(row.Frequency),
            ct))
            throw Failure("Budgets contain an unsupported persisted enum representation.");

        if (await db.BudgetRevisions.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !frequencyValues.Contains(row.Frequency) ||
                !budgetRevisionKindValues.Contains(row.RevisionKind),
            ct))
            throw Failure("BudgetRevisions contain an unsupported persisted enum representation.");

        if (await db.CategoryPresentationPreferences.AnyAsync(
            row => !spendingNatureValues.Contains(row.Nature) ||
                !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("CategoryPresentationPreferences contain an unsupported persisted enum representation.");

        if (await db.ExchangeRates.AnyAsync(
            row => !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("ExchangeRates contain an unsupported persisted enum representation.");

        if (await db.FinancialAlerts.AnyAsync(
            row => !alertTypeValues.Contains(row.AlertType) ||
                !alertSeverityValues.Contains(row.Severity),
            ct))
            throw Failure("FinancialAlerts contain an unsupported persisted enum representation.");

        if (await db.Goals.AnyAsync(
            row => !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("Goals contain an unsupported persisted enum representation.");

        if (await db.GoalRevisions.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !goalRevisionKindValues.Contains(row.RevisionKind),
            ct))
            throw Failure("GoalRevisions contain an unsupported persisted enum representation.");

        if (await db.IncomeSources.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !frequencyValues.Contains(row.Frequency),
            ct))
            throw Failure("IncomeSources contain an unsupported persisted enum representation.");

        if (await db.LedgerEntries.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !ledgerDirectionValues.Contains(row.Direction),
            ct))
            throw Failure("LedgerEntries contain an unsupported persisted enum representation.");

        if (await db.Liabilities.AnyAsync(
            row => !liabilityCategoryValues.Contains(row.Category) ||
                !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("Liabilities contain an unsupported persisted enum representation.");

        if (await db.LoanEmis.AnyAsync(
            row => (row.ClosureKind.HasValue && !loanClosureKindValues.Contains(row.ClosureKind.Value)) ||
                !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("LoanEmis contain an unsupported persisted enum representation.");

        if (await db.LoanEmiServicingEvents.AnyAsync(
            row => !loanEmiEventTypeValues.Contains(row.EventType) ||
                (row.PrepaymentStrategy.HasValue && !loanPrepaymentStrategyValues.Contains(row.PrepaymentStrategy.Value)) ||
                (row.RateChangeStrategy.HasValue && !loanRateChangeStrategyValues.Contains(row.RateChangeStrategy.Value)),
            ct))
            throw Failure("LoanEmiServicingEvents contain an unsupported persisted enum representation.");

        if (await db.MerchantAliases.AnyAsync(
            row => !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("MerchantAliases contain an unsupported persisted enum representation.");

        if (await db.RecurringContributions.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                (row.GoalCurrency.HasValue && !currencyValues.Contains(row.GoalCurrency.Value)),
            ct))
            throw Failure("RecurringContributions contain an unsupported persisted enum representation.");

        if (await db.RecurringExpenses.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !frequencyValues.Contains(row.Frequency),
            ct))
            throw Failure("RecurringExpenses contain an unsupported persisted enum representation.");

        if (await db.RecurringInvestments.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !investmentInstrumentTypeValues.Contains(row.InstrumentType),
            ct))
            throw Failure("RecurringInvestments contain an unsupported persisted enum representation.");

        if (await db.RecurringSavings.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !savingInstrumentTypeValues.Contains(row.InstrumentType),
            ct))
            throw Failure("RecurringSavings contain an unsupported persisted enum representation.");

        if (await db.RecurringTransactions.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !frequencyValues.Contains(row.Frequency) ||
                !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("RecurringTransactions contain an unsupported persisted enum representation.");

        if (await db.SetupProgress.AnyAsync(
            row => !setupStepFlagsValues.Contains(row.CompletedSteps) ||
                !quickStartStepFlagsValues.Contains(row.QuickStartCompletedSteps) ||
                !quickStartMethodValues.Contains(row.QuickStartMethod) ||
                !setupStateValues.Contains(row.QuickStartState) ||
                !setupStepFlagsValues.Contains(row.SkippedSteps) ||
                !setupStateValues.Contains(row.State),
            ct))
            throw Failure("SetupProgress contain an unsupported persisted enum representation.");

        if (await db.StatementImports.AnyAsync(
            row => !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("StatementImports contain an unsupported persisted enum representation.");

        if (await db.StatementImportRows.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !statementImportRowResolutionValues.Contains(row.Resolution) ||
                !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("StatementImportRows contain an unsupported persisted enum representation.");

        if (await db.StatementReviewDecisions.AnyAsync(
            row => !statementReviewActionValues.Contains(row.Action),
            ct))
            throw Failure("StatementReviewDecisions contain an unsupported persisted enum representation.");

        if (await db.Subscriptions.AnyAsync(
            row => !frequencyValues.Contains(row.BillingFrequency) ||
                !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("Subscriptions contain an unsupported persisted enum representation.");

        if (await db.SubscriptionLifecycleEvents.AnyAsync(
            row => !subscriptionLifecycleEventTypeValues.Contains(row.EventType),
            ct))
            throw Failure("SubscriptionLifecycleEvents contain an unsupported persisted enum representation.");

        if (await db.SubscriptionPriceChanges.AnyAsync(
            row => !currencyValues.Contains(row.NewCurrency) ||
                (row.PreviousCurrency.HasValue && !currencyValues.Contains(row.PreviousCurrency.Value)),
            ct))
            throw Failure("SubscriptionPriceChanges contain an unsupported persisted enum representation.");

        if (await db.SubscriptionRenewals.AnyAsync(
            row => !currencyValues.Contains(row.Currency),
            ct))
            throw Failure("SubscriptionRenewals contain an unsupported persisted enum representation.");

        if (await db.TransactionCaptureDefaults.AnyAsync(
            row => !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("TransactionCaptureDefaults contain an unsupported persisted enum representation.");

        if (await db.TransactionCaptureTemplates.AnyAsync(
            row => !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("TransactionCaptureTemplates contain an unsupported persisted enum representation.");

        if (await db.Transactions.AnyAsync(
            row => !currencyValues.Contains(row.Currency) ||
                !transactionTypeValues.Contains(row.TransactionType),
            ct))
            throw Failure("Transactions contain an unsupported persisted enum representation.");

        if (await db.Users.AnyAsync(
            row => !currencyValues.Contains(row.PreferredCurrency) ||
                !themePreferenceValues.Contains(row.ThemePreference),
            ct))
            throw Failure("Users contain an unsupported persisted enum representation.");

    }

    private static async Task ValidateBudgetsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var budgets = await db.Budgets.AsNoTracking()
            .Include(budget => budget.Revisions)
            .ToListAsync(ct);
        if (budgets.Any(budget =>
                budget.LimitAmount <= 0m ||
                decimal.Round(budget.LimitAmount, 2) != budget.LimitAmount ||
                string.IsNullOrWhiteSpace(budget.Category) ||
                budget.Category.Length > 50 ||
                budget.EndDate.HasValue && budget.EndDate.Value < budget.StartDate ||
                !Enum.IsDefined(budget.Currency) ||
                !Enum.IsDefined(budget.Frequency)))
        {
            throw Failure("Budget definitions contain an invalid amount, category, currency, cadence, or date range.");
        }

        var duplicateActiveCategory = budgets
            .Where(budget => budget.IsActive)
            .GroupBy(
                budget => (budget.UserId, budget.Category.Trim().ToLowerInvariant()))
            .Any(group => group.Count() > 1);
        if (duplicateActiveCategory)
            throw Failure("Only one active budget may exist for a category.");

        foreach (var budget in budgets)
        {
            var revisions = budget.Revisions.OrderBy(revision => revision.Sequence).ToList();
            if (revisions.Count == 0 ||
                revisions[0].RevisionKind is not (
                    BudgetRevisionKind.Created or BudgetRevisionKind.MigratedSnapshot))
            {
                throw Failure("Every budget requires an initial revision snapshot.");
            }

            for (var index = 0; index < revisions.Count; index++)
            {
                var revision = revisions[index];
                if (revision.Sequence != index + 1 ||
                    revision.BudgetId != budget.Id ||
                    revision.UserId != budget.UserId ||
                    revision.Category != budget.Category ||
                    revision.Currency != budget.Currency ||
                    revision.StartDate != budget.StartDate ||
                    revision.LimitAmount <= 0m ||
                    decimal.Round(revision.LimitAmount, 2) != revision.LimitAmount ||
                    revision.EndDate.HasValue && revision.EndDate.Value < revision.StartDate ||
                    !Enum.IsDefined(revision.RevisionKind) ||
                    !Enum.IsDefined(revision.Currency) ||
                    !Enum.IsDefined(revision.Frequency) ||
                    index > 0 && revision.RevisionKind is (
                        BudgetRevisionKind.Created or BudgetRevisionKind.MigratedSnapshot) ||
                    index > 0 && revision.RecordedAtUtc < revisions[index - 1].RecordedAtUtc ||
                    revision.RevisionKind == BudgetRevisionKind.Archived &&
                        (revision.IsActive || index != revisions.Count - 1))
                {
                    throw Failure("Budget revision history is not contiguous, immutable, or internally consistent.");
                }
            }

            var latest = revisions[^1];
            if (latest.LimitAmount != budget.LimitAmount ||
                latest.Frequency != budget.Frequency ||
                latest.EndDate != budget.EndDate ||
                latest.IsActive != budget.IsActive ||
                budget.IsActive && latest.RevisionKind == BudgetRevisionKind.Archived ||
                !budget.IsActive &&
                    revisions[0].RevisionKind != BudgetRevisionKind.MigratedSnapshot &&
                    latest.RevisionKind != BudgetRevisionKind.Archived)
            {
                throw Failure("The current budget definition must match its latest revision snapshot.");
            }
        }
    }

    private static async Task ValidateGoalsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var goals = await db.Goals.AsNoTracking()
            .Include(goal => goal.Revisions)
            .ToListAsync(ct);
        var goalContributions = await db.RecurringContributions.AsNoTracking()
            .Where(contribution => contribution.GoalId.HasValue)
            .Select(contribution => new
            {
                GoalId = contribution.GoalId!.Value,
                contribution.GoalAmount,
                contribution.GoalCurrency,
            })
            .ToListAsync(ct);
        if (goalContributions.Any(contribution =>
                contribution.GoalAmount is not > 0m ||
                !contribution.GoalCurrency.HasValue))
        {
            throw Failure("Linked goal contributions require a positive goal-currency snapshot.");
        }

        var recordedByGoal = goalContributions
            .GroupBy(contribution => contribution.GoalId)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(contribution => contribution.GoalAmount!.Value));

        foreach (var goal in goals)
        {
            var recorded = recordedByGoal.GetValueOrDefault(goal.Id);
            if (string.IsNullOrWhiteSpace(goal.Name) ||
                goal.Name.Length > 100 ||
                goal.TargetAmount <= 0m ||
                goal.SavedAmount < 0m ||
                goal.ManualSavedAmount < 0m ||
                decimal.Round(goal.TargetAmount, 2) != goal.TargetAmount ||
                decimal.Round(goal.SavedAmount, 2) != goal.SavedAmount ||
                decimal.Round(goal.ManualSavedAmount, 2) != goal.ManualSavedAmount ||
                goal.StartDate == default ||
                goal.TargetDate.HasValue && goal.TargetDate.Value < goal.StartDate ||
                !Enum.IsDefined(goal.Currency) ||
                goal.SavedAmount != goal.ManualSavedAmount + recorded ||
                goal.IsCompleted != (goal.SavedAmount >= goal.TargetAmount) ||
                goalContributions.Any(contribution =>
                    contribution.GoalId == goal.Id && contribution.GoalCurrency != goal.Currency))
            {
                throw Failure("Goal definitions and cached progress must match manual and contribution evidence.");
            }

            var revisions = goal.Revisions.OrderBy(revision => revision.Sequence).ToList();
            if (revisions.Count == 0 ||
                revisions[0].RevisionKind is not (
                    GoalRevisionKind.Created or GoalRevisionKind.MigratedSnapshot))
            {
                throw Failure("Every goal requires an initial revision snapshot.");
            }

            for (var index = 0; index < revisions.Count; index++)
            {
                var revision = revisions[index];
                if (revision.Sequence != index + 1 ||
                    revision.GoalId != goal.Id ||
                    revision.UserId != goal.UserId ||
                    revision.Currency != goal.Currency ||
                    revision.StartDate != goal.StartDate ||
                    string.IsNullOrWhiteSpace(revision.Name) ||
                    revision.Name.Length > 100 ||
                    revision.TargetAmount <= 0m ||
                    revision.ManualSavedAmount < 0m ||
                    decimal.Round(revision.TargetAmount, 2) != revision.TargetAmount ||
                    decimal.Round(revision.ManualSavedAmount, 2) != revision.ManualSavedAmount ||
                    revision.TargetDate.HasValue && revision.TargetDate.Value < revision.StartDate ||
                    !Enum.IsDefined(revision.RevisionKind) ||
                    !Enum.IsDefined(revision.Currency) ||
                    index > 0 && revision.RevisionKind is (
                        GoalRevisionKind.Created or GoalRevisionKind.MigratedSnapshot) ||
                    index > 0 && revision.RecordedAtUtc < revisions[index - 1].RecordedAtUtc ||
                    revision.RevisionKind == GoalRevisionKind.Archived &&
                        (!revision.IsArchived || index != revisions.Count - 1))
                {
                    throw Failure("Goal revision history is not contiguous, immutable, or internally consistent.");
                }
            }

            var latest = revisions[^1];
            if (latest.Name != goal.Name ||
                latest.TargetAmount != goal.TargetAmount ||
                latest.ManualSavedAmount != goal.ManualSavedAmount ||
                latest.TargetDate != goal.TargetDate ||
                latest.IconKey != goal.IconKey ||
                latest.IsArchived != goal.IsArchived ||
                goal.IsArchived &&
                    revisions[0].RevisionKind != GoalRevisionKind.MigratedSnapshot &&
                    latest.RevisionKind != GoalRevisionKind.Archived ||
                !goal.IsArchived && latest.RevisionKind == GoalRevisionKind.Archived)
            {
                throw Failure("The current goal definition must match its latest revision snapshot.");
            }
        }
    }

    private static async Task ValidateStatementImportsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var statements = await db.StatementImports.AsNoTracking()
            .Include(statement => statement.Account)
            .Include(statement => statement.Rows)
                .ThenInclude(row => row.Transaction)
                    .ThenInclude(transaction => transaction.TransactionTags)
                        .ThenInclude(link => link.Tag)
            .ToListAsync(ct);
        var allRows = statements.SelectMany(statement => statement.Rows).ToList();

        foreach (var statement in statements)
        {
            if (statement.Account.UserId != statement.UserId ||
                statement.Account.Currency != statement.Currency ||
                statement.PeriodStart > statement.PeriodEnd ||
                statement.SourceFileName.Length is 0 or > 200 ||
                !StatementImportService.IsSupportedSchemaVersion(statement.SchemaVersion) ||
                !IsSha256(statement.ContentSha256) ||
                statement.Rows.Count == 0 ||
                statement.StatementCredits != statement.Rows
                    .Where(row => row.TransactionType == TransactionType.Income)
                    .Sum(row => row.Amount) ||
                statement.StatementDebits != statement.Rows
                    .Where(row => row.TransactionType == TransactionType.Expense)
                    .Sum(row => row.Amount) ||
                statement.OpeningBalance + statement.StatementCredits - statement.StatementDebits !=
                    statement.ClosingBalance ||
                statement.Rows.Select(row => row.RowNumber).Distinct().Count() != statement.Rows.Count ||
                statement.Rows.Select(row => row.ReferenceKey).Distinct().Count() != statement.Rows.Count)
            {
                throw Failure("Statement imports contain invalid ownership, period, movement, or file evidence.");
            }

            foreach (var row in statement.Rows)
            {
                var transaction = row.Transaction;
                var transactionTags = transaction.TransactionTags
                    .Select(link => link.Tag.Name)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var rowTags = string.IsNullOrWhiteSpace(row.Tags)
                    ? []
                    : row.Tags.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                var expectedReferenceKey = HashStatementFields(
                    row.AccountId.ToString("N"),
                    row.SourceReference.ToUpperInvariant());
                var expectedDeduplicationKey = HashStatementFields(
                    row.AccountId.ToString("N"),
                    row.SourceReference.ToUpperInvariant(),
                    row.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    row.TransactionType.ToString(),
                    row.Amount.ToString("F2", CultureInfo.InvariantCulture),
                    row.Currency.ToString(),
                    row.Category,
                    row.Note ?? string.Empty,
                    string.Join('|', rowTags),
                    row.RunningBalance?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty);

                if (row.AccountId != statement.AccountId ||
                    row.TransactionDate < statement.PeriodStart ||
                    row.TransactionDate > statement.PeriodEnd ||
                    row.Currency != statement.Currency ||
                    row.TransactionType is not (TransactionType.Income or TransactionType.Expense) ||
                    row.Amount <= 0m ||
                    decimal.Round(row.Amount, 2) != row.Amount ||
                    row.RowNumber < 2 ||
                    row.SourceReference.Length is 0 or > 120 ||
                    row.ReferenceKey != expectedReferenceKey ||
                    row.DeduplicationKey != expectedDeduplicationKey ||
                    !CategoryThemeConfig.TransactionCategoryKeys.Contains(row.Category) ||
                    row.Category == "transfer" ||
                    row.CreatedAtUtc != statement.ImportedAtUtc ||
                    transaction.AccountId != row.AccountId ||
                    transaction.TransactionDate != row.TransactionDate ||
                    transaction.TransactionType != row.TransactionType ||
                    transaction.Amount != row.Amount ||
                    transaction.Currency != row.Currency ||
                    !transaction.Category.Equals(row.Category, StringComparison.OrdinalIgnoreCase) ||
                    transaction.Note != row.Note ||
                    transaction.IsOpeningBalance ||
                    transaction.RecurringTransactionId.HasValue ||
                    transaction.ReversalOfTransactionId.HasValue ||
                    !transactionTags.SequenceEqual(rowTags, StringComparer.OrdinalIgnoreCase))
                {
                    throw Failure("Statement import rows do not match their immutable source and transaction snapshots.");
                }

                if (row.Resolution == StatementImportRowResolution.SkippedDuplicate &&
                    !allRows.Any(prior =>
                        prior.Id != row.Id &&
                        prior.AccountId == row.AccountId &&
                        prior.ReferenceKey == row.ReferenceKey &&
                        prior.DeduplicationKey == row.DeduplicationKey &&
                        prior.TransactionId == row.TransactionId &&
                        prior.StatementImport.ImportedAtUtc <= statement.ImportedAtUtc))
                {
                    throw Failure("A skipped statement duplicate requires matching prior reconciliation evidence.");
                }
            }
        }
    }

    private static string HashStatementFields(params string[] fields)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', fields))));

    private static async Task ValidateCategoryPresentationAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var userIds = await db.Users.AsNoTracking()
            .Select(user => user.Id)
            .ToHashSetAsync(ct);
        var preferences = await db.CategoryPresentationPreferences.AsNoTracking()
            .ToListAsync(ct);
        if (preferences
            .GroupBy(preference => new
            {
                preference.UserId,
                preference.TransactionType,
                preference.CanonicalCategoryKey,
            })
            .Any(group => group.Count() > 1))
        {
            throw Failure("Category presentation preferences must be unique per profile, type, and canonical key.");
        }

        foreach (var preference in preferences)
        {
            try
            {
                var aliases = CategoryPresentationAliasSerializer.Deserialize(
                    preference.SearchAliasesJson);
                var normalizedAliases = CategoryPresentationPolicy.NormalizeAliases(aliases);
                CategoryPresentationPolicy.ValidateUpdate(
                    preference.TransactionType,
                    preference.CanonicalCategoryKey,
                    preference.DisplayNameOverride,
                    preference.GroupKey,
                    preference.IconKey,
                    preference.ColorHex,
                    preference.IsVisible,
                    preference.Nature,
                    aliases,
                    preference.SortOrder);

                if (preference.Id == Guid.Empty ||
                    preference.UserId == Guid.Empty ||
                    !userIds.Contains(preference.UserId) ||
                    preference.CreatedAtUtc == default ||
                    preference.UpdatedAtUtc < preference.CreatedAtUtc ||
                    preference.SearchAliasesJson.Length > 1024 ||
                    preference.DisplayNameOverride is not null &&
                        (preference.DisplayNameOverride.Length == 0 ||
                         preference.DisplayNameOverride != preference.DisplayNameOverride.Trim()) ||
                    !aliases.SequenceEqual(normalizedAliases, StringComparer.Ordinal))
                {
                    throw new InvalidDataException("Category preference ownership, timestamps, or normalization are invalid.");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                throw Failure($"Category presentation preference {preference.Id} is invalid: {ex.Message}");
            }
        }
    }

    private static async Task ValidateStatementReviewsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var aliases = await db.MerchantAliases.AsNoTracking().ToListAsync(ct);
        foreach (var alias in aliases)
        {
            if (alias.Id == Guid.Empty ||
                alias.TransactionType is not (TransactionType.Income or TransactionType.Expense) ||
                string.IsNullOrWhiteSpace(alias.AliasText) ||
                alias.AliasText.Length > 120 ||
                alias.NormalizedAlias != MerchantAliasMatcher.Normalize(alias.AliasText) ||
                alias.NormalizedAlias.Length is < 2 or > 120 ||
                !CategoryThemeConfig.GetTransactionCategoryKeys(alias.TransactionType)
                    .Contains(alias.Category, StringComparer.OrdinalIgnoreCase) ||
                !HasCanonicalLabels(alias.Labels) ||
                alias.CreatedAtUtc == default ||
                alias.UpdatedAtUtc < alias.CreatedAtUtc)
            {
                throw Failure("Merchant aliases contain invalid deterministic local mappings.");
            }
        }

        var decisions = await db.StatementReviewDecisions.AsNoTracking()
            .Include(decision => decision.StatementImportRow)
                .ThenInclude(row => row.StatementImport)
                    .ThenInclude(statement => statement.Account)
            .Include(decision => decision.Transaction)
                .ThenInclude(transaction => transaction.Account)
            .Include(decision => decision.Transaction)
                .ThenInclude(transaction => transaction.TransactionTags)
                    .ThenInclude(link => link.Tag)
            .Include(decision => decision.MerchantAlias)
            .Include(decision => decision.ReversesDecision)
            .ToListAsync(ct);
        foreach (var decision in decisions)
        {
            var row = decision.StatementImportRow;
            var transaction = decision.Transaction;
            var transactionLabels = string.Join('|', transaction.TransactionTags
                .Select(link => link.Tag.Name)
                .Order(StringComparer.OrdinalIgnoreCase));
            var categoriesAreValid = CategoryThemeConfig.GetTransactionCategoryKeys(row.TransactionType)
                .Contains(decision.PreviousCategory, StringComparer.OrdinalIgnoreCase) &&
                CategoryThemeConfig.GetTransactionCategoryKeys(row.TransactionType)
                    .Contains(decision.SelectedCategory, StringComparer.OrdinalIgnoreCase);
            if (decision.Id == Guid.Empty ||
                !Enum.IsDefined(decision.Action) ||
                decision.RecordedAtUtc == default ||
                string.IsNullOrWhiteSpace(decision.MatchReason) ||
                decision.MatchReason.Length > 300 ||
                !categoriesAreValid ||
                !HasCanonicalLabels(decision.PreviousLabels) ||
                !HasCanonicalLabels(decision.SelectedLabels) ||
                row.StatementImport.UserId != decision.UserId ||
                row.StatementImport.Account.UserId != decision.UserId ||
                transaction.Account.UserId != decision.UserId ||
                transaction.AccountId != row.AccountId ||
                transaction.TransactionType != row.TransactionType ||
                transaction.TransactionDate != row.TransactionDate ||
                transaction.Amount != row.Amount ||
                transaction.Currency != row.Currency ||
                transaction.Note != row.Note ||
                !transaction.Category.Equals(decision.SelectedCategory, StringComparison.OrdinalIgnoreCase) ||
                transactionLabels != decision.SelectedLabels ||
                decision.MerchantAlias is not null &&
                    (decision.MerchantAlias.UserId != decision.UserId ||
                     decision.MerchantAlias.TransactionType != row.TransactionType))
            {
                throw Failure("Statement review decisions do not match their profile, source, or correction snapshots.");
            }

            if (decision.Action == StatementReviewAction.Applied &&
                    (!transaction.SupersedesTransactionId.HasValue || decision.ReversesDecisionId.HasValue) ||
                decision.Action == StatementReviewAction.Dismissed &&
                    (decision.PreviousCategory != decision.SelectedCategory ||
                     decision.PreviousLabels != decision.SelectedLabels ||
                     decision.ReversesDecisionId.HasValue) ||
                decision.Action == StatementReviewAction.Undone &&
                    (decision.ReversesDecision is null ||
                     decision.ReversesDecision.Action == StatementReviewAction.Undone ||
                     decision.ReversesDecision.UserId != decision.UserId ||
                     decision.ReversesDecision.StatementImportRowId != decision.StatementImportRowId ||
                     decision.RecordedAtUtc < decision.ReversesDecision.RecordedAtUtc))
            {
                throw Failure("Statement review apply, dismiss, or undo evidence has an invalid shape.");
            }
        }

        var reversedIds = decisions
            .Where(decision => decision.ReversesDecisionId.HasValue)
            .Select(decision => decision.ReversesDecisionId!.Value)
            .ToHashSet();
        if (decisions
            .Where(decision => decision.Action != StatementReviewAction.Undone && !reversedIds.Contains(decision.Id))
            .GroupBy(decision => decision.StatementImportRowId)
            .Any(group => group.Count() > 1))
        {
            throw Failure("A statement row cannot have more than one active review decision.");
        }
    }

    private static bool HasCanonicalLabels(string value)
    {
        if (value.Length > 500)
            return false;
        if (string.IsNullOrEmpty(value))
            return true;
        var labels = value.Split('|', StringSplitOptions.None);
        return labels.Length <= 20 &&
               labels.All(label =>
                   CanonicalLabelPolicy.IsValid(label)) &&
               labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() == labels.Length &&
               value == string.Join('|', labels.Order(StringComparer.OrdinalIgnoreCase));
    }

    private static bool IsSha256(string value)
        => value.Length == 64 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static async Task ValidateTransactionCaptureAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var accounts = (await db.Accounts.AsNoTracking().ToListAsync(ct))
            .ToDictionary(account => account.Id);
        var defaults = await db.TransactionCaptureDefaults.AsNoTracking().ToListAsync(ct);
        if (defaults.Any(item =>
                item.UpdatedAtUtc == default ||
                !HasValidCaptureChoice(
                    item.UserId,
                    item.TransactionType,
                    item.AccountId,
                    item.Category,
                    item.TransferToAccountId,
                    accounts)))
        {
            throw Failure("Transaction capture defaults contain invalid or cross-household choices.");
        }

        var templates = await db.TransactionCaptureTemplates.AsNoTracking().ToListAsync(ct);
        if (templates.Any(item =>
                item.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(item.Name) ||
                item.Name.Length > 80 ||
                item.Amount <= 0m ||
                item.Amount > 9_999_999_999_999_999.99m ||
                decimal.Round(item.Amount, 2) != item.Amount ||
                item.CreatedAtUtc == default ||
                !HasValidCaptureChoice(
                    item.UserId,
                    item.TransactionType,
                    item.AccountId,
                    item.Category,
                    item.TransferToAccountId,
                    accounts)) ||
            templates.GroupBy(item => item.UserId).Any(group => group.Count() > 24) ||
            templates.GroupBy(
                    item => (item.UserId, item.Name.Trim()),
                    new CaptureTemplateNameComparer())
                .Any(group => group.Count() > 1))
        {
            throw Failure("Fast-capture templates contain invalid, duplicate, or cross-household choices.");
        }
    }

    private static bool HasValidCaptureChoice(
        Guid userId,
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId,
        IReadOnlyDictionary<Guid, Account> accounts)
    {
        if (transactionType is not (
                TransactionType.Expense or
                TransactionType.Income or
                TransactionType.Transfer) ||
            !accounts.TryGetValue(accountId, out var source) ||
            source.UserId != userId ||
            string.IsNullOrWhiteSpace(category) ||
            category.Length > 50 ||
            !CategoryThemeConfig.GetTransactionCategoryKeys(transactionType).Contains(
                category,
                StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (transactionType != TransactionType.Transfer)
            return !transferToAccountId.HasValue;

        return transferToAccountId.HasValue &&
               transferToAccountId.Value != accountId &&
               accounts.TryGetValue(transferToAccountId.Value, out var destination) &&
               destination.UserId == userId &&
               destination.Currency == source.Currency;
    }

    private sealed class CaptureTemplateNameComparer
        : IEqualityComparer<(Guid UserId, string Name)>
    {
        public bool Equals(
            (Guid UserId, string Name) x,
            (Guid UserId, string Name) y)
            => x.UserId == y.UserId &&
               string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((Guid UserId, string Name) value)
            => HashCode.Combine(
                value.UserId,
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.Name));
    }

    private static async Task ValidateTransactionSplitsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var transactions = await db.Transactions.AsNoTracking()
            .Include(transaction => transaction.Splits)
            .ToListAsync(ct);
        var protectedTransactionIds = new HashSet<Guid>(
            await db.RecurringContributions.AsNoTracking()
                .Select(item => item.TransactionId)
                .Concat(db.SubscriptionRenewals.AsNoTracking().Select(item => item.TransactionId))
                .Concat(db.LoanEmiServicingEvents.AsNoTracking()
                    .Where(item => item.TransactionId.HasValue)
                    .Select(item => item.TransactionId!.Value))
                .ToListAsync(ct));

        foreach (var transaction in transactions)
        {
            var splits = transaction.Splits.OrderBy(split => split.SortOrder).ToList();
            if (splits.Count == 0)
            {
                if (transaction.Category == "split")
                    throw Failure("A split transaction requires category allocations.");
                continue;
            }

            if (transaction.Category != "split" ||
                transaction.TransactionType != TransactionType.Expense ||
                transaction.IsOpeningBalance ||
                transaction.RecurringTransactionId.HasValue ||
                protectedTransactionIds.Contains(transaction.Id) ||
                splits.Count is < 2 or > 20 ||
                splits.Sum(split => split.Amount) != transaction.Amount)
            {
                throw Failure("Split allocations require one ordinary expense and must total its amount exactly.");
            }

            var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < splits.Count; index++)
            {
                var split = splits[index];
                if (split.Amount <= 0m ||
                    decimal.Round(split.Amount, 2) != split.Amount ||
                    split.SortOrder != index ||
                    split.CreatedAtUtc != transaction.CreatedAtUtc ||
                    string.IsNullOrWhiteSpace(split.Category) ||
                    split.Category.Length > 50 ||
                    split.Category is "split" or "transfer" or "opening-balance" ||
                    !categories.Add(split.Category))
                {
                    throw Failure("Transaction split rows contain invalid, duplicate, or reordered allocation evidence.");
                }
            }
        }
    }

    private static async Task ValidateTransactionCorrectionsAsync(
        KanakkupillaDbContext db,
        CancellationToken ct)
    {
        var transactions = await db.Transactions.AsNoTracking()
            .Include(transaction => transaction.LedgerEntries)
            .Include(transaction => transaction.Splits)
            .ToListAsync(ct);
        var byId = transactions.ToDictionary(transaction => transaction.Id);
        var accountOwners = await db.Accounts.AsNoTracking()
            .ToDictionaryAsync(account => account.Id, account => account.UserId, ct);
        var protectedTransactionIds = new HashSet<Guid>(
            await db.RecurringContributions.AsNoTracking()
                .Select(item => item.TransactionId)
                .Concat(db.SubscriptionRenewals.AsNoTracking().Select(item => item.TransactionId))
                .Concat(db.LoanEmiServicingEvents.AsNoTracking()
                    .Where(item => item.TransactionId.HasValue)
                    .Select(item => item.TransactionId!.Value))
                .ToListAsync(ct));

        foreach (var transaction in transactions)
        {
            var hasReversalLink = transaction.ReversalOfTransactionId.HasValue;
            var hasReplacementLink = transaction.SupersedesTransactionId.HasValue;
            var hasCorrectionMetadata = !string.IsNullOrWhiteSpace(transaction.CorrectionReason) &&
                transaction.CorrectionReason.Length <= 300 &&
                transaction.CorrectionRecordedAtUtc.HasValue;
            if (hasReversalLink == hasReplacementLink || !hasCorrectionMetadata)
            {
                if (!hasReversalLink && !hasReplacementLink &&
                    transaction.CorrectionReason is null &&
                    !transaction.CorrectionRecordedAtUtc.HasValue)
                {
                    continue;
                }

                throw Failure("Transaction correction rows require one link, a reason, and a UTC record time.");
            }

            var originalId = transaction.ReversalOfTransactionId ?? transaction.SupersedesTransactionId!.Value;
            if (originalId == transaction.Id || !byId.TryGetValue(originalId, out var original))
                throw Failure("Transaction correction evidence must reference an existing different transaction.");
            if (original.ReversalOfTransactionId.HasValue)
                throw Failure("A reversal cannot itself be corrected or replaced.");
            if (transaction.IsOpeningBalance || transaction.RecurringTransactionId.HasValue ||
                protectedTransactionIds.Contains(transaction.Id) ||
                original.IsOpeningBalance || original.RecurringTransactionId.HasValue ||
                protectedTransactionIds.Contains(original.Id))
            {
                throw Failure("System-owned financial evidence cannot participate in a manual correction chain.");
            }
            if (!accountOwners.TryGetValue(transaction.AccountId, out var ownerId) ||
                !accountOwners.TryGetValue(original.AccountId, out var originalOwnerId) ||
                ownerId != originalOwnerId)
            {
                throw Failure("Transaction corrections must remain inside one profile.");
            }
            if (transaction.CorrectionRecordedAtUtc <= original.CreatedAtUtc ||
                transaction.CreatedAtUtc != transaction.CorrectionRecordedAtUtc)
            {
                throw Failure("Transaction correction evidence must be append-only and chronologically ordered.");
            }

            if (hasReversalLink)
            {
                if (!HasMatchingTransactionSnapshot(original, transaction) ||
                    !HasExpectedReversalPostings(transaction))
                {
                    throw Failure("A transaction reversal must preserve and exactly counter the original snapshot.");
                }
            }
            else
            {
                var reversal = transactions.SingleOrDefault(item => item.ReversalOfTransactionId == original.Id);
                if (reversal is null ||
                    reversal.CorrectionReason != transaction.CorrectionReason ||
                    reversal.CorrectionRecordedAtUtc != transaction.CorrectionRecordedAtUtc)
                {
                    throw Failure("A corrected transaction requires a matching reversal and replacement pair.");
                }
            }
        }

        if (transactions
            .Where(transaction => transaction.ReversalOfTransactionId.HasValue)
            .GroupBy(transaction => transaction.ReversalOfTransactionId)
            .Any(group => group.Count() != 1) ||
            transactions
                .Where(transaction => transaction.SupersedesTransactionId.HasValue)
                .GroupBy(transaction => transaction.SupersedesTransactionId)
                .Any(group => group.Count() != 1))
        {
            throw Failure("A transaction may have at most one reversal and one replacement.");
        }

        foreach (var transaction in transactions.Where(item => item.SupersedesTransactionId.HasValue))
        {
            var visited = new HashSet<Guid> { transaction.Id };
            var current = transaction;
            while (current.SupersedesTransactionId is { } priorId)
            {
                if (!visited.Add(priorId) || !byId.TryGetValue(priorId, out var prior))
                    throw Failure("Transaction correction chains must be acyclic and complete.");
                current = prior;
            }
        }
    }

    private static bool HasMatchingTransactionSnapshot(Transaction original, Transaction reversal)
        => reversal.AccountId == original.AccountId &&
           reversal.Amount == original.Amount &&
           reversal.Currency == original.Currency &&
           reversal.TransactionType == original.TransactionType &&
           reversal.Category == original.Category &&
           reversal.Note == original.Note &&
           reversal.TransactionDate == original.TransactionDate &&
           reversal.TransferToAccountId == original.TransferToAccountId &&
           HasMatchingSplits(original, reversal);

    private static bool HasMatchingSplits(Transaction original, Transaction reversal)
    {
        var originalSplits = original.Splits.OrderBy(split => split.SortOrder).ToList();
        var reversalSplits = reversal.Splits.OrderBy(split => split.SortOrder).ToList();
        return originalSplits.Count == reversalSplits.Count &&
               originalSplits.Zip(reversalSplits).All(pair =>
                   pair.First.Category == pair.Second.Category &&
                   pair.First.Amount == pair.Second.Amount &&
                   pair.First.SortOrder == pair.Second.SortOrder);
    }

    private static bool HasExpectedReversalPostings(Transaction reversal)
        => reversal.TransactionType switch
        {
            TransactionType.Income =>
                reversal.LedgerEntries.Count == 1 &&
                reversal.LedgerEntries.Single().AccountId == reversal.AccountId &&
                reversal.LedgerEntries.Single().Direction == LedgerDirection.Debit,
            TransactionType.Expense or TransactionType.Investment =>
                reversal.LedgerEntries.Count == 1 &&
                reversal.LedgerEntries.Single().AccountId == reversal.AccountId &&
                reversal.LedgerEntries.Single().Direction == LedgerDirection.Credit,
            TransactionType.Transfer =>
                reversal.TransferToAccountId.HasValue &&
                reversal.LedgerEntries.Count == 2 &&
                reversal.LedgerEntries.Count(entry =>
                    entry.AccountId == reversal.AccountId &&
                    entry.Direction == LedgerDirection.Credit) == 1 &&
                reversal.LedgerEntries.Count(entry =>
                    entry.AccountId == reversal.TransferToAccountId &&
                    entry.Direction == LedgerDirection.Debit) == 1,
            _ => false,
        };

    private static InvalidOperationException Failure(string message)
        => new($"Database invariant validation failed: {message}");

    private static int CountScheduleLinks(RecurringOccurrenceSkip item)
        => (item.LoanEmiId.HasValue ? 1 : 0) +
           (item.SubscriptionId.HasValue ? 1 : 0) +
           (item.RecurringExpenseId.HasValue ? 1 : 0) +
           (item.RecurringInvestmentId.HasValue ? 1 : 0) +
           (item.RecurringSavingId.HasValue ? 1 : 0);

    private static string GetOccurrenceSkipKey(RecurringOccurrenceSkip item)
        => $"{item.LoanEmiId}:{item.SubscriptionId}:{item.RecurringExpenseId}:" +
           $"{item.RecurringInvestmentId}:{item.RecurringSavingId}:{item.OccurrenceDate:yyyy-MM-dd}";

    private static bool IsValidOccurrenceSkip(
        RecurringOccurrenceSkip item,
        IReadOnlyDictionary<Guid, LoanEmi> emis,
        IReadOnlyDictionary<Guid, Subscription> subscriptions,
        IReadOnlyDictionary<Guid, RecurringExpense> expenses,
        IReadOnlyDictionary<Guid, RecurringInvestment> investments,
        IReadOnlyDictionary<Guid, RecurringSaving> savings)
    {
        if (item.LoanEmiId is { } emiId && emis.TryGetValue(emiId, out var emi))
        {
            return item.UserId == emi.UserId && IsScheduledDate(
                emi.StartDate,
                item.OccurrenceDate,
                Frequency.Monthly,
                1,
                emi.DueDayOfMonth,
                emi.EndDate);
        }
        if (item.SubscriptionId is { } subscriptionId &&
            subscriptions.TryGetValue(subscriptionId, out var subscription))
        {
            return item.UserId == subscription.UserId && IsScheduledDate(
                subscription.NextBillingDate,
                item.OccurrenceDate,
                subscription.BillingFrequency,
                PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                    subscription.EveryNMonths,
                    subscription.BillingFrequency),
                subscription.NextBillingDate.Day,
                SubscriptionLifecycleCalculator.GetLastBillableDate(
                    subscription.EndDate,
                    subscription.CancellationEffectiveDate));
        }
        if (item.RecurringExpenseId is { } expenseId && expenses.TryGetValue(expenseId, out var expense))
        {
            return item.UserId == expense.UserId && IsScheduledDate(
                expense.StartDate,
                item.OccurrenceDate,
                expense.Frequency,
                PhaseOneFinanceCalculator.EffectiveEveryNMonths(expense.EveryNMonths, expense.Frequency),
                expense.DueDayOfMonth,
                expense.EndDate);
        }
        if (item.RecurringInvestmentId is { } investmentId &&
            investments.TryGetValue(investmentId, out var investment))
        {
            return item.UserId == investment.UserId && IsScheduledDate(
                investment.StartDate ?? DateOnly.FromDateTime(investment.CreatedAtUtc),
                item.OccurrenceDate,
                Frequency.Monthly,
                investment.EveryNMonths,
                (investment.StartDate ?? DateOnly.FromDateTime(investment.CreatedAtUtc)).Day,
                investment.EndDate);
        }
        if (item.RecurringSavingId is { } savingId && savings.TryGetValue(savingId, out var saving))
        {
            return item.UserId == saving.UserId && IsScheduledDate(
                saving.StartDate ?? DateOnly.FromDateTime(saving.CreatedAtUtc),
                item.OccurrenceDate,
                Frequency.Monthly,
                saving.EveryNMonths,
                (saving.StartDate ?? DateOnly.FromDateTime(saving.CreatedAtUtc)).Day,
                saving.EndDate);
        }

        return false;
    }

    private static bool IsScheduledDate(
        DateOnly anchor,
        DateOnly occurrence,
        Frequency frequency,
        int everyNMonths,
        int? dayOfMonth,
        DateOnly? endDate)
        => RecurrenceCalculator.GetNextOccurrence(
            anchor,
            occurrence,
            frequency,
            everyNMonths,
            dayOfMonth,
            endDate) == occurrence;

    private static bool HasValidCancellationShape(Subscription item)
    {
        var hasCancellation = item.CancellationEffectiveDate.HasValue;
        var hasCompleteCancellation = hasCancellation &&
            !string.IsNullOrWhiteSpace(item.CancellationReason) &&
            item.CancellationReason.Length <= 300 &&
            item.CancellationRequestedAtUtc.HasValue &&
            item.WasActiveBeforeCancellation.HasValue &&
            item.WasAutoRenewingBeforeCancellation.HasValue &&
            !item.IsAutoRenewing &&
            !item.IsActive;
        var hasNoCancellation = !hasCancellation &&
            item.CancellationReason is null &&
            item.CancellationRequestedAtUtc is null &&
            item.WasActiveBeforeCancellation is null &&
            item.WasAutoRenewingBeforeCancellation is null;
        return hasCompleteCancellation || hasNoCancellation;
    }

    private static bool HasValidLoanClosureShape(LoanEmi item)
    {
        var hasClosure = item.ClosureDate.HasValue;
        var completeClosure = hasClosure &&
            item.ClosureKind.HasValue &&
            Enum.IsDefined(item.ClosureKind.Value) &&
            !string.IsNullOrWhiteSpace(item.ClosureReason) &&
            item.ClosureReason.Length <= 300 &&
            item.ClosedAtUtc.HasValue &&
            item.OutstandingAmount == 0m &&
            item.EmiAmount == 0m &&
            item.RemainingMonths == 0 &&
            !item.IsActive;
        var noClosure = !hasClosure &&
            !item.ClosureKind.HasValue &&
            item.ClosureReason is null &&
            !item.ClosedAtUtc.HasValue;
        return completeClosure || noClosure;
    }

    private static bool HasValidLoanServicingShape(LoanEmiServicingEvent item)
    {
        if (!Enum.IsDefined(item.EventType) ||
            item.PreviousOutstandingAmount < 0m || item.NewOutstandingAmount < 0m ||
            item.PreviousAnnualInterestRate is < 0m or > 100m ||
            item.NewAnnualInterestRate is < 0m or > 100m ||
            item.PreviousEmiAmount < 0m || item.NewEmiAmount < 0m ||
            item.PreviousRemainingMonths < 0 || item.NewRemainingMonths < 0)
        {
            return false;
        }

        var isPayment = item.EventType is LoanEmiEventType.ScheduledPayment or LoanEmiEventType.Prepayment;
        if (isPayment != item.TransactionId.HasValue ||
            isPayment != item.PaymentAmount.HasValue ||
            isPayment != item.PrincipalComponent.HasValue ||
            isPayment != item.InterestComponent.HasValue)
        {
            return false;
        }

        if (isPayment)
        {
            if (item.PaymentAmount <= 0m || item.PrincipalComponent < 0m || item.InterestComponent < 0m ||
                item.PaymentAmount != item.PrincipalComponent + item.InterestComponent ||
                item.NewOutstandingAmount != item.PreviousOutstandingAmount - item.PrincipalComponent ||
                item.NewAnnualInterestRate != item.PreviousAnnualInterestRate ||
                !item.PreviousIsActive)
            {
                return false;
            }

            if (item.NewOutstandingAmount == 0m)
            {
                if (item.NewEmiAmount != 0m || item.NewRemainingMonths != 0 || item.NewIsActive)
                    return false;
            }
            else if (item.NewEmiAmount <= 0m || item.NewRemainingMonths <= 0 || !item.NewIsActive)
            {
                return false;
            }
        }

        return item.EventType switch
        {
            LoanEmiEventType.ScheduledPayment =>
                item.PrepaymentStrategy is null && item.RateChangeStrategy is null &&
                (item.NewOutstandingAmount == 0m ||
                 item.NewEmiAmount == item.PreviousEmiAmount &&
                 item.NewRemainingMonths == Math.Max(0, item.PreviousRemainingMonths - 1)),
            LoanEmiEventType.Prepayment =>
                item.PrepaymentStrategy.HasValue && Enum.IsDefined(item.PrepaymentStrategy.Value) &&
                item.RateChangeStrategy is null && item.InterestComponent == 0m &&
                item.PrincipalComponent == item.PaymentAmount,
            LoanEmiEventType.RateChanged =>
                item.TransactionId is null && item.PrepaymentStrategy is null &&
                item.RateChangeStrategy.HasValue && Enum.IsDefined(item.RateChangeStrategy.Value) &&
                item.NewAnnualInterestRate != item.PreviousAnnualInterestRate &&
                item.NewOutstandingAmount == item.PreviousOutstandingAmount &&
                item.PreviousIsActive && item.NewIsActive &&
                item.NewEmiAmount > 0m && item.NewRemainingMonths > 0,
            LoanEmiEventType.ClosedExternally =>
                item.TransactionId is null && item.PrepaymentStrategy is null && item.RateChangeStrategy is null &&
                item.PreviousOutstandingAmount > 0m && item.NewOutstandingAmount == 0m &&
                item.NewAnnualInterestRate == item.PreviousAnnualInterestRate &&
                item.NewEmiAmount == 0m && item.NewRemainingMonths == 0 && !item.NewIsActive,
            LoanEmiEventType.Reopened =>
                item.TransactionId is null && item.PrepaymentStrategy is null && item.RateChangeStrategy is null &&
                item.PreviousOutstandingAmount == 0m && item.PreviousEmiAmount == 0m &&
                item.PreviousRemainingMonths == 0 && !item.PreviousIsActive &&
                item.NewOutstandingAmount > 0m && item.NewEmiAmount > 0m && item.NewRemainingMonths > 0,
            _ => false,
        };
    }

    private static bool LoanSnapshotsMatch(
        LoanEmiServicingEvent previous,
        LoanEmiServicingEvent current)
        => previous.NewOutstandingAmount == current.PreviousOutstandingAmount &&
           previous.NewAnnualInterestRate == current.PreviousAnnualInterestRate &&
           previous.NewEmiAmount == current.PreviousEmiAmount &&
           previous.NewRemainingMonths == current.PreviousRemainingMonths &&
           previous.NewIsActive == current.PreviousIsActive;

    private static bool LoanClosureMatchesLatestEvent(LoanEmi loan, LoanEmiServicingEvent latest)
    {
        if (!loan.ClosureDate.HasValue)
            return latest.EventType != LoanEmiEventType.ClosedExternally && latest.NewOutstandingAmount > 0m;

        if (loan.ClosureDate != latest.EffectiveDate || loan.ClosedAtUtc != latest.RecordedAtUtc)
            return false;
        return loan.ClosureKind switch
        {
            LoanClosureKind.PaidOff => latest.EventType is
                LoanEmiEventType.ScheduledPayment or LoanEmiEventType.Prepayment &&
                latest.NewOutstandingAmount == 0m,
            LoanClosureKind.SettledExternally => latest.EventType == LoanEmiEventType.ClosedExternally,
            _ => false,
        };
    }
}
