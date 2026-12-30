using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using HostKind = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostKind;
using HostRoleExpectation = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostRoleExpectation;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class ProtectedLocalDatabaseRegistrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "kanakkupilla-profile-registration-" + Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");

    public ProtectedLocalDatabaseRegistrationTests() => Directory.CreateDirectory(_directory);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Ownership_precedes_protected_access_and_remains_with_the_explicit_root()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var owner = new RecordingOwner(events, lease);
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();

        IProcessProfileLease? captured = null;
        var acquired = services.AddProtectedLocalDatabase(DatabasePath, () =>
        {
            Assert.Same(lease, captured);
            Assert.False(lease.Disposed);
            events.Add("storage-created");
            return storage;
        }, actual => { captured = actual; events.Add("owned"); }, owner);

        Assert.Equal(DatabasePath + ".profile.lock", owner.AcquiredPath);
        Assert.Equal(new[] { "acquired", "owned", "storage-created", "key-read" }, events);
        Assert.False(lease.Disposed);
        Assert.Same(lease, acquired);
        using (var provider = services.BuildServiceProvider())
        {
            Assert.Same(lease, provider.GetRequiredService<IProcessProfileLease>());
            Assert.Same(storage, provider.GetRequiredService<ISecureStorageService>());
        }
        Assert.False(lease.Disposed); // Provider disposal cannot retire the root-owned lease.
        acquired.Dispose();
        Assert.True(lease.Disposed);
        Assert.Equal("retired", events[^1]);
    }

    [Fact]
    public void Provider_construction_failure_leaves_the_returned_lease_in_root_custody()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var services = new ServiceCollection();
        var acquired = services.AddProtectedLocalDatabase(DatabasePath,
            () => new RecordingStorage(events), _ => { }, new RecordingOwner(events, lease));
        services.AddSingleton<InvalidGraph>();

        Assert.Throws<AggregateException>(() => services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true }));

        Assert.False(lease.Disposed);
        Assert.Same(lease, acquired);
        acquired.Dispose(); // No provider or application work graph was admitted.
        Assert.True(lease.Disposed);
    }

    [Fact]
    public void Ownership_refusal_prevents_storage_creation()
    {
        var events = new List<string>();
        var expected = new ProcessProfileLeaseUnavailableException(
            ProcessProfileLeaseUnavailableReason.AlreadyOwned);
        var owner = new RecordingOwner(events, new RecordingLease(events)) { Failure = expected };
        var services = new ServiceCollection();

        var actual = Assert.Throws<ProcessProfileLeaseUnavailableException>(() =>
            services.AddProtectedLocalDatabase(DatabasePath, () =>
                throw new InvalidOperationException("Protected storage must not be reached."), _ => { }, owner));

        Assert.Same(expected, actual);
        Assert.Empty(services);
    }

    [Fact]
    public void Pre_return_storage_failure_preserves_the_original_error_and_root_custody()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var expected = new IOException("Protected fixture storage unavailable.");
        var services = new ServiceCollection();

        IProcessProfileLease? captured = null;
        var actual = Assert.Throws<IOException>(() => services.AddProtectedLocalDatabase(
            DatabasePath, () => { Assert.Same(lease, captured); throw expected; },
            owner => captured = owner, new RecordingOwner(events, lease)));

        Assert.Same(expected, actual);
        Assert.Same(lease, captured);
        Assert.False(lease.Disposed);
        captured!.Dispose();
        Assert.True(lease.Disposed);
        Assert.Empty(services);
    }

    [Fact]
    public void Missing_key_refuses_existing_bytes_before_database_registration()
    {
        var original = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(DatabasePath, original);
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var storage = new RecordingStorage(events) { ExistingKey = null };
        var services = new ServiceCollection();

        IProcessProfileLease? captured = null;
        Assert.Throws<DatabaseKeyRecoveryRequiredException>(() => services.AddProtectedLocalDatabase(
            DatabasePath, () => storage, owner => captured = owner, new RecordingOwner(events, lease)));

        Assert.Same(lease, captured);
        Assert.False(lease.Disposed); // Expected refusal still belongs to root retirement.
        captured!.Dispose();
        Assert.True(lease.Disposed);
        Assert.Equal(0, storage.Writes);
        Assert.Equal(original, File.ReadAllBytes(DatabasePath));
        Assert.Empty(services);
    }

    [Fact]
    public void Pre_return_storage_and_root_retirement_failures_keep_the_actual_owner_and_both_errors()
    {
        var events = new List<string>();
        var startup = new IOException("Fixture startup unavailable.");
        var retirement = new IOException("Fixture retirement unavailable.");
        var lease = new RecordingLease(events) { Failure = retirement };
        IProcessProfileLease? captured = null;
        var services = new ServiceCollection();

        var primary = Assert.Throws<IOException>(() => services.AddProtectedLocalDatabase(
            DatabasePath, () => throw startup, owner => captured = owner,
            new RecordingOwner(events, lease)));
        Assert.Same(startup, primary);
        Assert.Same(lease, captured);
        Assert.False(lease.Disposed);
        var secondary = Assert.Throws<IOException>(() => captured!.Dispose());
        Assert.Same(retirement, secondary);
        Assert.Same(lease, captured); // A failed release never erases root custody.
        Assert.Empty(services); // No database/service graph was admitted.
    }

    [Fact]
    public void Failed_pre_transfer_callback_and_retirement_preserve_the_untransferred_handle()
    {
        var events = new List<string>();
        var transfer = new InvalidOperationException("Fixture owner publication refused.");
        var retirement = new IOException("Fixture retirement unavailable.");
        var lease = new RecordingLease(events) { Failure = retirement };
        var storageEntered = false;
        var failure = Assert.Throws<AggregateException>(() => new ServiceCollection()
            .AddProtectedLocalDatabase(DatabasePath,
                () => { storageEntered = true; return new RecordingStorage(events); },
                _ => throw transfer, new RecordingOwner(events, lease)));

        Assert.False(storageEntered);
        Assert.Equal(new Exception[] { transfer, retirement }, failure.InnerExceptions);
        Assert.Same(lease, failure.Data["Kanakkupilla.UnretiredProfileLease"]);
    }

    [Fact]
    public void A_directory_in_place_of_the_database_refuses_all_profile_access()
    {
        Directory.CreateDirectory(DatabasePath);
        var events = new List<string>();
        var services = new ServiceCollection();

        Assert.Throws<ProcessProfileLeaseUnavailableException>(() => services.AddProtectedLocalDatabase(
            DatabasePath, () => throw new InvalidOperationException("Must not access protected storage."), _ => { },
            new RecordingOwner(events, new RecordingLease(events))));

        Assert.Empty(events);
        Assert.Empty(services);
        Assert.True(Directory.Exists(DatabasePath));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 99)]
    [InlineData(false, 0)]
    [InlineData(false, 99)]
    public async Task Unknown_role_or_startup_disposition_refuses_before_protected_access(bool role, int value)
    {
        var events = new List<string>();
        var owner = new RecordingLease(events);
        var admission = new RecordingAdmission(owner)
        {
            Role = role ? (LocalInstanceRole)value : LocalInstanceRole.Test,
            Disposition = role ? StartupDisposition.NoPriorDataVerified : (StartupDisposition)value
        };
        IProcessProfileLease? captured = null;
        var entered = false;
        var storage = new RecordingStorage(events);
        var upgraded = false;
        var services = new ServiceCollection();

        var failure = await Record.ExceptionAsync(() => services.AddProtectedLocalDatabaseAsync(
            DatabasePath, () => { entered = true; return storage; }, _ => upgraded = true,
            lease => captured = lease, admission, static () => { }));

        if (role) Assert.IsType<InvalidOperationException>(failure);
        else Assert.IsType<ProcessProfileLeaseUnavailableException>(failure);
        Assert.Equal(!role, entered); // Inert construction is not protected access.
        Assert.False(upgraded);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Empty(services);
        Assert.Equal(0, admission.BaselineVerifications);
        Assert.Equal(role ? 0 : 1, admission.BaselineCaptureCalls);
        Assert.Equal(role ? 0 : 1, admission.DispositionObservations);
        if (role) Assert.Null(captured);
        else
        {
            Assert.NotNull(captured);
            captured!.Dispose();
            Assert.True(owner.Disposed);
        }
    }

    [Theory]
    [InlineData(StartupDisposition.NoPriorDataVerified)]
    [InlineData(StartupDisposition.CurrentSchemaNoMigration)]
    [InlineData(StartupDisposition.UpgradeRequiresVerifiedBaseline)]
    public async Task Disposition_is_observed_after_the_same_original_baseline_settles(StartupDisposition disposition)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var baseline = new TaskCompletionSource<IOriginalBaselineCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var admission = new RecordingAdmission(lease, baseline.Task)
        {
            DispositionFactory = () => baseline.Task.IsCompletedSuccessfully
                ? disposition : StartupDisposition.RefusedOrUnknown
        };
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();
        IProcessProfileLease? captured = null;
        var upgrades = 0;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => storage, _ => upgrades++, owner => captured = owner, admission, static () => { });
        Exception? observationFailure = null;
        Exception? producerFailure = null;
        Exception? cleanupFailure = null;
        try
        {
            Assert.NotNull(captured);
            Assert.False(originalProducer.IsCompleted);
            Assert.Equal(1, admission.BaselineCaptureCalls);
            Assert.Equal(0, admission.DispositionObservations);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.Same(storage, admission.BaselineObservedStorage);
            baseline.TrySetResult(admission);
            Assert.Same(captured, await originalProducer);
            Assert.Equal(1, admission.BaselineCaptureCalls);
            Assert.Equal(1, admission.DispositionObservations);
            Assert.Equal(1, upgrades);
            Assert.Equal(1, storage.Reads);
            Assert.Equal(0, storage.Writes);
            using var provider = services.BuildServiceProvider();
            Assert.Same(baseline.Task, provider.GetRequiredService<Task<IOriginalBaselineCapture>>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalColdStartupCapture>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalBaselineCapture>());
            Assert.Same(storage, provider.GetRequiredService<ISecureStorageService>());
            Assert.False(lease.Disposed);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            baseline.TrySetResult(admission); // Resolve and join even if a setup observation fails.
            producerFailure = await Record.ExceptionAsync(() => originalProducer);
            try { captured?.Dispose(); }
            catch (Exception failure) { cleanupFailure = failure; }
        }
        var failures = new List<Exception>();
        if (observationFailure is not null) failures.Add(observationFailure);
        if (producerFailure is not null && !failures.Any(failure => ReferenceEquals(failure, producerFailure)))
            failures.Add(producerFailure);
        if (cleanupFailure is not null) failures.Add(cleanupFailure);
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Disposition observation, original producer or cleanup failed.", failures);
        Assert.True(lease.Disposed);
    }

    [Theory]
    [InlineData(0)] // The original descriptive observation throws.
    [InlineData(1)] // The observation reenters application close.
    [InlineData(2)] // The original baseline Task is canceled before observation.
    public async Task Baseline_or_disposition_failure_prevents_protected_effects_without_retry(int failureKind)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var closed = false;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Task<IOriginalBaselineCapture>? originalBaseline = failureKind == 2
            ? Task.FromCanceled<IOriginalBaselineCapture>(cancellation.Token) : null;
        Exception originalFailure = failureKind == 1
            ? new OperationCanceledException("Original startup closed during disposition.")
            : new IOException("Original disposition observation failed.");
        var admission = new RecordingAdmission(lease, originalBaseline)
        {
            DispositionFactory = () =>
            {
                if (failureKind != 1) throw originalFailure;
                closed = true;
                return StartupDisposition.NoPriorDataVerified;
            }
        };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        var upgrades = 0;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => storage, _ => upgrades++, owner => captured = owner, admission,
            () => { if (closed) throw originalFailure; });
        var actualFailure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            if (failureKind == 2)
            {
                Assert.Equal(cancellation.Token, Assert.IsAssignableFrom<OperationCanceledException>(actualFailure).CancellationToken);
                Assert.True(originalBaseline!.IsCanceled);
                Assert.True(originalProducer.IsCanceled);
                Assert.Same(originalBaseline, admission.OriginalBaselineTask);
            }
            else Assert.Same(originalFailure, actualFailure);
            Assert.Equal(1, admission.BaselineCaptureCalls);
            Assert.Equal(failureKind == 2 ? 0 : 1, admission.DispositionObservations);
            Assert.Equal(0, admission.BaselineVerifications);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.NotNull(captured);
            Assert.False(lease.Disposed);
        }
        finally { captured?.Dispose(); }
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task Async_registration_reuses_the_same_captured_provider_after_the_original_baseline()
    {
        var events = new List<string>();
        var originalOwner = new RecordingLease(events);
        var baseline = new TaskCompletionSource<IOriginalBaselineCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var admission = new RecordingAdmission(originalOwner, baseline.Task);
        var services = new ServiceCollection();
        IProcessProfileLease? captured = null;
        var storageEntered = false;
        var storage = new RecordingStorage(events);
        var constructorCalls = 0;
        var upgradeCalls = 0;
        var producer = services.AddProtectedLocalDatabaseAsync(DatabasePath, () =>
        {
            Assert.NotNull(captured);
            Assert.False(originalOwner.Disposed);
            storageEntered = true;
            constructorCalls++;
            return storage;
        }, actual =>
        {
            Assert.Same(storage, actual);
            Assert.Same(admission.CapturedStorage, actual);
            upgradeCalls++;
        }, lease => captured = lease, admission, static () => { });

        Exception? observationFailure = null;
        Exception? producerFailure = null;
        try
        {
            Assert.NotNull(captured);
            Assert.False(producer.IsCompleted);
            Assert.True(storageEntered);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.Equal(1, constructorCalls);
            Assert.Equal(0, upgradeCalls);
            Assert.Equal(0, storage.Reads);
            Assert.Empty(services);
            Assert.Same(baseline.Task, admission.OriginalBaselineTask);
            Assert.Same(storage, admission.BaselineObservedStorage);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            baseline.TrySetResult(admission);
            producerFailure = await Record.ExceptionAsync(() => producer);
        }
        try
        {
            if (observationFailure is not null)
            {
                if (producerFailure is not null)
                    throw new AggregateException("Observation and original baseline producer failed.",
                        observationFailure, producerFailure);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observationFailure).Throw();
            }
            Assert.Null(producerFailure);
            Assert.Same(captured, await producer);
            Assert.Equal(1, constructorCalls);
            Assert.Equal(1, upgradeCalls);
            Assert.Equal(1, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.True(admission.ProviderVerifications > 0);
            using var provider = services.BuildServiceProvider();
            Assert.Same(storage, provider.GetRequiredService<ISecureStorageService>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalLocalInstanceCapture>());
            Assert.Same(admission, provider.GetRequiredService<IProtectedDatabaseProfileAdmission>());
            Assert.Same(admission, provider.GetRequiredService<IProtectedDatabaseCurrentAccess>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalColdStartupCapture>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalBaselineCapture>());
            Assert.Same(baseline.Task, provider.GetRequiredService<Task<IOriginalBaselineCapture>>());
        }
        finally { captured?.Dispose(); }
        Assert.True(originalOwner.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Baseline_original_failure_prevents_protected_effects_and_keeps_the_published_lease(bool producerFails)
    {
        var events = new List<string>();
        var primary = new IOException("Original fixture baseline refused.");
        var retirement = new IOException("Original fixture release failed.");
        var originalOwner = new RecordingLease(events) { Failure = retirement };
        var admission = new RecordingAdmission(originalOwner)
        {
            BaselineFailure = producerFails ? null : primary,
            OriginalBaselineTask = producerFails
                ? Task.FromException<IOriginalBaselineCapture>(primary) : null
        };
        var services = new ServiceCollection();
        IProcessProfileLease? captured = null;
        var storageEntered = false;
        var storage = new RecordingStorage(events);
        var upgraded = false;

        var actual = await Record.ExceptionAsync(() => services.AddProtectedLocalDatabaseAsync(
            DatabasePath, () => { storageEntered = true; return storage; }, _ => upgraded = true,
            lease => captured = lease, admission, static () => { }));

        Assert.Same(primary, actual);
        Assert.True(storageEntered);
        Assert.Equal(1, admission.BaselineCaptureCalls);
        Assert.Equal(producerFails ? 0 : 1, admission.DispositionObservations);
        Assert.Same(storage, admission.CapturedStorage);
        Assert.False(upgraded);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Empty(services);
        Assert.NotNull(captured);
        Assert.False(originalOwner.Disposed);
        Assert.Same(retirement, Assert.Throws<IOException>(captured!.Dispose));
        Assert.Same(retirement, Assert.Throws<IOException>(captured.Dispose));
        Assert.Equal(1, events.Count(item => item == "retired"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closing_is_checked_after_original_baseline_and_after_reentrant_frame_verification(bool closesInVerification)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var baseline = new TaskCompletionSource<IOriginalBaselineCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = false;
        var refusal = new OperationCanceledException("Original application admission closed.");
        var admission = new RecordingAdmission(lease, baseline.Task)
        {
            VerificationCallback = closesInVerification ? () => closed = true : null
        };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        var upgraded = false;
        var checks = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => storage, _ => upgraded = true,
            owner => captured = owner, admission, () =>
            {
                checks++;
                if (closed) throw refusal;
            });
        Exception? assertionFailure = null;
        Exception? producerFailure = null;
        var cleanupFailures = new List<Exception>();
        var leaseWasHeldAfterProducer = false;
        try
        {
            Assert.NotNull(captured);
            Assert.False(originalProducer.IsCompleted);
            Assert.True(checks > 0);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.Equal(0, storage.Reads);
            if (!closesInVerification) closed = true;
        }
        catch (Exception failure) { assertionFailure = failure; }
        finally
        {
            if (assertionFailure is not null) closed = true;
            baseline.TrySetResult(admission);
            try { await originalProducer; }
            catch (Exception failure) { producerFailure = failure; }
            leaseWasHeldAfterProducer = !lease.Disposed;
            try { captured?.Dispose(); }
            catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (assertionFailure is not null || cleanupFailures.Count != 0)
        {
            var failures = new List<Exception>();
            if (assertionFailure is not null) failures.Add(assertionFailure);
            if (producerFailure is not null) failures.Add(producerFailure);
            failures.AddRange(cleanupFailures);
            if (failures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            throw new AggregateException("Test observation, original producer or cleanup failed.", failures);
        }
        Assert.Same(refusal, producerFailure);
        Assert.False(upgraded);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Empty(services);
        Assert.True(leaseWasHeldAfterProducer);
        Assert.True(lease.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_provider_capture_or_verification_close_prevents_upgrade_key_and_registration(bool duringVerification)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var closed = false;
        var refusal = new OperationCanceledException("Original startup closed.");
        var admission = new RecordingAdmission(lease)
        {
            ProviderCaptureCallback = duringVerification ? null : () => closed = true,
            ProviderVerificationCallback = duringVerification ? () => closed = true : null
        };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        var constructorCalls = 0;
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => { constructorCalls++; return storage; }, _ => upgrades++,
            owner => captured = owner, admission, () => { if (closed) throw refusal; });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.Same(refusal, failure);
            Assert.Equal(1, constructorCalls);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.NotNull(captured);
            Assert.False(lease.Disposed);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
        }
        finally { captured?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_constructor_or_partial_capture_failure_preserves_first_and_owner(bool constructorFails)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var primary = new IOException("Original fixture provider capture failed.");
        var admission = new RecordingAdmission(lease)
        {
            ProviderCaptureCallback = constructorFails ? null : () => throw primary
        };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        var constructorCalls = 0;
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath, () =>
        {
            constructorCalls++;
            if (constructorFails) throw primary;
            return storage;
        }, _ => upgrades++, owner => captured = owner, admission, static () => { });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.Same(primary, failure);
            Assert.Equal(1, constructorCalls);
            if (constructorFails) Assert.Null(admission.CapturedStorage);
            else Assert.Same(storage, admission.CapturedStorage);
            Assert.NotNull(captured);
            Assert.False(lease.Disposed);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
        }
        finally { captured?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Close_during_original_upgrade_or_key_completion_denies_later_effects(bool duringKey)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var admission = new RecordingAdmission(lease);
        var closed = false;
        var refusal = new OperationCanceledException("Original startup closed.");
        var storage = new RecordingStorage(events) { OnRead = duringKey ? () => closed = true : null };
        var services = new ServiceCollection();
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath, () => storage, actual =>
        {
            Assert.Same(storage, actual);
            upgrades++;
            if (!duringKey) closed = true;
        }, owner => captured = owner, admission, () => { if (closed) throw refusal; });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.Same(refusal, failure);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.Equal(1, upgrades);
            Assert.Equal(duringKey ? 1 : 0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.False(lease.Disposed);
        }
        finally { captured?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Foreign_provider_or_repeated_constructor_refuses_before_protected_effects(bool repeatConstructor)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var storage = new RecordingStorage(events);
        var foreign = new RecordingStorage(events);
        var admission = new RecordingAdmission(lease)
        {
            RepeatConstructor = repeatConstructor,
            ReturnedStorage = repeatConstructor ? null : foreign
        };
        var services = new ServiceCollection();
        var calls = 0;
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => { calls++; return storage; }, _ => upgrades++, owner => captured = owner,
            admission, static () => { });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal(1, calls);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, foreign.Reads);
            Assert.Empty(services);
        }
        finally { captured?.Dispose(); }
    }

    [Fact]
    public async Task Constructor_cannot_reenter_after_original_capture_returns()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var admission = new RecordingAdmission(lease);
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();
        var calls = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => { calls++; return storage; }, static _ => { }, owner => captured = owner,
            admission, static () => { });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.Null(failure);
            Assert.Same(captured, await originalProducer);
            Assert.Throws<InvalidOperationException>(() => admission.RetainedConstructor!());
            Assert.Equal(1, calls);
            using var provider = services.BuildServiceProvider();
            Assert.Same(storage, provider.GetRequiredService<ISecureStorageService>());
        }
        finally { captured?.Dispose(); } // The SAME producer settled before assertions.
    }

    [Fact]
    public async Task Off_thread_original_constructor_refuses_before_startup_or_factory_callbacks_and_its_task_is_joined()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();
        using var constructorStarted = new ManualResetEventSlim();
        using var releaseConstructor = new ManualResetEventSlim();
        Task<ISecureStorageService>? originalConstructorTask = null;
        var captureThread = Environment.CurrentManagedThreadId;
        var constructorThread = 0;
        var constructorCalls = 0;
        var startupChecks = 0;
        var checksBeforeWorker = 0;
        var captureStillOpen = false;
        var attemptedWhileCaptureOpen = false;
        var upgrades = 0;
        var admission = new RecordingAdmission(lease)
        {
            ProviderConstruction = construct =>
            {
                Volatile.Write(ref captureStillOpen, true);
                try
                {
                    originalConstructorTask = Task.Factory.StartNew(() =>
                    {
                        constructorThread = Environment.CurrentManagedThreadId;
                        constructorStarted.Set();
                        releaseConstructor.Wait();
                        attemptedWhileCaptureOpen = Volatile.Read(ref captureStillOpen);
                        return construct();
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    // Observe a genuinely distinct entered thread before releasing its callback.
                    // The exact worker task is retained first and joined again in test finally.
                    Assert.True(constructorStarted.Wait(TimeSpan.FromSeconds(5)));
                    Assert.NotEqual(captureThread, constructorThread);
                    checksBeforeWorker = startupChecks;
                    releaseConstructor.Set();
                    // This test-only wait keeps Capture on stack during the forbidden callback.
                    // It joins an already entered distinct worker, never the helper itself.
                    return originalConstructorTask.GetAwaiter().GetResult();
                }
                finally { Volatile.Write(ref captureStillOpen, false); }
            }
        };
        IProcessProfileLease? captured = null;
        var originalHelper = services.AddProtectedLocalDatabaseAsync(DatabasePath,
            () => { constructorCalls++; return storage; }, _ => upgrades++,
            owner => captured = owner, admission, () => startupChecks++);
        Exception? observationFailure = null;
        Exception? helperFailure = null;
        Exception? constructorFailure = null;
        var cleanupFailures = new List<Exception>();
        try
        {
            helperFailure = await Record.ExceptionAsync(() => originalHelper);
            Assert.IsType<InvalidOperationException>(helperFailure);
            Assert.NotNull(originalConstructorTask);
            Assert.NotEqual(captureThread, constructorThread);
            Assert.True(originalConstructorTask!.IsCompleted);
            Assert.True(attemptedWhileCaptureOpen);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            releaseConstructor.Set();
            helperFailure = await Record.ExceptionAsync(() => originalHelper);
            if (originalConstructorTask is not null)
                constructorFailure = await Record.ExceptionAsync(() => originalConstructorTask);
            try { captured?.Dispose(); }
            catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (observationFailure is not null || cleanupFailures.Count != 0)
        {
            var failures = new List<Exception>();
            if (observationFailure is not null) failures.Add(observationFailure);
            if (helperFailure is not null) failures.Add(helperFailure);
            if (constructorFailure is not null) failures.Add(constructorFailure);
            failures.AddRange(cleanupFailures);
            if (failures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            throw new AggregateException("Observation, original helper/constructor or cleanup failed.", failures);
        }
        var refused = Assert.IsType<InvalidOperationException>(constructorFailure);
        Assert.Same(refused, helperFailure);
        Assert.Contains("original calling thread", refused.Message, StringComparison.Ordinal);
        Assert.Equal(checksBeforeWorker, startupChecks);
        Assert.Equal(0, constructorCalls);
        Assert.Equal(0, upgrades);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Empty(services);
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task Original_provider_verification_failure_preserves_first_without_key_or_registration()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var primary = new IOException("Original fixture key/frame verification failed.");
        var admission = new RecordingAdmission(lease) { ProviderVerificationCallback = () => throw primary };
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        var originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath, () => storage,
            _ => upgrades++, owner => captured = owner, admission, static () => { });
        var failure = await Record.ExceptionAsync(() => originalProducer);
        try
        {
            Assert.Same(primary, failure);
            Assert.Same(storage, admission.CapturedStorage);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.False(lease.Disposed);
        }
        finally { captured?.Dispose(); }
    }

    [Fact]
    public void Historical_unbound_route_refuses_before_sentinel_or_protected_effects()
    {
        var storageEntered = false;
        var actual = Assert.Throws<ProcessProfileLeaseUnavailableException>(() =>
            new ServiceCollection().AddProtectedLocalDatabase(DatabasePath, () =>
            {
                storageEntered = true;
                throw new InvalidOperationException("Must not enter protected storage.");
            }, _ => throw new InvalidOperationException("No lease must be published.")));
        Assert.Equal(ProcessProfileLeaseUnavailableReason.LockingUnverified, actual.Reason);
        Assert.False(storageEntered);
        Assert.False(File.Exists(DatabasePath + ".profile.lock"));
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Development)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Audit)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Installed)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Audit)]
    public void Mobile_wrong_supported_role_refuses_before_any_profile_entry(
        LocalInstanceRole expectedRole, LocalInstanceRole actualRole)
    {
        var events = new List<string>();
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = actualRole };

        Assert.Throws<MobileProfileConfigurationException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, new HostRoleExpectation(expectedRole, HostKind.Mobile), static () => { }));

        Assert.Equal(1, admission.SelectionCalls);
        Assert.Equal(1, admission.RoleReads);
        Assert.Equal(0, admission.LeaseCalls);
        Assert.Equal(0, admission.ColdCaptures);
        Assert.Null(admission.CapturedStorage);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Development)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Audit)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Installed)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Audit)]
    public async Task Passed_mobile_capture_revalidates_role_without_reselecting(
        LocalInstanceRole expectedRole, LocalInstanceRole changedRole)
    {
        var events = new List<string>();
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = expectedRole };
        var original = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
            admission, new HostRoleExpectation(expectedRole, HostKind.Mobile), static () => { });
        admission.Role = changedRole;
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        Exception? observedProducerFailure = null;
        var failures = new List<Exception>();
        try
        {
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
                () => storage, static _ => { }, owner => captured = owner,
                admission, static () => { }, original, new HostRoleExpectation(expectedRole, HostKind.Mobile));
            observedProducerFailure = await Record.ExceptionAsync(() =>
                originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.IsType<MobileProfileConfigurationException>(observedProducerFailure);
            Assert.Equal(1, admission.SelectionCalls);
            Assert.Equal(2, admission.RoleReads);
            Assert.Equal(0, admission.LeaseCalls);
            Assert.Equal(0, admission.ColdCaptures);
            Assert.Null(captured);
            Assert.Null(admission.CapturedStorage);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.Empty(events);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (originalProducer is not null)
            {
                try { await originalProducer; }
                catch (Exception failure)
                {
                    if ((failures.Count != 0 || !ReferenceEquals(failure, observedProducerFailure))
                        && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            try { captured?.Dispose(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Mobile role observation, producer or cleanup failed.", failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mobile_original_selection_or_role_getter_fault_is_preserved(bool roleGetter)
    {
        var events = new List<string>();
        var primary = new IOException("Original fixture selection getter failed.");
        var admission = new RecordingAdmission(new RecordingLease(events))
        {
            Role = LocalInstanceRole.Installed,
            SelectionCallback = roleGetter ? null : () => throw primary,
            RoleCallback = roleGetter ? () => throw primary : null
        };

        var actual = Assert.Throws<IOException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, new HostRoleExpectation(LocalInstanceRole.Installed, HostKind.Mobile), static () => { }));

        Assert.Same(primary, actual);
        Assert.Equal(1, admission.SelectionCalls);
        Assert.Equal(roleGetter ? 1 : 0, admission.RoleReads);
        Assert.Equal(0, admission.LeaseCalls);
        Assert.Equal(0, admission.ColdCaptures);
        Assert.Null(admission.CapturedStorage);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mobile_reentrant_selection_or_role_getter_close_refuses_continuation(bool roleGetter)
    {
        var events = new List<string>();
        var closed = false;
        var refusal = new OperationCanceledException("Original startup closed in its getter.");
        var admission = new RecordingAdmission(new RecordingLease(events))
        {
            Role = LocalInstanceRole.Development,
            SelectionCallback = roleGetter ? null : () => closed = true,
            RoleCallback = roleGetter ? () => closed = true : null
        };

        var actual = Assert.Throws<OperationCanceledException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, new HostRoleExpectation(LocalInstanceRole.Development, HostKind.Mobile), () => { if (closed) throw refusal; }));

        Assert.Same(refusal, actual);
        Assert.Equal(1, admission.SelectionCalls);
        Assert.Equal(roleGetter ? 1 : 0, admission.RoleReads);
        Assert.Equal(0, admission.LeaseCalls);
        Assert.Equal(0, admission.ColdCaptures);
        Assert.Null(admission.CapturedStorage);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Passed_mobile_role_getter_fault_or_close_refuses_before_lease(bool getterThrows)
    {
        var events = new List<string>();
        var closed = false;
        Exception primary = getterThrows ? new IOException("Original role getter failed.")
            : new OperationCanceledException("Original startup closed during role revalidation.");
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = LocalInstanceRole.Installed };
        var original = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
            admission, new HostRoleExpectation(LocalInstanceRole.Installed, HostKind.Mobile), () => { if (closed) throw primary; });
        admission.RoleCallback = () => { if (getterThrows) throw primary; closed = true; };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        Exception? observedProducerFailure = null;
        var failures = new List<Exception>();
        try
        {
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
                () => storage, static _ => { }, owner => captured = owner, admission,
                () => { if (closed) throw primary; }, original, new HostRoleExpectation(LocalInstanceRole.Installed, HostKind.Mobile));
            observedProducerFailure = await Record.ExceptionAsync(() =>
                originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Same(primary, observedProducerFailure);
            Assert.Equal(1, admission.SelectionCalls);
            Assert.Equal(2, admission.RoleReads);
            Assert.Equal(0, admission.LeaseCalls);
            Assert.Equal(0, admission.ColdCaptures);
            Assert.Null(captured);
            Assert.Null(admission.CapturedStorage);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (originalProducer is not null)
            {
                try { await originalProducer; }
                catch (Exception failure)
                {
                    if ((failures.Count != 0 || !ReferenceEquals(failure, observedProducerFailure))
                        && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            try { captured?.Dispose(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original getter observation, producer or cleanup failed.", failures);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, HostKind.Mobile)]
    [InlineData(LocalInstanceRole.Development, HostKind.Mobile)]
    [InlineData(LocalInstanceRole.Test, HostKind.Unspecified)]
    [InlineData(LocalInstanceRole.Audit, HostKind.Unspecified)]
    [InlineData(LocalInstanceRole.Installed, HostKind.Desktop)]
    [InlineData(LocalInstanceRole.Development, HostKind.Desktop)]
    public async Task Named_host_and_generic_roles_retain_one_capture_and_exact_entered_baseline(
        LocalInstanceRole role, HostKind kind)
    {
        HostRoleExpectation? expectation = kind == HostKind.Unspecified ? null : new HostRoleExpectation(role, kind);
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var baseline = new TaskCompletionSource<IOriginalBaselineCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalBaseline = baseline.Task;
        var admission = new RecordingAdmission(lease, originalBaseline) { Role = role };
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        var constructors = 0;
        var upgrades = 0;
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        ServiceProvider? provider = null;
        var failures = new List<Exception>();
        try
        {
            var original = expectation is { } expected ? ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, expected, static () => { }) : null;
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
                () => { constructors++; return storage; }, _ => upgrades++, owner => captured = owner,
                admission, static () => { }, original, expectation);
            Assert.False(originalProducer.IsCompleted);
            Assert.NotNull(captured);
            Assert.False(lease.Disposed);
            Assert.Equal(1, admission.SelectionCalls);
            Assert.Equal(expectation is not null ? 2 : 1, admission.RoleReads);
            Assert.Equal(1, admission.LeaseCalls);
            Assert.Equal(1, admission.ColdCaptures);
            Assert.Same(originalBaseline, admission.OriginalBaselineTask);
            Assert.Same(storage, admission.BaselineObservedStorage);
            Assert.Equal(1, constructors);
            Assert.Equal(0, upgrades);
            Assert.Equal(0, storage.Reads);
            baseline.TrySetResult(admission);
            Assert.Same(captured, await originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(1, upgrades);
            Assert.Equal(1, storage.Reads);
            Assert.Equal(0, storage.Writes);
            provider = services.BuildServiceProvider();
            Assert.Same(admission, provider.GetRequiredService<IOriginalLocalInstanceCapture>());
            Assert.Same(admission, provider.GetRequiredService<IProtectedDatabaseProfileAdmission>());
            Assert.Same(admission, provider.GetRequiredService<IProtectedDatabaseCurrentAccess>());
            Assert.Same(admission, provider.GetRequiredService<IOriginalColdStartupCapture>());
            Assert.Same(originalBaseline, provider.GetRequiredService<Task<IOriginalBaselineCapture>>());
            Assert.Same(storage, provider.GetRequiredService<ISecureStorageService>());
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            // Release the actual supplier before joining either original Task, even after assertion failure.
            baseline.TrySetResult(admission);
            try { await originalBaseline; }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
            if (originalProducer is not null && !ReferenceEquals(originalProducer, originalBaseline))
            {
                try { await originalProducer; }
                catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
            }
            try { provider?.Dispose(); }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
            try { captured?.Dispose(); }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Capture/baseline observation, original Tasks or cleanup failed.", failures);
        Assert.True(lease.Disposed);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, HostKind.Mobile)]
    [InlineData(LocalInstanceRole.Development, HostKind.Mobile)]
    [InlineData(LocalInstanceRole.Installed, HostKind.Desktop)]
    [InlineData(LocalInstanceRole.Development, HostKind.Desktop)]
    public async Task Named_host_close_after_entered_original_baseline_preserves_refusal_and_root_owner(
        LocalInstanceRole role, HostKind kind)
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var baseline = new TaskCompletionSource<IOriginalBaselineCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalBaseline = baseline.Task;
        var admission = new RecordingAdmission(lease, originalBaseline) { Role = role };
        var closed = false;
        var refusal = new OperationCanceledException("Original mobile startup closed during its baseline.");
        void Verify() { if (closed) throw refusal; }
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        Exception? observedProducerFailure = null;
        var failures = new List<Exception>();
        try
        {
            var expectation = new HostRoleExpectation(role, kind);
            var original = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(admission, expectation, Verify);
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath, () => storage,
                static _ => { }, owner => captured = owner, admission, Verify, original, expectation);
            Assert.False(originalProducer.IsCompleted);
            Assert.NotNull(captured);
            Assert.False(lease.Disposed);
            Assert.Same(originalBaseline, admission.OriginalBaselineTask);
            Assert.Same(storage, admission.BaselineObservedStorage);
            closed = true;
            baseline.TrySetResult(admission);
            observedProducerFailure = await Record.ExceptionAsync(() =>
                originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Same(refusal, observedProducerFailure);
            Assert.Equal(1, admission.SelectionCalls);
            Assert.Equal(2, admission.RoleReads);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.False(lease.Disposed);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            baseline.TrySetResult(admission);
            try { await originalBaseline; }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
            if (originalProducer is not null && !ReferenceEquals(originalProducer, originalBaseline))
            {
                try { await originalProducer; }
                catch (Exception failure)
                {
                    if ((failures.Count != 0 || !ReferenceEquals(failure, observedProducerFailure))
                        && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            try { captured?.Dispose(); }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original baseline/refusal observation, Tasks or cleanup failed.", failures);
        Assert.True(lease.Disposed);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Development)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Audit)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Installed)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Audit)]
    public void Desktop_wrong_supported_role_refuses_before_any_profile_entry(
        LocalInstanceRole expectedRole, LocalInstanceRole actualRole)
    {
        var events = new List<string>();
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = actualRole };
        var expectation = new HostRoleExpectation(expectedRole, HostKind.Desktop);

        Assert.Throws<DesktopProfileConfigurationException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, expectation, static () => { }));

        Assert.Equal(1, admission.SelectionCalls);
        Assert.Equal(1, admission.RoleReads);
        Assert.Equal(0, admission.LeaseCalls);
        Assert.Equal(0, admission.ColdCaptures);
        Assert.Null(admission.CapturedStorage);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Unspecified, HostKind.Unspecified)]
    [InlineData(LocalInstanceRole.Installed, HostKind.Unspecified)]
    [InlineData(LocalInstanceRole.Development, (HostKind)99)]
    [InlineData(LocalInstanceRole.Test, HostKind.Desktop)]
    [InlineData(LocalInstanceRole.Audit, HostKind.Mobile)]
    [InlineData((LocalInstanceRole)99, HostKind.Desktop)]
    public async Task Invalid_host_expectation_refuses_both_entries_before_original_callbacks(
        LocalInstanceRole role, HostKind kind)
    {
        var expectation = role == LocalInstanceRole.Unspecified && kind == HostKind.Unspecified
            ? default : new HostRoleExpectation(role, kind);
        var events = new List<string>();
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = LocalInstanceRole.Installed };
        var startupChecks = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                admission, expectation, () => startupChecks++));

        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        Exception? observedProducerFailure = null;
        var failures = new List<Exception>();
        try
        {
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
                () => storage, static _ => { }, owner => captured = owner,
                admission, () => startupChecks++, admission, expectation);
            observedProducerFailure = await Record.ExceptionAsync(() =>
                originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.IsType<ArgumentOutOfRangeException>(observedProducerFailure);
            Assert.Equal(0, startupChecks);
            Assert.Equal(0, admission.SelectionCalls);
            Assert.Equal(0, admission.RoleReads);
            Assert.Equal(0, admission.LeaseCalls);
            Assert.Equal(0, admission.ColdCaptures);
            Assert.Null(captured);
            Assert.Null(admission.CapturedStorage);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.Empty(events);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (originalProducer is not null)
            {
                try { await originalProducer; }
                catch (Exception failure)
                {
                    if ((failures.Count != 0 || !ReferenceEquals(failure, observedProducerFailure))
                        && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            try { captured?.Dispose(); }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Invalid expectation observation, original producer or cleanup failed.", failures);
    }

    [Theory]
    [InlineData(LocalInstanceRole.Installed, LocalInstanceRole.Development)]
    [InlineData(LocalInstanceRole.Development, LocalInstanceRole.Installed)]
    public async Task Desktop_same_capture_revalidates_role_with_desktop_typed_refusal(
        LocalInstanceRole expectedRole, LocalInstanceRole changedRole)
    {
        var events = new List<string>();
        var admission = new RecordingAdmission(new RecordingLease(events)) { Role = expectedRole };
        var expectation = new HostRoleExpectation(expectedRole, HostKind.Desktop);
        var original = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
            admission, expectation, static () => { });
        admission.Role = changedRole;
        var services = new ServiceCollection();
        var storage = new RecordingStorage(events);
        IProcessProfileLease? captured = null;
        Task<IProcessProfileLease>? originalProducer = null;
        Exception? observedProducerFailure = null;
        var failures = new List<Exception>();
        try
        {
            originalProducer = services.AddProtectedLocalDatabaseAsync(DatabasePath,
                () => storage, static _ => { }, owner => captured = owner,
                admission, static () => { }, original, expectation);
            observedProducerFailure = await Record.ExceptionAsync(() =>
                originalProducer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.IsType<DesktopProfileConfigurationException>(observedProducerFailure);
            Assert.Equal(1, admission.SelectionCalls);
            Assert.Equal(2, admission.RoleReads);
            Assert.Equal(0, admission.LeaseCalls);
            Assert.Equal(0, admission.ColdCaptures);
            Assert.Null(captured);
            Assert.Null(admission.CapturedStorage);
            Assert.Equal(0, storage.Reads);
            Assert.Equal(0, storage.Writes);
            Assert.Empty(services);
            Assert.Empty(events);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (originalProducer is not null)
            {
                try { await originalProducer; }
                catch (Exception failure)
                {
                    if ((failures.Count != 0 || !ReferenceEquals(failure, observedProducerFailure))
                        && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            try { captured?.Dispose(); }
            catch (Exception failure) { if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Desktop role observation, original producer or cleanup failed.", failures);
    }

    private sealed class RecordingAdmission(
        RecordingLease originalOwner, Task<IOriginalBaselineCapture>? originalBaselineTask = null)
        : IProtectedDatabaseProfileAdmission, IOriginalLocalInstanceCapture,
          IOriginalColdStartupCapture, IOriginalBaselineCapture, IAdmittedProfileLeaseOwner
    {
        private LocalInstanceRole _role = LocalInstanceRole.Test;
        public LocalInstanceRole Role
        {
            get { RoleReads++; RoleCallback?.Invoke(); return _role; }
            set => _role = value;
        }
        public int SelectionCalls { get; private set; }
        public int RoleReads { get; private set; }
        public int ColdCaptures { get; private set; }
        public int LeaseCalls { get; private set; }
        public Action? SelectionCallback { get; set; }
        public Action? RoleCallback { get; set; }
        public StartupDisposition Disposition { get; init; } = StartupDisposition.NoPriorDataVerified;
        public Func<StartupDisposition>? DispositionFactory { get; init; }
        public int DispositionObservations { get; private set; }
        public int BaselineCaptureCalls { get; private set; }
        public Task<IOriginalBaselineCapture>? OriginalBaselineTask { get; set; } = originalBaselineTask;
        public Exception? BaselineFailure { get; init; }
        public int BaselineVerifications { get; private set; }
        public Action? VerificationCallback { get; init; }
        public Action? ProviderCaptureCallback { get; init; }
        public Action? ProviderVerificationCallback { get; init; }
        public Func<Func<ISecureStorageService>, ISecureStorageService>? ProviderConstruction { get; init; }
        public bool RepeatConstructor { get; init; }
        public ISecureStorageService? ReturnedStorage { get; init; }
        public ISecureStorageService? CapturedStorage { get; private set; }
        public ISecureStorageService? BaselineObservedStorage { get; private set; }
        public Func<ISecureStorageService>? RetainedConstructor { get; private set; }
        public int ProviderVerifications { get; private set; }
        public IOriginalLocalInstanceCapture CaptureSelectedInstance()
        {
            SelectionCalls++;
            SelectionCallback?.Invoke();
            return this;
        }
        public IOriginalColdStartupCapture CaptureOriginalColdStartup()
        {
            ColdCaptures++;
            return this;
        }
        public ISecureStorageService CaptureOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance, IOriginalColdStartupCapture originalCold,
            Func<ISecureStorageService> createInertOriginalProvider)
        {
            Assert.Same(this, originalInstance);
            Assert.Same(this, originalCold);
            RetainedConstructor = createInertOriginalProvider;
            CapturedStorage = ProviderConstruction is { } construct
                ? construct(createInertOriginalProvider) : createInertOriginalProvider();
            ProviderCaptureCallback?.Invoke();
            if (RepeatConstructor) createInertOriginalProvider();
            return ReturnedStorage ?? CapturedStorage!;
        }
        public void VerifyOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance, IOriginalColdStartupCapture originalCold,
            IOriginalBaselineCapture originalBaseline, ISecureStorageService originalStorage)
        {
            Assert.Same(this, originalInstance);
            Assert.Same(this, originalCold);
            Assert.Same(this, originalBaseline);
            Assert.Same(CapturedStorage, originalStorage);
            ProviderVerifications++;
            ProviderVerificationCallback?.Invoke();
        }
        public StartupDisposition ObserveStartupDisposition()
        {
            DispositionObservations++;
            return DispositionFactory is { } observe ? observe() : Disposition;
        }
        public Task<IOriginalBaselineCapture> CaptureColdExistingBaselineAsync()
        {
            BaselineCaptureCalls++;
            Assert.NotNull(CapturedStorage);
            BaselineObservedStorage = CapturedStorage;
            return OriginalBaselineTask ?? Task.FromResult<IOriginalBaselineCapture>(this);
        }
        public void VerifyBeforeMigratoryOpen()
        {
            BaselineVerifications++;
            if (BaselineFailure is not null) throw BaselineFailure;
        }
        public void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance)
        {
            Assert.Same(this, originalInstance);
            VerificationCallback?.Invoke();
        }
        public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string path)
        {
            LeaseCalls++;
            return this;
        }
        public void CloseOnce() => originalOwner.Dispose();
    }

    private sealed class MissingDependency;
    private sealed class InvalidGraph
    {
        public InvalidGraph(MissingDependency missing) => _ = missing;
    }

    private sealed class RecordingOwner(List<string> events, IProcessProfileLease lease)
        : IProcessProfileLeaseProvider
    {
        public Exception? Failure { get; init; }
        public string? AcquiredPath { get; private set; }
        public IProcessProfileLease Acquire(string absolutePersistentLockPath)
        {
            if (Failure is not null) throw Failure;
            AcquiredPath = absolutePersistentLockPath;
            events.Add("acquired");
            return lease;
        }
    }

    private sealed class RecordingLease(List<string> events) : IProcessProfileLease
    {
        public bool Disposed { get; private set; }
        public Exception? Failure { get; init; }
        public void Dispose()
        {
            Disposed = true;
            events.Add("retired");
            if (Failure is not null) throw Failure;
        }
    }

    private sealed class RecordingStorage(List<string> events) : ISecureStorageService
    {
        public string? ExistingKey { get; init; } = "fixture-existing-key";
        public int Writes { get; private set; }
        public int Reads { get; private set; }
        public Action? OnRead { get; init; }
        public Task<string?> GetAsync(string key)
        {
            Reads++;
            events.Add("key-read");
            OnRead?.Invoke();
            return Task.FromResult(ExistingKey);
        }
        public Task SetAsync(string key, string value)
        {
            Writes++;
            return Task.CompletedTask;
        }
        public Task<bool> RemoveAsync(string key) => Task.FromResult(false);
    }
}
