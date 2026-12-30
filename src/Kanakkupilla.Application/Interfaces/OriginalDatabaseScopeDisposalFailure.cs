namespace Kanakkupilla.Application.Interfaces;

/// <summary>Report the actual caller-owned DI disposal failure without replacing its Main.</summary>
/// <remarks>The caller retains the real disposal ValueTask, single await and exception precedence.</remarks>
public static class OriginalDatabaseScopeDisposalFailure
{
    public static void Report(
        OriginalDatabaseScopeDisposalReceipt receipt,
        IOriginalLocalDataOperation sameIssued,
        IOriginalDatabaseOperationScope? successfullyBoundReporterOrNull,
        Exception actualDisposeFailure)
    {
        receipt.RawFirst ??= actualDisposeFailure;
        receipt.DisposeFailure ??= actualDisposeFailure;
        if (successfullyBoundReporterOrNull is not null)
            successfullyBoundReporterOrNull.ReportOriginalScopeDisposeFailure(actualDisposeFailure);
        else
        {
            try
            {
                sameIssued.HoldOriginalFailure(actualDisposeFailure);
            }
            catch (Exception actualReportFailure)
            {
                // The same prefunded packet and original Desktop receiver retain
                // this secondary; the caller preserves its original body/cleanup.
                receipt.ReportFailure ??= actualReportFailure;
            }
        }
    }
}
