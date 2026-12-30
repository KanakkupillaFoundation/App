using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class TransactionCaptureService : ITransactionCaptureService
{
    public const int MaximumTemplateCount = 24;
    public const int MaximumTemplateNameLength = 80;
    public const decimal MaximumAmount = 9_999_999_999_999_999.99m;

    private readonly ITransactionCaptureRepository _captureRepository;
    private readonly IAccountRepository _accountRepository;
    private readonly ICurrentUserProvider _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;

    public TransactionCaptureService(
        ITransactionCaptureRepository captureRepository,
        IAccountRepository accountRepository,
        ICurrentUserProvider currentUser,
        TimeProvider timeProvider,
        ICategoryPresentationService? categoryPresentation = null)
    {
        _captureRepository = captureRepository;
        _accountRepository = accountRepository;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
    }

    public async Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null)
            return new TransactionCaptureStateDto([], []);

        var defaults = new List<TransactionCaptureDefaultDto>(3);
        foreach (var type in SupportedTypes)
        {
            var item = await _captureRepository.GetDefaultAsync(userId.Value, type, ct);
            if (item is not null && IsAvailable(item.Account, item.TransferToAccount, type))
            {
                defaults.Add(new TransactionCaptureDefaultDto(
                    type,
                    item.AccountId,
                    item.Category,
                    item.TransferToAccountId));
            }
        }

        var templateEntities = await _captureRepository.GetTemplatesAsync(userId.Value, ct);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            templateEntities.Select(template => template.TransactionType),
            ct);
        var templates = templateEntities
            .Select(template => MapTemplate(template, categories))
            .ToList();
        return new TransactionCaptureStateDto(defaults, templates);
    }

    public async Task RememberDefaultAsync(
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId = null,
        CancellationToken ct = default)
    {
        var (userId, source, destination, normalizedCategory) = await ValidateChoiceAsync(
            transactionType,
            accountId,
            category,
            transferToAccountId,
            ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _captureRepository.UpsertDefaultAsync(new TransactionCaptureDefault
        {
            UserId = userId,
            TransactionType = transactionType,
            AccountId = source.Id,
            Category = normalizedCategory,
            TransferToAccountId = destination?.Id,
            UpdatedAtUtc = now,
        }, ct);
    }

    public async Task<TransactionCaptureTemplateDto> SaveTemplateAsync(
        string name,
        decimal amount,
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId = null,
        CancellationToken ct = default)
    {
        var normalizedName = NormalizeName(name);
        ValidateAmount(amount);
        var (userId, source, destination, normalizedCategory) = await ValidateChoiceAsync(
            transactionType,
            accountId,
            category,
            transferToAccountId,
            ct);
        var templates = await _captureRepository.GetTemplatesAsync(userId, ct);
        if (templates.Count >= MaximumTemplateCount)
            throw new InvalidOperationException($"You can keep up to {MaximumTemplateCount} fast-capture templates.");
        if (await _captureRepository.TemplateNameExistsAsync(userId, normalizedName, ct))
            throw new InvalidOperationException("A fast-capture template already uses that name.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var template = new TransactionCaptureTemplate
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = normalizedName,
            Amount = amount,
            TransactionType = transactionType,
            AccountId = source.Id,
            Account = source,
            Category = normalizedCategory,
            TransferToAccountId = destination?.Id,
            TransferToAccount = destination,
            CreatedAtUtc = now,
        };
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [transactionType],
            ct);
        var result = MapTemplate(template, categories);
        await _captureRepository.AddTemplateAsync(template, ct);
        return result;
    }

    public async Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
    {
        var userId = await RequireUserIdAsync(ct);
        await _captureRepository.DeleteTemplateAsync(userId, templateId, ct);
    }

    private async Task<(Guid UserId, Account Source, Account? Destination, string Category)> ValidateChoiceAsync(
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId,
        CancellationToken ct)
    {
        ValidateType(transactionType);
        var userId = await RequireUserIdAsync(ct);
        var source = await _accountRepository.GetByIdAsync(accountId, ct)
            ?? throw new KeyNotFoundException("The selected account was not found.");
        if (source.UserId != userId)
            throw new UnauthorizedAccessException("The selected account does not belong to the current profile.");
        if (source.IsArchived)
            throw new InvalidOperationException("Choose an active account.");

        var normalizedCategory = NormalizeCategory(transactionType, category);
        if (transactionType != TransactionType.Transfer)
        {
            if (transferToAccountId.HasValue)
                throw new InvalidOperationException("Only a transfer can have a destination account.");
            return (userId, source, null, normalizedCategory);
        }

        if (!transferToAccountId.HasValue || transferToAccountId.Value == accountId)
            throw new InvalidOperationException("Choose another active account for the transfer.");
        var destination = await _accountRepository.GetByIdAsync(transferToAccountId.Value, ct)
            ?? throw new KeyNotFoundException("The transfer destination was not found.");
        if (destination.UserId != userId)
            throw new UnauthorizedAccessException("The transfer destination does not belong to the current profile.");
        if (destination.IsArchived)
            throw new InvalidOperationException("Choose an active transfer destination.");
        if (destination.Currency != source.Currency)
            throw new InvalidOperationException("Fast-capture transfers require accounts in the same currency.");

        return (userId, source, destination, normalizedCategory);
    }

    private async Task<Guid> RequireUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("Complete local setup before using fast capture.");

    private static TransactionCaptureTemplateDto MapTemplate(
        TransactionCaptureTemplate template,
        CategoryPresentationSnapshot categories)
    {
        var available = IsAvailable(template.Account, template.TransferToAccount, template.TransactionType);
        var unavailableReason = available
            ? null
            : template.Account.IsArchived
                ? "The source account is archived."
                : template.TransactionType == TransactionType.Transfer && template.TransferToAccount is null
                    ? "The transfer destination is no longer available."
                    : "One of the template accounts is archived or uses another currency.";
        return new TransactionCaptureTemplateDto(
            template.Id,
            template.Name,
            template.Amount,
            template.TransactionType,
            template.AccountId,
            template.Account.Name,
            template.Account.Currency,
            template.Category,
            categories.Resolve(template.TransactionType, template.Category).DisplayName,
            template.TransferToAccountId,
            template.TransferToAccount?.Name,
            available,
            unavailableReason);
    }

    private static bool IsAvailable(Account source, Account? destination, TransactionType type)
        => !source.IsArchived &&
           (type != TransactionType.Transfer ||
            destination is { IsArchived: false } && destination.Currency == source.Currency);

    private static void ValidateType(TransactionType transactionType)
    {
        if (!SupportedTypes.Contains(transactionType))
            throw new ArgumentOutOfRangeException(
                nameof(transactionType),
                transactionType,
                "Fast capture supports expenses, income, and transfers only.");
    }

    private static string NormalizeCategory(TransactionType transactionType, string category)
    {
        var normalized = category.Trim().ToLowerInvariant();
        if (!CategoryThemeConfig.GetTransactionCategoryKeys(transactionType).Contains(
                normalized,
                StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a category valid for this transaction type.", nameof(category));
        }

        return normalized;
    }

    private static string NormalizeName(string name)
    {
        var normalized = name.Trim();
        if (normalized.Length == 0)
            throw new ArgumentException("Enter a template name.", nameof(name));
        if (normalized.Length > MaximumTemplateNameLength)
            throw new ArgumentException(
                $"Template names cannot exceed {MaximumTemplateNameLength} characters.",
                nameof(name));
        return normalized;
    }

    private static void ValidateAmount(decimal amount)
    {
        if (amount <= 0m || amount > MaximumAmount || decimal.Round(amount, 2) != amount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount),
                amount,
                "Enter a positive amount with at most two decimal places.");
        }
    }

    private static readonly TransactionType[] SupportedTypes =
    [
        TransactionType.Expense,
        TransactionType.Income,
        TransactionType.Transfer,
    ];
}
