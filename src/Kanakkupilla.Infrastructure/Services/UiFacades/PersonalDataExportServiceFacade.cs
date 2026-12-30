using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PersonalDataExportServiceFacade(ScopedDataOperationRunner runner) : IPersonalDataExportService
{
    public Task<PersonalDataExportMetadata> ExportJsonAsync(Stream destination, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPersonalDataExportService, PersonalDataExportMetadata>(
            (service, operationCt) => service.ExportJsonAsync(destination, operationCt), ct);
}
