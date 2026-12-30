using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Startup;
using Kanakkupilla.Infrastructure.Data;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Actual original host-owned native/continuation inputs; no default producer exists.</summary>
/// <remarks>
/// This is the precise missing K native integration boundary, not an approving adapter.
/// It must retain the actual complete provider/writer/census/recovery and physical SQL
/// environment BEFORE this root enters common construction. Capture options must bind
/// the SAME already-pending loop producer/FullTask, not a startup/proxy/finished Task.
/// Its actual captured-result implementation checks continuing child/request/SQL/open
/// authority; it cannot manufacture it from the borrowed aliases passed below.
/// </remarks>
internal interface IOriginalDarwinExistingStartupSource
{
    ILocalDataOperationCoordinator OriginalDataOperations { get; }
    IOriginalExistingReadOnlyDatabaseEnvironment OriginalSqlEnvironment { get; }
    OriginalBaselineExistingKeySelection? OriginalExistingKeySelection { get; }
    DarwinColdProfileConstructionMode OriginalMode { get; }
    CooperatingProfileWriterRegistry OriginalCompleteWriterRegistry { get; }
    OriginalBaselineStorageMember OriginalCurrentDataMember { get; }
    int MaximumOriginalSqlCheckAttempts { get; }
    IOriginalDarwinConfigurationWorkInputs OriginalConfigurationWorkInputs { get; }
    /// <remarks>The SQLCipher borrow observes only the SAME loaded sqlite3_* image.
    /// Options imagePath/imageDependencyOwner require the separately owned actual Framework ABI1 bridge;
    /// this borrow supplies neither bridge operand. Both actual owners and their genuine current-phase
    /// native/SQL/VFS policies remain separate; image location supplies no admission.
    /// sameHostStorageNames is the SAME captured host service/legacy selection, not a new capture.
    /// The options' inert provider factory must return sameOriginalProvider, never a replacement.
    /// That provider identity is distinct from the construction's continuing binding/facade.
    /// sameOriginalProviderGate is the SAME actual provider-owned physical gate borrow;
    /// use its exact owner/loan/semaphore in the common selection. It grants no native,
    /// all-writer,access,recovery,census or SQL policy. Common-held direct native bridge
    /// operations must not reenter raw provider methods that acquire this same gate.
    /// Use sameOriginalConfigurationInputs as BOTH actual continuation child scope and
    /// actual continuing mutation scope; its real policy/receipts are required, never defaulted.</remarks>
    DarwinColdProfileConstructionOptions CaptureOriginalOptionsOnce(OriginalSynchronousLoopProducer sameLoop,
        DesktopStorageNames sameHostStorageNames, ILocalDataOperationCoordinator sameOriginalDataOperations,
        ISecureStorageService sameOriginalProvider,
        OriginalMacKeychainProviderGate.Borrow sameOriginalProviderGate,
        SqlCipherRuntime.OriginalDarwinImageBorrow sqlCipherImageBorrow,
        IOriginalDarwinConfigurationWorkInputs sameOriginalConfigurationInputs);
    void RequireOriginalConstructionCurrent(OriginalSynchronousLoopProducer sameLoop);
    IOriginalCapturedDatabaseStartup CompleteOriginalBootstrapAndBorrowOnce(
        DarwinColdProfileConstruction sameConstruction, Task<IOriginalBaselineCapture> sameCaptureTask,
        object sameProvider, IProcessProfileLease sameBorrowedLease, IOriginalBaselineCapture sameHistoricalCapture,
        StartupDisposition sameActualDisposition, string? sameActualReadonlyPassphrase,
        IOriginalProtectedConfigurationWork sameOriginalConfigurationWork);
    void RequireOriginalFinalReturnContext(OriginalSynchronousLoopProducer sameLoop,
        DarwinColdProfileConstruction sameConstruction);
}

/// <summary>Optional Development-only consumed ownership slice; base source semantics stay separate.</summary>
/// <remarks>Retain exact closed managed inputs before real environment getters. Neither
/// this capability nor its managed aliases supplies native/SQL/current/recovery authority.</remarks>
internal interface IOriginalDarwinDevelopmentProfileStartupSource
{
    void BindOriginalDevelopmentOwnerOnce(OriginalDarwinDevelopmentProfileOwner sameOriginalOwner);
    DarwinColdProfileConstructionOptions CaptureOriginalDevelopmentOptionsOnce(
        OriginalSynchronousLoopProducer sameLoop, DesktopStorageNames sameHostStorageNames,
        OriginalDarwinDevelopmentProfileOwner sameOriginalOwner, ISecureStorageService sameOriginalProvider,
        OriginalMacKeychainProviderGate.Borrow sameOriginalProviderGate,
        SqlCipherRuntime.OriginalDarwinImageBorrow sqlCipherImageBorrow,
        IOriginalDarwinConfigurationWorkInputs sameOriginalConfigurationInputs);
}
