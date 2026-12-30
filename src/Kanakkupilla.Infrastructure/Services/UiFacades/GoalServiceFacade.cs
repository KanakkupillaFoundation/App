using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class GoalServiceFacade(ScopedDataOperationRunner runner) : IGoalService
{
    public Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default)
        => runner.RunAsync<IGoalService, IReadOnlyList<GoalProgressDto>>(
            (service, operationCt) => service.GetAllProgressAsync(operationCt), ct);

    public Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IGoalService, GoalProgressDto?>(
            (service, operationCt) => service.GetProgressByIdAsync(id, operationCt), ct);

    public Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IGoalService, IReadOnlyList<GoalRevisionDto>>(
            (service, operationCt) => service.GetHistoryAsync(id, operationCt), ct);

    public Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IGoalService, IReadOnlyList<GoalContributionDto>>(
            (service, operationCt) => service.GetContributionHistoryAsync(id, operationCt), ct);

    public Task<Guid> AddAsync(string name, decimal targetAmount, Currency currency = Currency.INR, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default)
        => runner.RunAsync<IGoalService, Guid>(
            (service, operationCt) => service.AddAsync(name, targetAmount, currency, targetDate, iconKey, manualSavedAmount, operationCt), ct);

    public Task UpdateAsync(Guid id, string name, decimal targetAmount, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default)
        => runner.RunAsync<IGoalService>(
            (service, operationCt) => service.UpdateAsync(id, name, targetAmount, targetDate, iconKey, manualSavedAmount, operationCt), ct);

    public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IGoalService>(
            (service, operationCt) => service.ArchiveAsync(id, operationCt), ct);
}
