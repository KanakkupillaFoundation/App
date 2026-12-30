using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using ISecureStorageService = Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

internal enum OriginalConfigurationCall { Read, Write, Remove }

/// <summary>Actual source-current operation operands, never a presence/census grant by themselves.</summary>
internal sealed record OriginalDarwinConfigurationSelection(
    object OriginalInputOwner, bool OriginalExpectedPresent, int MaximumValueBytes,
    IOriginalProviderCreationAccess? OriginalCreationAccess,
    OriginalProviderCreationPolicyFacts? OriginalCreationPolicyFacts);

/// <summary>The SAME genuine child/access/mutation/recovery scope selected into the real construction.</summary>
/// <remarks>
/// CaptureOriginalOptionsOnce must use this instance both as its continuing child scope and as
/// the continuing provider selection's original mutation scope. No implementation/default is
/// supplied here. The original owner retains its real current target/census receipts and checks
/// the exact account/value/request/task selection, all-writer exclusion, native calling phase,
/// privacy/access and complete recovery. Read always declares the source-owned optional decode
/// graph; ExpectedPresent still requires independent corroboration by the exact native observation
/// and current source-owned receipt. Write/Remove retain their selected graph and presence policy. A mismatch
/// stays held and cannot be reclassified, retried or replaced by a raw provider call.
/// </remarks>
internal interface IOriginalDarwinConfigurationWorkInputs :
    IOriginalContinuingProfileChildInputs, IOriginalContinuingProtectedProviderMutationScope
{
    object OriginalProtectedProviderOwner { get; }
    void RequireOriginalConfigurationBinding(DarwinColdProfileConstruction sameConstruction,
        IOriginalContinuingCompoundProviderBinding sameBinding, ISecureStorageService sameRawProvider,
        DesktopStorageNames sameHostNames);
    OriginalDarwinConfigurationSelection CaptureOriginalConfigurationSelection(
        object actualCaller, IOriginalRequestCapture sameRequest, object actualOperation,
        Task actualIndependentParentFullTask, Task actualPreparationFullTask, Task actualScopedWorkerFullTask,
        OriginalConfigurationCall call, string exactAccount, string? actualValue);
}
