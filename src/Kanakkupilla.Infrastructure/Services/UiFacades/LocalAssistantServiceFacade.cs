using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class LocalAssistantServiceFacade(ScopedDataOperationRunner runner) : ILocalAssistantService
{
    public Task<LocalAssistantResultDto> HandleAsync(string input, bool confirmed = false, CancellationToken ct = default)
        => runner.RunAsync<ILocalAssistantService, LocalAssistantResultDto>(
            (service, operationCt) => service.HandleAsync(input, confirmed, operationCt), ct);
}
