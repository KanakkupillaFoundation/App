namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for exporting transaction data to common formats.
/// All processing happens on-device (DPDPA 2023 compliant).
/// </summary>
public interface IExportService
{
    /// <summary>
    /// Exports transactions for a date range to CSV format.
    /// </summary>
    Task ExportToCsvAsync(
        Stream destination,
        DateOnly from, DateOnly to,
        Guid? accountId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Exports transactions for a date range to PDF format.
    /// Includes SEBI-compliant disclaimer for investment-related categories.
    /// </summary>
    Task ExportToPdfAsync(
        Stream destination,
        DateOnly from, DateOnly to,
        Guid? accountId = null,
        CancellationToken ct = default);
}

