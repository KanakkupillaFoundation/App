// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

namespace Kanakkupilla.Architecture.Tests;

public sealed class Wave20DesktopDiagnosticPolicyTests
{
    [Fact]
    public void Desktop_private_diagnostic_adapter_is_acquisition_free()
    {
        var source = RepositoryFiles.Read(
            "src/Kanakkupilla.Platform.Desktop/Services/DesktopPrivateDiagnosticReadAdapter.cs");

        Assert.Contains("ExistingOnlyPrivateDiagnosticRootFactory", source, StringComparison.Ordinal);
        Assert.Contains("IExistingPrivateDiagnosticRootFactory", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Directory.CreateDirectory", source, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Create", source, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Write", source, StringComparison.Ordinal);
    }
}
