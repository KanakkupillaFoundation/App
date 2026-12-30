using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class DatabaseInitializationServiceFacade(ScopedDataOperationRunner runner) : IDatabaseInitializationService
{
    public Task InitializeSchemaAsync(CancellationToken ct = default)
        => runner.RunAsync<IDatabaseInitializationService>(
            (service, operationCt) => service.InitializeSchemaAsync(operationCt), ct);

    public Task SynchronizeReferenceDataAsync(Stream manifestStream, CancellationToken ct = default)
        => runner.RunAsync<IDatabaseInitializationService>(
            (service, operationCt) => service.SynchronizeReferenceDataAsync(manifestStream, operationCt), ct);
}
