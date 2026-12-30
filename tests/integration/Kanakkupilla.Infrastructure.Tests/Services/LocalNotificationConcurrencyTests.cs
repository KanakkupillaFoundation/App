using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LocalNotificationConcurrencyTests
{
    [Fact]
    public async Task PermissionReturningAfterRestore_CannotEnableNewOwner()
    {
        var gate = new LocalDataOperationCoordinator();
        var data = new DataAccess(gate) { Enabled = false };
        var native = new NativeNotifications { Status = LocalNotificationAuthorizationStatus.NotDetermined };
        var coordinator = new LocalNotificationCoordinator(null!, null!, native, TimeProvider.System,
            coordinator: gate, dataAccess: data);
        var enabling = coordinator.EnableAsync();
        await native.PermissionEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        data.Owner = Guid.NewGuid();
        gate.InvalidateLifecycle();
        native.PermissionResult.SetResult(LocalNotificationAuthorizationStatus.Authorized);
        var result = await enabling.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsEnabled);
        Assert.False(data.Enabled);
        Assert.Equal(0, data.PreferenceWrites);
        Assert.Equal(0, native.Replacements);
    }

    [Fact]
    public async Task DisableDuringOldRefresh_ClearsOldOutputAndWinsFinalState()
    {
        var gate = new LocalDataOperationCoordinator();
        var data = new DataAccess(gate);
        var native = new NativeNotifications { PauseFirstReplacement = true };
        var coordinator = new LocalNotificationCoordinator(null!, null!, native, TimeProvider.System,
            coordinator: gate, dataAccess: data);
        var refreshing = coordinator.RefreshAsync();
        await native.ReplacementEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var disabling = coordinator.DisableAsync();
        native.ReplacementRelease.SetResult();
        await Task.WhenAll(refreshing, disabling).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(data.Enabled);
        Assert.Empty(native.Scheduled);
        Assert.True(native.Replacements >= 2);
    }

    [Fact]
    public async Task GuardedPreferenceWriteQueuedBehindRestore_RevalidatesInsideFreshScope()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kanakkupilla-notification-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            SqlCipherTestRuntime.Configure();
            var services = new ServiceCollection();
            services.AddSingleton<ISecureStorageService, EmptyProviderStorage>();
            services.AddInfrastructure(Path.Combine(directory, "local.db"));
            await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            var gate = provider.GetRequiredService<ILocalDataOperationCoordinator>();
            var data = provider.GetRequiredService<ILocalNotificationDataAccess>();
            await using (var setup = provider.CreateAsyncScope())
            {
                var db = setup.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
                await db.Database.MigrateAsync();
                db.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Original owner" });
                await db.SaveChangesAsync();
            }
            var original = await data.GetIdentityAsync();
            var lease = await gate.EnterAsync();
            var pending = data.SetEnabledAsync(original, true);
            await using (var replacing = provider.CreateAsyncScope())
            {
                var db = replacing.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
                await db.Users.ExecuteDeleteAsync();
                db.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Restored owner" });
                await db.SaveChangesAsync();
                gate.InvalidateLifecycle();
            }
            await lease.DisposeAsync();
            Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
            await using var verifying = provider.CreateAsyncScope();
            Assert.False((await verifying.ServiceProvider.GetRequiredService<KanakkupillaDbContext>().Users.SingleAsync()).AreLocalNotificationsEnabled);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class DataAccess(ILocalDataOperationCoordinator gate) : ILocalNotificationDataAccess
    {
        public Guid Owner { get; set; } = Guid.NewGuid();
        public bool Enabled { get; set; } = true;
        public int PreferenceWrites { get; private set; }
        public Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct = default)
            => Task.FromResult(new LocalNotificationDataIdentity(Owner, gate.Generation));
        public Task<bool> SetEnabledAsync(LocalNotificationDataIdentity identity, bool enabled, CancellationToken ct = default)
        {
            if (identity.OwnerId != Owner || identity.Generation != gate.Generation)
                return Task.FromResult(false);
            Enabled = enabled;
            PreferenceWrites++;
            return Task.FromResult(true);
        }
        public Task<LocalNotificationDataSnapshot?> ReadAsync(LocalNotificationDataIdentity identity, CancellationToken ct = default)
            => Task.FromResult<LocalNotificationDataSnapshot?>(identity.OwnerId != Owner || identity.Generation != gate.Generation
                ? null
                : new LocalNotificationDataSnapshot(Enabled,
                    [new FinancialAlertDto(Guid.NewGuid(), AlertType.SubscriptionDue, AlertSeverity.Info,
                        "Private source", "Private details", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)), false)], []));
    }

    // This fixture has no native adapter or configured provider. Default-off local
    // notification ownership must remain independent of any provider credential.
    private sealed class EmptyProviderStorage : ISecureStorageService
    {
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task SetAsync(string key, string value) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string key) => throw new NotSupportedException();
    }

    private sealed class NativeNotifications : ILocalNotificationService
    {
        public bool IsSupported => true;
        public LocalNotificationActivation? PendingActivation => null;
        public event Action<LocalNotificationActivation>? Activated { add { } remove { } }
        public LocalNotificationAuthorizationStatus Status { get; set; } = LocalNotificationAuthorizationStatus.Authorized;
        public bool PauseFirstReplacement { get; init; }
        public int Replacements { get; private set; }
        public IReadOnlyCollection<LocalNotificationRequest> Scheduled { get; private set; } = [];
        public TaskCompletionSource PermissionEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<LocalNotificationAuthorizationStatus> PermissionResult { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReplacementEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReplacementRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(CancellationToken ct = default) => Task.FromResult(Status);
        public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(CancellationToken ct = default)
        {
            PermissionEntered.SetResult();
            return PermissionResult.Task;
        }
        public async Task ReplaceScheduledAsync(IReadOnlyCollection<LocalNotificationRequest> requests, CancellationToken ct = default)
        {
            Replacements++;
            if (PauseFirstReplacement && Replacements == 1)
            {
                ReplacementEntered.SetResult();
                await ReplacementRelease.Task;
            }
            Scheduled = requests.ToArray();
        }
        public void ClearPendingActivation() { }
    }
}
