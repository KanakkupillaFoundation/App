using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface ILoanEmiServicingService
{
    Task<IReadOnlyList<LoanEmiServicingEventDto>> GetHistoryAsync(
        Guid? loanEmiId = null,
        CancellationToken ct = default);
    Task<LoanAmortizationDto?> GetAmortizationAsync(Guid loanEmiId, CancellationToken ct = default);
    Task<Guid> RecordScheduledPaymentAsync(
        Guid loanEmiId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<Guid> RecordPrepaymentAsync(
        Guid loanEmiId,
        LoanPrepaymentDto prepayment,
        CancellationToken ct = default);
    Task<Guid> ChangeRateAsync(
        Guid loanEmiId,
        LoanRateChangeDto rateChange,
        CancellationToken ct = default);
    Task<Guid> CloseExternallyAsync(
        Guid loanEmiId,
        LoanExternalClosureDto closure,
        CancellationToken ct = default);
    Task<Guid> ReopenExternalClosureAsync(Guid loanEmiId, CancellationToken ct = default);
}
