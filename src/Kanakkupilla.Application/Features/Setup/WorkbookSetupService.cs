using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class WorkbookSetupService : IWorkbookSetupService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly IHouseholdMemberRepository _members;
    private readonly IExchangeRateRepository _rates;
    private readonly TimeProvider _timeProvider;

    public WorkbookSetupService(
        ICurrentUserProvider currentUser,
        IHouseholdMemberRepository members,
        IExchangeRateRepository rates,
        TimeProvider timeProvider)
    {
        _currentUser = currentUser;
        _members = members;
        _rates = rates;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<HouseholdMemberDto>> GetMembersAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var members = await _members.GetByUserIdAsync(userId.Value, ct);
        return members.Select(m => new HouseholdMemberDto(m.Id, m.Name, m.SortOrder)).ToList();
    }

    public async Task AddMemberAsync(HouseholdMemberSetupDto member, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(member.Name);
        var userId = await GetRequiredUserIdAsync(ct);
        var existing = await _members.GetByUserIdAsync(userId, ct);
        await _members.AddAsync(new HouseholdMember
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = member.Name.Trim(),
            SortOrder = existing.Count,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);
    }

    public async Task<IReadOnlyList<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null)
        {
            return
            [
                CreateImplicitBaseRate(),
            ];
        }

        var rates = (await _rates.GetByUserIdAsync(userId.Value, ct)).ToList();
        if (rates.All(r => r.Currency != Currency.INR))
        {
            rates.Add(new ExchangeRate
            {
                Id = Guid.Empty,
                UserId = userId.Value,
                Currency = Currency.INR,
                RateToInr = 1m,
                Notes = "Base currency",
                UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            });
        }

        return rates
            .OrderBy(r => r.Currency)
            .Select(r => new ExchangeRateDto(r.Id, r.Currency, r.RateToInr, r.Notes, r.UpdatedAtUtc))
            .ToList();
    }

    public async Task UpsertExchangeRateAsync(ExchangeRateSetupDto rate, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(rate.Currency))
            throw new ArgumentOutOfRangeException(nameof(rate), "Choose a supported currency.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate.RateToInr);
        if (rate.Currency != Currency.INR)
            ArgumentException.ThrowIfNullOrWhiteSpace(rate.Notes, nameof(rate));

        var notes = rate.Currency == Currency.INR ? "Base currency" : rate.Notes.Trim();
        if (notes.Length > 200)
            throw new ArgumentException("Rate source or provenance must be 200 characters or fewer.", nameof(rate));

        var userId = await GetRequiredUserIdAsync(ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _rates.UpsertAsync(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Currency = rate.Currency,
            RateToInr = rate.Currency == Currency.INR ? 1m : rate.RateToInr,
            Notes = notes,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        }, ct);
    }

    private ExchangeRateDto CreateImplicitBaseRate()
        => new(
            Guid.Empty,
            Currency.INR,
            1m,
            "Base currency",
            _timeProvider.GetUtcNow().UtcDateTime);

    private async Task<Guid> GetRequiredUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("Create a local profile before editing workbook setup.");
}
