using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Key-creation child and provider leg issued for an owned verified-new profile.</summary>
internal readonly record struct OriginalDarwinNewProfileKeyCreation(
    IOriginalContinuingCompoundProviderOperation SameInitializationChild,
    int KeyProviderLegOrdinal);

/// <summary>Dedicated first-use/verified-new-profile host source contract; never mode 1/2.</summary>
/// <remarks>
/// Explicitly separate from <see cref="IOriginalDarwinExistingStartupSource"/>: mode 3
/// (<see cref="DarwinColdProfileConstructionMode.ContinuingVerifiedNewProfile"/>) must never
/// flow through existing-only startup. All options, writers, namespace, no-prior-data scope,
/// key-creation child, and SQL initialization owners must be retained before effects.
/// </remarks>
internal interface IOriginalDarwinNewProfileStartupSource
{
    LocalInstanceRole OriginalExpectedHostRole { get; }
    ILocalDataOperationCoordinator OriginalDataOperations { get; }
    CooperatingProfileWriterRegistry OriginalCompleteWriterRegistry { get; }
    OriginalBaselineStorageMember OriginalCurrentDataMember { get; }
    IOriginalDarwinConfigurationWorkInputs OriginalConfigurationWorkInputs { get; }
    IDarwinColdProfileDomainPolicy OriginalDomainPolicy { get; }
    IOriginalBaselineDiscoveryConsistencyScope OriginalNoPriorDataScope { get; }
    DarwinOwnedNewProfilePlan OriginalNewProfilePlan { get; }
    IOriginalNewProfileSqlInputs OriginalNewSqlInputs { get; }

    /// <summary>
    /// Captures verified-new construction options once via
    /// <see cref="DarwinColdProfileConstructionOptions.CreateVerifiedNewProfile"/>
    /// (CompatibilityMode == 3, no migration handoff, and no upstream directory-preparation cut).
    /// </summary>
    DarwinColdProfileConstructionOptions CaptureOriginalNewProfileOptionsOnce(
        OriginalSynchronousLoopProducer sameLoop,
        DesktopStorageNames sameHostStorageNames,
        ILocalDataOperationCoordinator sameOriginalDataOperations,
        ISecureStorageService sameOriginalProvider,
        OriginalMacKeychainProviderGate.Borrow sameOriginalProviderGate,
        SqlCipherRuntime.OriginalDarwinImageBorrow sqlCipherImageBorrow,
        IOriginalDarwinConfigurationWorkInputs sameOriginalConfigurationInputs);

    void RequireOriginalConstructionCurrent(OriginalSynchronousLoopProducer sameLoop);

    /// <summary>
    /// Reserves and executes the explicit absent-item key creation leg on
    /// <paramref name="sameProviderBinding"/> for <paramref name="sameNewSqlInputs"/>
    /// while <see cref="IOriginalNewProfileSqlInputs.OriginalInitializationFullTask"/> remains pending.
    /// </summary>
    Task<OriginalDarwinNewProfileKeyCreation> CreateOriginalNewProfileKeyOnceAsync(
        DarwinColdProfileConstruction sameConstruction,
        IOriginalContinuingCompoundProviderBinding sameProviderBinding,
        IOriginalNewProfileSqlInputs sameNewSqlInputs);

    /// <summary>
    /// Opens the exclusive newly created database after
    /// <see cref="OriginalNewProfileSqlBoundary.BeforeOriginalSqlOpen"/> without creating via RWCreate.
    /// </summary>
    Task<object> OpenOriginalNewProfileSqlOnceAsync(
        DarwinColdProfileConstruction sameConstruction,
        IOriginalNewProfileSqlInputs sameNewSqlInputs,
        IOriginalContinuingCompoundProviderOperation sameInitializationChild);

    /// <summary>
    /// Initializes schema inside the opened SQL frame after
    /// <see cref="OriginalNewProfileSqlBoundary.BeforeFirstSchemaMutation"/>.
    /// </summary>
    Task InitializeOriginalNewProfileSchemaOnceAsync(
        DarwinColdProfileConstruction sameConstruction,
        IOriginalNewProfileSqlInputs sameNewSqlInputs,
        IOriginalContinuingCompoundProviderOperation sameInitializationChild,
        object sameFirstSqlFrame,
        Action reportSchemaProgress);

    /// <summary>
    /// Closes initialization SQL resources and ends <paramref name="sameInitializationChild"/>
    /// after <see cref="OriginalNewProfileSqlBoundary.ValidateInitializedSchema"/>, allowing
    /// <see cref="IOriginalNewProfileSqlInputs.OriginalInitializationFullTask"/> to complete.
    /// </summary>
    Task CompleteOriginalNewProfileSqlAndEndChildOnceAsync(
        DarwinColdProfileConstruction sameConstruction,
        IOriginalNewProfileSqlInputs sameNewSqlInputs,
        IOriginalContinuingCompoundProviderOperation sameInitializationChild,
        object sameFirstSqlFrame);

    IOriginalCapturedDatabaseStartup CompleteOriginalNewProfileBootstrapAndBorrowOnce(
        DarwinColdProfileConstruction sameConstruction,
        Task<IOriginalBaselineCapture> sameCaptureTask,
        object sameProvider,
        IProcessProfileLease sameBorrowedLease,
        IOriginalBaselineCapture sameHistoricalCapture,
        object sameInitializedCurrent,
        IOriginalProtectedConfigurationWork sameOriginalConfigurationWork);

    void RequireOriginalFinalReturnContext(
        OriginalSynchronousLoopProducer sameLoop,
        DarwinColdProfileConstruction sameConstruction);
}
