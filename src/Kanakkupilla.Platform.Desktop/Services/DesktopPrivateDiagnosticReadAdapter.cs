// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Storage;
using Innvt.Framework.Platform.Desktop.Storage;

namespace Kanakkupilla.Platform.Desktop.Services;

/// <summary>
/// Acquisition-free desktop adapter wrapping Framework's <see cref="ExistingOnlyPrivateDiagnosticRootFactory"/>.
/// Preparing a diagnostic root allocates managed holders only and performs zero filesystem mutations.
/// </summary>
public sealed class DesktopPrivateDiagnosticReadAdapter
{
    private readonly IExistingPrivateDiagnosticRootFactory _factory;

    public DesktopPrivateDiagnosticReadAdapter(IExistingPrivateDiagnosticRootFactory? factory = null)
    {
        _factory = factory ?? new ExistingOnlyPrivateDiagnosticRootFactory();
    }

    public IRetainedDiagnosticReadRoot PrepareProfileDiagnosticRoot(
        string absoluteProfileDirectory,
        DiagnosticReadRequest firstRequest,
        DiagnosticReadRequest secondRequest,
        IOriginalDiagnosticReadOperation originalOperation)
        => _factory.PrepareRoot(
            absoluteProfileDirectory,
            firstRequest,
            secondRequest,
            originalOperation);
}
