using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class LoanEmiServicingServiceFacade(ScopedDataOperationRunner runner) : ILoanEmiServicingService
{
    public Task<IReadOnlyList<LoanEmiServicingEventDto>> GetHistoryAsync(Guid? loanEmiId = null, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, IReadOnlyList<LoanEmiServicingEventDto>>(
            (service, operationCt) => service.GetHistoryAsync(loanEmiId, operationCt), ct);

    public Task<LoanAmortizationDto?> GetAmortizationAsync(Guid loanEmiId, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, LoanAmortizationDto?>(
            (service, operationCt) => service.GetAmortizationAsync(loanEmiId, operationCt), ct);

    public Task<Guid> RecordScheduledPaymentAsync(Guid loanEmiId, DateOnly occurrenceDate, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, Guid>(
            (service, operationCt) => service.RecordScheduledPaymentAsync(loanEmiId, occurrenceDate, operationCt), ct);

    public Task<Guid> RecordPrepaymentAsync(Guid loanEmiId, LoanPrepaymentDto prepayment, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, Guid>(
            (service, operationCt) => service.RecordPrepaymentAsync(loanEmiId, prepayment, operationCt), ct);

    public Task<Guid> ChangeRateAsync(Guid loanEmiId, LoanRateChangeDto rateChange, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, Guid>(
            (service, operationCt) => service.ChangeRateAsync(loanEmiId, rateChange, operationCt), ct);

    public Task<Guid> CloseExternallyAsync(Guid loanEmiId, LoanExternalClosureDto closure, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, Guid>(
            (service, operationCt) => service.CloseExternallyAsync(loanEmiId, closure, operationCt), ct);

    public Task<Guid> ReopenExternalClosureAsync(Guid loanEmiId, CancellationToken ct = default)
        => runner.RunAsync<ILoanEmiServicingService, Guid>(
            (service, operationCt) => service.ReopenExternalClosureAsync(loanEmiId, operationCt), ct);
}
