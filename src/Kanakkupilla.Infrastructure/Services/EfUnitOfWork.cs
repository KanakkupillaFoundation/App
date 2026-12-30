using System.Runtime.ExceptionServices;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class EfUnitOfWork(
    KanakkupillaDbContext context, DatabaseRequestConnection? request = null) : IUnitOfWork
{
    public async Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (context.Database.CurrentTransaction is not null)
        {
            request?.RevalidateAtEffect();
            await operation(ct);
            return;
        }

        var strategy = context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            List<Exception> failures = [];
            request?.RevalidateAtEffect(); // Refuse an unentered protected scope before opening a transaction.
            IDbContextTransaction transaction =
                await context.Database.BeginTransactionAsync(ct);
            try
            {
                request?.RevalidateAtEffect();
                await operation(ct);
                request?.RevalidateAtEffect();
                await transaction.CommitAsync(ct);
            }
            catch (Exception primaryFailure)
            {
                failures.Add(primaryFailure);
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollbackFailure)
                {
                    failures.Add(rollbackFailure);
                }

                try
                {
                    context.ChangeTracker.Clear();
                }
                catch (Exception trackerFailure)
                {
                    failures.Add(trackerFailure);
                }
            }
            finally
            {
                try
                {
                    await transaction.DisposeAsync();
                }
                catch (Exception disposalFailure)
                {
                    failures.Add(disposalFailure);
                }
            }

            if (failures.Count == 1)
                ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1)
                throw new AggregateException(
                    "The database operation and transaction cleanup produced multiple failures.", failures);
        });
    }
}
