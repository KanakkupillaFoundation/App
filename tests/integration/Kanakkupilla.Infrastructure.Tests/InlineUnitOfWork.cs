using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Tests;

internal sealed class InlineUnitOfWork : IUnitOfWork
{
    public Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default)
        => operation(ct);
}
