namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Encapsulates schema initialization and reference-data seeding.
/// </summary>
public interface IDatabaseInitializationService
{
    Task InitializeSchemaAsync(CancellationToken ct = default);
    Task SynchronizeReferenceDataAsync(Stream manifestStream, CancellationToken ct = default);
}
