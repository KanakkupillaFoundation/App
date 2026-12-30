using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Owns asset, valuation, ownership, liability, and canonical net-worth behavior.
/// Conversion is deliberately strict: missing local rates make the snapshot incomplete
/// instead of silently inventing a fallback.
/// </summary>
public sealed class BalanceSheetService : IBalanceSheetService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly IBalanceSheetRepository _balanceSheet;
    private readonly IAccountRepository _accounts;
    private readonly ILoanEmiRepository _loanEmis;
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly IHouseholdMemberRepository _members;
    private readonly TimeProvider _timeProvider;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;

    public BalanceSheetService(
        ICurrentUserProvider currentUser,
        IBalanceSheetRepository balanceSheet,
        IAccountRepository accounts,
        ILoanEmiRepository loanEmis,
        IExchangeRateRepository exchangeRates,
        IHouseholdMemberRepository members,
        TimeProvider timeProvider,
        IValuationExchangeRateSource? valuationExchangeRates = null)
    {
        _currentUser = currentUser;
        _balanceSheet = balanceSheet;
        _accounts = accounts;
        _loanEmis = loanEmis;
        _exchangeRates = exchangeRates;
        _members = members;
        _timeProvider = timeProvider;
        _valuationExchangeRates = valuationExchangeRates;
    }

    public async Task<BalanceSheetSnapshotDto> GetSnapshotAsync(CancellationToken ct = default)
    {
        var currentUser = await _currentUser.GetSnapshotAsync(ct);
        if (currentUser.UserId is not { } userId)
            return BalanceSheetSnapshotDto.Empty(currentUser.PreferredCurrency);

        var assets = await _balanceSheet.GetAssetsByUserIdAsync(userId, ct);
        var liabilities = await _balanceSheet.GetLiabilitiesByUserIdAsync(userId, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId, ct);
        var balances = await _accounts.GetCurrentBalancesAsync(accounts.Select(account => account.Id), ct);
        var loanEmis = await _loanEmis.GetByUserIdAsync(userId, ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId, ct);

        var baseCurrency = currentUser.PreferredCurrency;
        var rates = rateSnapshot.RatesToInr;
        var missingRates = new HashSet<Currency>();
        var lines = new List<NetWorthLineDto>();
        var cashAndAccounts = 0m;
        var investments = 0m;
        var otherAssets = 0m;
        var liabilityTotal = 0m;

        foreach (var account in accounts)
        {
            balances.TryGetValue(account.Id, out var balance);
            if (!TryAddLine(
                    "Cash and accounts",
                    account.Id,
                    account.Name,
                    balance,
                    account.Currency,
                    baseCurrency,
                    "Canonical account ledger balance",
                    null,
                    rates,
                    rateSnapshot.Provenance,
                    missingRates,
                    lines,
                    out var converted))
            {
                continue;
            }

            cashAndAccounts += converted;
        }

        foreach (var asset in assets.Where(asset => !asset.IsArchived))
        {
            var latest = GetLatestValuation(asset);
            if (latest is null) continue;

            var component = IsInvestment(asset.Category) ? "Investments" : "Other assets";
            if (!TryAddLine(
                    component,
                    asset.Id,
                    asset.Name,
                    latest.Amount,
                    latest.Currency,
                    baseCurrency,
                    $"{latest.Method}: {latest.Source}",
                    latest.AsOfDate,
                    rates,
                    rateSnapshot.Provenance,
                    missingRates,
                    lines,
                    out var converted))
            {
                continue;
            }

            if (IsInvestment(asset.Category)) investments += converted;
            else otherAssets += converted;
        }

        var ownedLoanEmis = loanEmis.ToDictionary(emi => emi.Id);
        var representedLoanEmis = new HashSet<Guid>();

        foreach (var liability in liabilities.Where(liability => !liability.IsArchived))
        {
            var amount = liability.OutstandingAmount;
            var currency = liability.Currency;
            var provenance = "Manual liability balance";

            if (liability.LoanEmiId is { } loanEmiId &&
                ownedLoanEmis.TryGetValue(loanEmiId, out var linkedEmi) &&
                representedLoanEmis.Add(loanEmiId))
            {
                amount = GetOutstandingAmount(linkedEmi);
                currency = linkedEmi.Currency;
                provenance = "Linked EMI outstanding balance";
            }

            if (TryAddLine(
                    "Liabilities",
                    liability.Id,
                    liability.Name,
                    amount,
                    currency,
                    baseCurrency,
                    provenance,
                    null,
                    rates,
                    rateSnapshot.Provenance,
                    missingRates,
                    lines,
                    out var converted))
            {
                liabilityTotal += converted;
            }
        }

        foreach (var loanEmi in ownedLoanEmis.Values.Where(emi => !emi.IsArchived && !representedLoanEmis.Contains(emi.Id)))
        {
            if (TryAddLine(
                    "Liabilities",
                    loanEmi.Id,
                    loanEmi.Name,
                    GetOutstandingAmount(loanEmi),
                    loanEmi.Currency,
                    baseCurrency,
                    "Tracked EMI outstanding balance",
                    null,
                    rates,
                    rateSnapshot.Provenance,
                    missingRates,
                    lines,
                    out var converted))
            {
                liabilityTotal += converted;
            }
        }

        var assetDtos = assets
            .OrderBy(asset => asset.IsArchived)
            .ThenBy(asset => asset.Name)
            .Select(MapAssetSummary)
            .ToList();
        var liabilityDtos = liabilities
            .OrderBy(liability => liability.IsArchived)
            .ThenBy(liability => liability.Name)
            .Select(liability => MapLiability(liability, assets))
            .ToList();
        var totalAssets = cashAndAccounts + investments + otherAssets;

        return new BalanceSheetSnapshotDto(
            baseCurrency,
            cashAndAccounts,
            investments,
            otherAssets,
            totalAssets,
            liabilityTotal,
            totalAssets - liabilityTotal,
            missingRates.Count == 0,
            missingRates.OrderBy(currency => currency).ToList(),
            lines.OrderBy(line => line.Component).ThenBy(line => line.Name).ToList(),
            assetDtos,
            liabilityDtos,
            rateSnapshot.Provenance);
    }

    public async Task<AssetDetailDto?> GetAssetAsync(Guid assetId, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return null;

        var asset = await _balanceSheet.GetAssetByIdAsync(userId.Value, assetId, ct);
        return asset is null ? null : MapAssetDetail(asset);
    }

    public async Task<Guid> CreateAssetAsync(CreateAssetDto input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = await RequireCurrentUserAsync(ct);
        var now = UtcNow();
        var asset = Asset.Create(userId, input.Name, input.Category, input.Notes, now);
        var ownerships = await BuildOwnershipsAsync(userId, asset.Id, input.Ownerships, now, ct);
        var valuation = input.InitialValuation is null
            ? null
            : CreateValuation(asset.Id, input.InitialValuation, null, now);

        await _balanceSheet.AddAssetAsync(asset, ownerships, valuation, ct);
        return asset.Id;
    }

    public async Task UpdateAssetAsync(Guid assetId, UpdateAssetDto input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = await RequireCurrentUserAsync(ct);
        var asset = await RequireAssetAsync(userId, assetId, ct);
        if (asset.IsArchived) throw new InvalidOperationException("Archived assets cannot be edited.");

        var now = UtcNow();
        var ownerships = await BuildOwnershipsAsync(userId, asset.Id, input.Ownerships, now, ct);
        asset.UpdateDetails(input.Name, input.Category, input.Notes, now);
        await _balanceSheet.UpdateAssetAsync(asset, ownerships, ct);
    }

    public async Task ArchiveAssetAsync(Guid assetId, CancellationToken ct = default)
    {
        var userId = await RequireCurrentUserAsync(ct);
        var asset = await RequireAssetAsync(userId, assetId, ct);
        if (asset.IsArchived) return;

        var liabilities = await _balanceSheet.GetLiabilitiesByUserIdAsync(userId, ct);
        if (liabilities.Any(liability => !liability.IsArchived && liability.SecuredAssetId == assetId))
            throw new InvalidOperationException("Unlink or archive liabilities secured by this asset first.");

        asset.Archive(UtcNow());
        await _balanceSheet.UpdateAssetAsync(asset, replacementOwnerships: null, ct);
    }

    public async Task<Guid> RecordValuationAsync(
        Guid assetId,
        AssetValuationInputDto input,
        Guid? supersedesSnapshotId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = await RequireCurrentUserAsync(ct);
        var asset = await RequireAssetAsync(userId, assetId, ct);
        if (asset.IsArchived) throw new InvalidOperationException("Archived assets cannot be revalued.");

        if (supersedesSnapshotId is { } supersededId)
        {
            var superseded = asset.Valuations.FirstOrDefault(value => value.Id == supersededId)
                ?? throw new KeyNotFoundException("The valuation being corrected was not found for this asset.");
            if (asset.Valuations.Any(value => value.SupersedesSnapshotId == supersededId))
                throw new InvalidOperationException("That valuation has already been superseded.");
            if (input.AsOfDate != superseded.AsOfDate)
                throw new InvalidOperationException("A correction must preserve the original valuation date.");
        }

        var valuation = CreateValuation(assetId, input, supersedesSnapshotId, UtcNow());
        await _balanceSheet.AddValuationAsync(valuation, ct);
        return valuation.Id;
    }

    public async Task<Guid> CreateLiabilityAsync(SaveLiabilityDto input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = await RequireCurrentUserAsync(ct);
        await ValidateLiabilityLinksAsync(userId, input, exceptLiabilityId: null, ct);

        var liability = Liability.Create(
            userId,
            input.Name,
            input.Category,
            input.OutstandingAmount,
            input.Currency,
            input.AnnualInterestRate,
            input.SecuredAssetId,
            input.LoanEmiId,
            input.Notes,
            UtcNow());
        await _balanceSheet.AddLiabilityAsync(liability, ct);
        return liability.Id;
    }

    public async Task UpdateLiabilityAsync(Guid liabilityId, SaveLiabilityDto input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = await RequireCurrentUserAsync(ct);
        var liability = await RequireLiabilityAsync(userId, liabilityId, ct);
        if (liability.IsArchived) throw new InvalidOperationException("Archived liabilities cannot be edited.");
        await ValidateLiabilityLinksAsync(userId, input, liabilityId, ct);

        liability.UpdateDetails(
            input.Name,
            input.Category,
            input.OutstandingAmount,
            input.Currency,
            input.AnnualInterestRate,
            input.SecuredAssetId,
            input.LoanEmiId,
            input.Notes,
            UtcNow());
        await _balanceSheet.UpdateLiabilityAsync(liability, ct);
    }

    public async Task ArchiveLiabilityAsync(Guid liabilityId, CancellationToken ct = default)
    {
        var userId = await RequireCurrentUserAsync(ct);
        var liability = await RequireLiabilityAsync(userId, liabilityId, ct);
        if (liability.IsArchived) return;

        liability.Archive(UtcNow());
        await _balanceSheet.UpdateLiabilityAsync(liability, ct);
    }

    private async Task<IReadOnlyCollection<AssetOwnership>> BuildOwnershipsAsync(
        Guid userId,
        Guid assetId,
        IReadOnlyList<AssetOwnershipInputDto>? inputs,
        DateTime now,
        CancellationToken ct)
    {
        var normalized = inputs is { Count: > 0 }
            ? inputs
            : [new AssetOwnershipInputDto(null, 100m)];

        if (normalized.GroupBy(input => input.HouseholdMemberId).Any(group => group.Count() > 1))
            throw new InvalidOperationException("Each household owner can appear only once.");

        foreach (var input in normalized)
            AssetOwnership.ValidateSharePercentage(input.SharePercentage);

        var total = normalized.Sum(input => input.SharePercentage);
        if (total != 100m)
            throw new InvalidOperationException("Asset ownership shares must total exactly 100 percent.");

        var members = await _members.GetByUserIdAsync(userId, ct);
        var validMemberIds = members.Select(member => member.Id).ToHashSet();
        var unknownMember = normalized
            .Where(input => input.HouseholdMemberId.HasValue)
            .Select(input => input.HouseholdMemberId!.Value)
            .FirstOrDefault(memberId => !validMemberIds.Contains(memberId));
        if (unknownMember != Guid.Empty)
            throw new UnauthorizedAccessException("An asset owner does not belong to the current household.");

        return normalized
            .Select(input => AssetOwnership.Create(assetId, input.HouseholdMemberId, input.SharePercentage, now))
            .ToList();
    }

    private async Task ValidateLiabilityLinksAsync(
        Guid userId,
        SaveLiabilityDto input,
        Guid? exceptLiabilityId,
        CancellationToken ct)
    {
        if (input.SecuredAssetId is { } assetId)
        {
            var asset = await _balanceSheet.GetAssetByIdAsync(userId, assetId, ct)
                ?? throw new UnauthorizedAccessException("The secured asset does not belong to the current profile.");
            if (asset.IsArchived)
                throw new InvalidOperationException("An archived asset cannot secure a liability.");
        }

        if (input.LoanEmiId is not { } loanEmiId) return;

        var liabilities = await _balanceSheet.GetLiabilitiesByUserIdAsync(userId, ct);
        var preservesExistingLink = liabilities.Any(liability =>
            liability.Id == exceptLiabilityId && liability.LoanEmiId == loanEmiId);
        var loanEmis = await _loanEmis.GetByUserIdAsync(userId, ct);
        if (!loanEmis.Any(emi => emi.Id == loanEmiId && (preservesExistingLink || (emi.IsActive && !emi.IsArchived))))
            throw new UnauthorizedAccessException("The linked EMI is not active for the current profile.");

        if (liabilities.Any(liability =>
                !liability.IsArchived &&
                liability.Id != exceptLiabilityId &&
                liability.LoanEmiId == loanEmiId))
        {
            throw new InvalidOperationException("That EMI is already represented by another liability.");
        }
    }

    private AssetValuationSnapshot CreateValuation(
        Guid assetId,
        AssetValuationInputDto input,
        Guid? supersedesSnapshotId,
        DateTime now)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (input.AsOfDate > today)
            throw new InvalidOperationException("A valuation date cannot be in the future.");

        return AssetValuationSnapshot.Create(
            assetId,
            input.Amount,
            input.Currency,
            input.AsOfDate,
            input.Method,
            input.Source,
            input.Confidence,
            input.Notes,
            supersedesSnapshotId,
            now);
    }

    private async Task<Guid> RequireCurrentUserAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

    private async Task<Asset> RequireAssetAsync(Guid userId, Guid assetId, CancellationToken ct)
        => await _balanceSheet.GetAssetByIdAsync(userId, assetId, ct)
            ?? throw new KeyNotFoundException($"Asset {assetId} was not found.");

    private async Task<Liability> RequireLiabilityAsync(Guid userId, Guid liabilityId, CancellationToken ct)
        => await _balanceSheet.GetLiabilityByIdAsync(userId, liabilityId, ct)
            ?? throw new KeyNotFoundException($"Liability {liabilityId} was not found.");

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private static AssetSummaryDto MapAssetSummary(Asset asset)
    {
        var latest = GetLatestValuation(asset);
        return new AssetSummaryDto(
            asset.Id,
            asset.Name,
            asset.Category,
            latest?.Amount,
            latest?.Currency,
            latest?.AsOfDate,
            asset.Valuations.Count,
            asset.IsArchived);
    }

    private static AssetDetailDto MapAssetDetail(Asset asset)
    {
        var supersededIds = asset.Valuations
            .Where(value => value.SupersedesSnapshotId.HasValue)
            .Select(value => value.SupersedesSnapshotId!.Value)
            .ToHashSet();
        var ownerships = asset.Ownerships
            .OrderBy(ownership => ownership.HouseholdMember?.Name ?? string.Empty)
            .Select(ownership => new AssetOwnershipDto(
                ownership.Id,
                ownership.HouseholdMemberId,
                ownership.HouseholdMember?.Name ?? "Primary profile",
                ownership.SharePercentage))
            .ToList();
        var valuations = asset.Valuations
            .OrderByDescending(value => value.AsOfDate)
            .ThenByDescending(value => value.CreatedAtUtc)
            .Select(value => new AssetValuationDto(
                value.Id,
                value.Amount,
                value.Currency,
                value.AsOfDate,
                value.Method,
                value.Source,
                value.Confidence,
                value.Notes,
                value.SupersedesSnapshotId,
                value.CreatedAtUtc,
                supersededIds.Contains(value.Id)))
            .ToList();

        return new AssetDetailDto(
            asset.Id,
            asset.Name,
            asset.Category,
            asset.Notes,
            asset.IsArchived,
            ownerships,
            valuations);
    }

    private static LiabilitySummaryDto MapLiability(Liability liability, IReadOnlyList<Asset> assets)
        => new(
            liability.Id,
            liability.Name,
            liability.Category,
            liability.OutstandingAmount,
            liability.Currency,
            liability.AnnualInterestRate,
            liability.SecuredAssetId,
            assets.FirstOrDefault(asset => asset.Id == liability.SecuredAssetId)?.Name,
            liability.LoanEmiId,
            liability.Notes,
            liability.IsArchived);

    private static AssetValuationSnapshot? GetLatestValuation(Asset asset)
    {
        var superseded = asset.Valuations.Where(value => value.SupersedesSnapshotId.HasValue)
            .Select(value => value.SupersedesSnapshotId!.Value).ToHashSet();
        return asset.Valuations
            .Where(value => !superseded.Contains(value.Id))
            .OrderByDescending(value => value.AsOfDate)
            .ThenByDescending(value => value.CreatedAtUtc)
            .ThenByDescending(value => value.Id)
            .FirstOrDefault();
    }

    private static bool IsInvestment(AssetCategory category)
        => category is AssetCategory.Investment or AssetCategory.Retirement;

    private static decimal GetOutstandingAmount(LoanEmi loanEmi)
        => Math.Max(0m, loanEmi.OutstandingAmount);

    private async Task<ValuationExchangeRateSnapshotDto> GetRateSnapshotAsync(Guid userId, CancellationToken ct)
    {
        if (_valuationExchangeRates is not null)
            return await _valuationExchangeRates.GetSnapshotAsync(userId, ct);

        var rates = (await _exchangeRates.GetByUserIdAsync(userId, ct))
            .Where(rate => rate.IsActive && rate.RateToInr > 0m)
            .GroupBy(rate => rate.Currency)
            .ToImmutableDictionary(group => group.Key, group => group.OrderByDescending(rate => rate.UpdatedAtUtc).First().RateToInr)
            .SetItem(Currency.INR, 1m);
        return new ValuationExchangeRateSnapshotDto(rates, ValuationExchangeRateProvenanceDto.Manual);
    }

    private static bool TryAddLine(
        string component,
        Guid sourceId,
        string name,
        decimal sourceAmount,
        Currency sourceCurrency,
        Currency baseCurrency,
        string provenance,
        DateOnly? asOfDate,
        IReadOnlyDictionary<Currency, decimal> rates,
        ValuationExchangeRateProvenanceDto exchangeRateProvenance,
        ISet<Currency> missingRates,
        ICollection<NetWorthLineDto> lines,
        out decimal convertedAmount)
    {
        if (!TryConvert(
                sourceAmount,
                sourceCurrency,
                baseCurrency,
                rates,
                missingRates,
                out convertedAmount,
                out var sourceRate,
                out var baseRate))
        {
            return false;
        }

        lines.Add(new NetWorthLineDto(
            component,
            sourceId,
            name,
            sourceAmount,
            sourceCurrency,
            convertedAmount,
            baseCurrency,
            sourceRate,
            baseRate,
            sourceCurrency == baseCurrency ? $"{provenance}; no currency conversion" : provenance,
            asOfDate,
            sourceRate.HasValue ? exchangeRateProvenance : null));
        return true;
    }

    private static bool TryConvert(
        decimal amount,
        Currency sourceCurrency,
        Currency baseCurrency,
        IReadOnlyDictionary<Currency, decimal> rates,
        ISet<Currency> missingRates,
        out decimal converted,
        out decimal? sourceRate,
        out decimal? baseRate)
    {
        if (amount == 0m || sourceCurrency == baseCurrency)
        {
            converted = amount;
            sourceRate = null;
            baseRate = null;
            return true;
        }

        var hasSourceRate = rates.TryGetValue(sourceCurrency, out var sourceRateValue);
        var hasBaseRate = rates.TryGetValue(baseCurrency, out var baseRateValue);
        if (!hasSourceRate) missingRates.Add(sourceCurrency);
        if (!hasBaseRate) missingRates.Add(baseCurrency);

        if (!hasSourceRate || !hasBaseRate)
        {
            converted = 0m;
            sourceRate = hasSourceRate ? sourceRateValue : null;
            baseRate = hasBaseRate ? baseRateValue : null;
            return false;
        }

        sourceRate = sourceRateValue;
        baseRate = baseRateValue;
        converted = decimal.Round(amount * sourceRateValue / baseRateValue, 2, MidpointRounding.AwayFromZero);
        return true;
    }
}
