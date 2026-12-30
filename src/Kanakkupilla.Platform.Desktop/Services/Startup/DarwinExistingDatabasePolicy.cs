using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Infrastructure.Services.Startup;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>SAME public discovery/keyed/unkeyed scope and actual K domain policy.</summary>
public sealed class DarwinExistingDatabasePolicy : IDarwinColdProfileDomainPolicy,
    IOriginalBaselineEarlyKeyedReadOnlyConsistencyScope, IDarwinContinuingExistingUnkeyedReadOnlyStoreScope
{
    private readonly OriginalReadOnlyDatabaseOwner _sql;
    private readonly IOriginalExistingReadOnlyDatabaseEnvironment _environment;
    private readonly OriginalBaselineExistingKeySelection? _selection;
    private readonly bool _keyed;
    private DarwinColdProfileConstruction? _construction;
    private StartupDisposition? _schema;

    public DarwinExistingDatabasePolicy(OriginalReadOnlyDatabaseOwner sql,
        IOriginalExistingReadOnlyDatabaseEnvironment actualEnvironment,
        OriginalBaselineExistingKeySelection? actualSelection, bool keyed)
    {
        _sql = sql ?? throw new ArgumentNullException(nameof(sql));
        _environment = actualEnvironment ?? throw new ArgumentNullException(nameof(actualEnvironment));
        _selection = actualSelection; _keyed = keyed;
        if (keyed != (actualSelection is not null)) throw new ArgumentException("The exact existing key mode is inconsistent.");
    }

    public void BindOriginalConstructionOnce(DarwinColdProfileConstruction sameConstruction)
    {
        if (_construction is not null) throw new InvalidOperationException("The original construction cannot be replaced.");
        _construction = sameConstruction ?? throw new ArgumentNullException(nameof(sameConstruction));
        _sql.BindOriginalSourceChecksOnce(
            () => sameConstruction.CheckOriginalReadOnlySqlUse(this),
            () => sameConstruction.CheckOriginalReadOnlySqlCleanup(this));
    }
    public object OriginalOwnerFrame => _construction
        ?? throw new InvalidOperationException("The original construction is not bound.");
    public void PrepareOriginalExistingKeyedReadOnlyStoreOnce(IOriginalExistingProviderKeyReadUse sameOriginalKeyUse)
    {
        if (!_keyed) throw new InvalidOperationException("An unkeyed selection cannot consume a key.");
        _sql.PrepareKeyedOnce(sameOriginalKeyUse);
    }
    public void PrepareOriginalExistingUnkeyedReadOnlyStoreOnce(object owner, object instance,
        ulong version, object providerOwner, object provider)
    {
        if (_keyed) throw new InvalidOperationException("An absent key cannot select the unkeyed path.");
        RequireOperands(owner, instance, version, providerOwner, provider);
        _sql.PrepareUnkeyedOnce();
        RequireOperands(owner, instance, version, providerOwner, provider);
    }
    public void InvokeOriginalConsistentDiscovery(Action sameCallback) => _sql.InvokeOriginalSynchronousRead(sameCallback);
    public void InvokeOriginalConsistentCapture(Action sameCallback) => _sql.InvokeOriginalSynchronousRead(sameCallback);
    public void InvokeOriginalBeforeMigrationCheck(Action sameCallback) => _sql.InvokeOriginalSynchronousRead(sameCallback);
    public void CheckOriginalContinuingScope() => _sql.CheckOriginalContinuingRead();
    public void ReturnOriginalBaselineReadUseOnce() => _sql.ReturnOriginalReadUseOnce();
    public void ReturnOriginalEarlyPreparedReadOnlyStoreUseOnce() => _sql.ReturnOriginalReadUseOnce();
    public StartupDisposition ObserveOriginalNonMigratingSchema()
    {
        var actual = _sql.ObserveOriginalNonMigratingSchema();
        if (_schema is { } previous && previous != actual)
            throw new InvalidOperationException("The same original read snapshot changed schema classification.");
        _schema = actual;
        return actual;
    }
    public void CheckOriginalPrivateOutputPolicy() => _sql.CheckOriginalPrivateOutputAndMarker();
    public void CheckOriginalExistingKeyUsabilityAndRecovery(IOriginalBaselineReferenceCensus sameCensus)
        => _sql.CheckOriginalProviderRecovery(sameCensus, _selection,
            validateCurrentPin: _schema == StartupDisposition.CurrentSchemaNoMigration);
    public void CheckOriginalEarlyExistingKeyAccessAndRecovery(object owner, object instance, ulong version,
        object providerOwner, object provider, IOriginalBaselineReferenceCensus census,
        OriginalBaselineExistingKeySelection selection)
    {
        RequireOperands(owner, instance, version, providerOwner, provider);
        RequireSelection(selection);
        census.CheckOriginalContinuingCensus();
        _environment.CheckOriginalProviderRecovery(census, selection); // Before SQL/key delivery: real complete provider recovery duty.
        RequireOperands(owner, instance, version, providerOwner, provider);
        RequireSelection(selection);
        census.CheckOriginalContinuingCensus();
    }
    public void CheckOriginalEarlyExistingKeyDelivery(object owner, object instance, ulong version,
        object providerOwner, object provider, IOriginalBaselineReferenceCensus census,
        OriginalBaselineExistingKeySelection selection, object sqlScope)
    {
        if (!ReferenceEquals(sqlScope, this)) throw new InvalidOperationException("The original SQL owner changed.");
        RequireSelection(selection);
        RequireOperands(owner, instance, version, providerOwner, provider);
        _sql.CheckOriginalKeyDelivery(census, selection);
    }
    public void CheckOriginalEarlyStoreReturnContext(object owner, object instance, ulong version,
        object providerOwner, object provider, object sqlScope)
    {
        if (!ReferenceEquals(sqlScope, this)) throw new InvalidOperationException("The original SQL owner changed.");
        RequireOperands(owner, instance, version, providerOwner, provider);
        // The source calls this around its real return. It must not revive the ended read scope.
    }
    public Task ReturnKnownFailedSqlPartialsOnceAsync(Exception actualOriginalFirst)
        => _sql.ReturnKnownFailedPartialsOnceAsync(actualOriginalFirst);
    private void RequireSelection(OriginalBaselineExistingKeySelection selection)
    {
        if (!_keyed || !ReferenceEquals(selection, _selection))
            throw new InvalidOperationException("The original existing-key selection changed.");
    }
    private void RequireOperands(object owner, object instance, ulong version, object providerOwner, object provider)
    {
        if (!ReferenceEquals(owner, OriginalOwnerFrame)) throw new InvalidOperationException("The original construction changed.");
        _environment.CheckOriginalProviderOperands(owner, instance, version, providerOwner, provider);
        if (!ReferenceEquals(owner, OriginalOwnerFrame)) throw new InvalidOperationException("The original construction changed during policy.");
    }
}
