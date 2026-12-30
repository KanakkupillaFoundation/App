using System.Text.Json;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class TransactionCaptureServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 8, 2, 10, 30, 0, TimeSpan.Zero);
    private readonly Data.KanakkupillaDbContext _context = TestDbContextFactory.Create();
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(Now);
    private readonly Guid _userId = Guid.NewGuid();

    public TransactionCaptureServiceTests()
    {
        _context.Users.Add(new User
        {
            Id = _userId,
            DisplayName = "Fast capture test",
            HasCompletedSetup = true,
            CreatedAtUtc = Now.UtcDateTime,
        });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task DefaultsAndNamedTemplate_RoundTripWithoutCreatingLedgerEvidence()
    {
        var source = await AddAccountAsync("Daily", Currency.INR);
        var destination = await AddAccountAsync("Reserve", Currency.INR);
        var service = CreateService();

        await service.RememberDefaultAsync(
            TransactionType.Transfer,
            source.Id,
            "transfer",
            destination.Id);
        var saved = await service.SaveTemplateAsync(
            "Monthly reserve",
            2_500m,
            TransactionType.Transfer,
            source.Id,
            "transfer",
            destination.Id);
        var state = await service.GetStateAsync();

        Assert.Equal("Monthly reserve", saved.Name);
        Assert.True(saved.IsAvailable);
        var captureDefault = Assert.Single(state.Defaults);
        Assert.Equal(TransactionType.Transfer, captureDefault.TransactionType);
        Assert.Equal(source.Id, captureDefault.AccountId);
        Assert.Equal(destination.Id, captureDefault.TransferToAccountId);
        var template = Assert.Single(state.Templates);
        Assert.Equal((source.Id, destination.Id), (template.AccountId, template.TransferToAccountId));
        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.LedgerEntries);
    }

    [Fact]
    public async Task TemplateNames_AreUniqueIgnoringCaseAndCountIsBounded()
    {
        var source = await AddAccountAsync("Daily", Currency.INR);
        var service = CreateService();
        await service.SaveTemplateAsync(
            "Lunch",
            250m,
            TransactionType.Expense,
            source.Id,
            "food");

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveTemplateAsync(
                " lunch ",
                300m,
                TransactionType.Expense,
                source.Id,
                "food"));

        Assert.Contains("already uses", duplicate.Message, StringComparison.OrdinalIgnoreCase);

        for (var index = 1; index < TransactionCaptureService.MaximumTemplateCount; index++)
        {
            await service.SaveTemplateAsync(
                $"Template {index:00}",
                index,
                TransactionType.Expense,
                source.Id,
                "food");
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTemplateAsync(
            "One too many",
            1m,
            TransactionType.Expense,
            source.Id,
            "food"));
        Assert.Equal(TransactionCaptureService.MaximumTemplateCount, _context.TransactionCaptureTemplates.Count());
    }

    [Fact]
    public async Task ArchivedAccount_MakesTemplateUnavailableWithoutDeletingIt()
    {
        var source = await AddAccountAsync("Daily", Currency.INR);
        var service = CreateService();
        var saved = await service.SaveTemplateAsync(
            "Lunch",
            250m,
            TransactionType.Expense,
            source.Id,
            "food");
        source.IsArchived = true;
        _context.Accounts.Update(source);
        await _context.SaveChangesAsync();

        var template = Assert.Single((await service.GetStateAsync()).Templates);

        Assert.Equal(saved.Id, template.Id);
        Assert.False(template.IsAvailable);
        Assert.Contains("archived", template.UnavailableReason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty((await service.GetStateAsync()).Defaults);
    }

    [Fact]
    public async Task InvalidCategoryOwnershipAndCurrency_AreRejected()
    {
        var source = await AddAccountAsync("Daily", Currency.INR);
        var foreign = await AddAccountAsync("Foreign", Currency.INR, Guid.NewGuid());
        var usd = await AddAccountAsync("USD", Currency.USD);
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentException>(() => service.RememberDefaultAsync(
            TransactionType.Expense,
            source.Id,
            "salary"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RememberDefaultAsync(
            TransactionType.Expense,
            foreign.Id,
            "food"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RememberDefaultAsync(
            TransactionType.Transfer,
            source.Id,
            "transfer",
            usd.Id));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SaveTemplateAsync(
            "Investment",
            100m,
            TransactionType.Investment,
            source.Id,
            "sip"));
        Assert.Empty(_context.TransactionCaptureDefaults);
        Assert.Empty(_context.TransactionCaptureTemplates);
    }

    [Fact]
    public async Task PersonalDataExport_IncludesDefaultsAndTemplatesAsPreferences()
    {
        var source = await AddAccountAsync("Daily", Currency.INR);
        var service = CreateService();
        await service.RememberDefaultAsync(TransactionType.Expense, source.Id, "food");
        await service.SaveTemplateAsync(
            "Lunch",
            250m,
            TransactionType.Expense,
            source.Id,
            "food");
        await using var destination = new MemoryStream();

        await new PersonalDataExportService(_context, _timeProvider)
            .ExportJsonAsync(destination);

        destination.Position = 0;
        using var document = await JsonDocument.ParseAsync(destination);
        var data = document.RootElement.GetProperty("data");
        Assert.Equal(1, data.GetProperty("transactionCaptureDefaults").GetArrayLength());
        var template = Assert.Single(data.GetProperty("transactionCaptureTemplates").EnumerateArray());
        Assert.Equal("Lunch", template.GetProperty("name").GetString());
        Assert.Equal("Expense", template.GetProperty("transactionType").GetString());
    }

    private TransactionCaptureService CreateService()
    {
        var userRepository = new UserRepository(_context, _timeProvider);
        return new TransactionCaptureService(
            new TransactionCaptureRepository(_context),
            new AccountRepository(_context, _timeProvider),
            new CurrentUserProvider(userRepository),
            _timeProvider);
    }

    private async Task<Account> AddAccountAsync(
        string name,
        Currency currency,
        Guid? userId = null)
    {
        var ownerId = userId ?? _userId;
        if (ownerId != _userId)
        {
            _context.Users.Add(new User
            {
                Id = ownerId,
                DisplayName = "Other profile",
                CreatedAtUtc = Now.UtcDateTime,
            });
        }

        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            Name = name,
            Currency = currency,
            CreatedAtUtc = Now.UtcDateTime,
        };
        _context.Accounts.Add(account);
        await _context.SaveChangesAsync();
        return account;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
