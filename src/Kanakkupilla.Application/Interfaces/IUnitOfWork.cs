namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Runs a use-case mutation as one durable transaction.
/// </summary>
public interface IUnitOfWork
{
    Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default);
}
