using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

internal static class AccountAssignmentPolicy
{
    public static async Task<Guid> ResolveRequiredAsync(
        IAccountRepository accounts,
        Guid userId,
        Guid? requestedAccountId,
        Guid? existingAccountId,
        CancellationToken ct)
    {
        var candidateId = requestedAccountId ?? existingAccountId;
        if (candidateId is Guid accountId)
        {
            var account = await accounts.GetByIdAsync(accountId, ct);
            if (account is not null && account.UserId == userId && !account.IsArchived)
                return accountId;

            if (requestedAccountId.HasValue)
                throw new InvalidOperationException("Select an active account owned by the current local profile.");
        }

        var fallback = (await accounts.GetActiveByUserIdAsync(userId, ct)).FirstOrDefault();
        return fallback?.Id
            ?? throw new InvalidOperationException("Create an active account before saving a cash-moving item.");
    }
}
