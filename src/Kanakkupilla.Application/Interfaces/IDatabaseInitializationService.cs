namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Encapsulates database initialization: schema creation and seed data loading.
/// </summary>
public interface IDatabaseInitializationService
{
    Task InitializeAsync(Stream? seedDataStream = null, CancellationToken ct = default);
}
