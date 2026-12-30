// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Media;
using Innvt.Framework.Core.Media;

namespace Kanakkupilla.Infrastructure.Services.Media;

/// <summary>
/// Pure header-only pre-decode admission policy for receipt/document image attachments,
/// bounding encoded size, raw pixel edges, and decoded RGBA memory without invoking native codecs.
/// </summary>
public sealed class KanakkupillaRasterAdmissionPolicy
{
    public static BoundedRasterPolicy ReceiptAttachmentPreviewDefault { get; } = new(
        PolicyName: "kanakkupilla-receipt-preview",
        MaxEncodedBytes: 10L * 1024 * 1024,
        MaxPixelWidth: 4096,
        MaxPixelHeight: 4096,
        MaxDecodedRgbaBytes: 32L * 1024 * 1024,
        MaxCodecSlots: 2);

    private readonly IBoundedRasterHeaderInspector _headerInspector;

    public KanakkupillaRasterAdmissionPolicy(IBoundedRasterHeaderInspector? headerInspector = null)
    {
        _headerInspector = headerInspector ?? new SupportedRasterHeaderAdmission();
    }

    public BoundedRasterDecodePlan EvaluateReceiptHeader(
        ReadOnlySpan<byte> headerBytes,
        long totalEncodedBytes,
        int? requestedMaxEdge = null)
        => _headerInspector.EvaluateHeaderPlan(
            headerBytes,
            totalEncodedBytes,
            ReceiptAttachmentPreviewDefault,
            requestedMaxEdge);
}
