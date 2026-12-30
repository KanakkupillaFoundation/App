using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services.Exports;

internal enum ReportExportRowKind { Body, Title, Header, Spacer }

// Display text is shared by CSV/PDF. Numeric evidence is supplied by the report,
// rather than recovered by parsing formatted currency strings in the writer.
internal sealed record ReportExportRow(
    string Label,
    string DisplayValue,
    decimal? NumericValue = null,
    Currency? Currency = null,
    int? NumericLabel = null,
    ReportExportRowKind Kind = ReportExportRowKind.Body);
