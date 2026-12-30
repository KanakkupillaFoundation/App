using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Recovery;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class ProtectedLocalDatabaseRegistrationTests
{
    [Fact]
    public async Task Default_infrastructure_keeps_recovery_optional_and_editor_draft_read_fails_closed()
    {
        var services = new ServiceCollection().AddInfrastructure(DatabasePath);
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IFormRecoveryStoreFactory));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(SqliteFormRecoveryDocumentStore));
        await using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<IFormRecoveryStoreFactory>());
        var work = provider.GetRequiredService<IAppWorkLifetime>();
        var locked = new AppLockState(TimeProvider.System); locked.Configure(false);
        var view = new AddEditAccountViewModel(null!, null!, work, recoveryLockState: locked) { Name = "unfinished" };
        var commands = view.DraftRecovery;
        try
        {
            await commands.ReadCommand.ExecuteAsync(null);
            Assert.Equal("unfinished", view.Name);
            Assert.Null(commands.ObservedPayload); Assert.False(commands.CanResume);
            Assert.Null(commands.FirstFailure);
            Assert.Contains("unavailable", commands.Status);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Original_protected_registration_resolves_recovery_factory_without_entering_another_provider_or_database_operation()
    {
        var events = new List<string>();
        var lease = new RecordingLease(events);
        var admission = new RecordingAdmission(lease);
        var storage = new RecordingStorage(events);
        var services = new ServiceCollection();
        IProcessProfileLease? retained = null;
        try
        {
            var returned = await services.AddProtectedLocalDatabaseAsync(DatabasePath, () => storage, _ => { },
                owner => retained = owner, admission, () => { });
            await using var provider = services.BuildServiceProvider();
            var factory = Assert.IsType<SqliteFormRecoveryStoreFactory>(provider.GetRequiredService<IFormRecoveryStoreFactory>());
            Assert.Same(factory, provider.GetRequiredService<IFormRecoveryStoreFactory>());
            var reads = storage.Reads; var writes = storage.Writes;
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(SqliteFormRecoveryDocumentStore) &&
                descriptor.Lifetime == ServiceLifetime.Scoped);
            Assert.Same(returned, retained); Assert.False(lease.Disposed);
            Assert.Equal(reads, storage.Reads); Assert.Equal(writes, storage.Writes);
            // Resolving the binding graph is not a native admission, schema creation or draft operation.
            await provider.GetRequiredService<IAppWorkLifetime>().CloseAsync();
        }
        finally { retained?.Dispose(); }
    }
}
