using Innvt.Framework.AI.Abstractions;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GatewayProviderCapabilitySourceTests
{
    [Fact]
    public async Task SharedPortCompositionAndCachedReadsSpendNoProtectedStorageOrHttp()
    {
        var storage = new GatewayTestStorage();
        var client = new GatewayTestClient();
        await using var provider = new ServiceCollection().AddSingleton<ISecureStorageService>(storage)
            .AddInfrastructure("unused-provider-composition.db").AddSingleton<IGatewayCapabilitiesClient>(client)
            .BuildServiceProvider();

        var source = provider.GetRequiredService<IProviderCapabilitySource>();
        Assert.Same(source, provider.GetRequiredService<IProviderCapabilitySource>());
        Assert.Equal(ProviderConfigurationKnowledge.Unknown, source.GetCachedStatus().ConfigurationKnowledge);
        Assert.Equal(ProviderConfigurationKnowledge.Unknown, source.GetCachedStatus().ConfigurationKnowledge);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Equal(0, storage.Removals);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public void NotificationsRelayOnlyTheHostEventAndObserversReadSafeMemory()
    {
        var connection = new ObservedConnection();
        var source = new GatewayProviderCapabilitySource(connection);
        var notifications = 0;
        object? observedSender = null;
        ProviderCapabilitySnapshot? observed = null;
        EventHandler observer = (sender, _) =>
        {
            notifications++;
            observedSender = sender;
            observed = source.GetCachedStatus();
        };

        source.StateChanged += observer;
        Assert.Equal(0, connection.CacheReads);
        connection.Publish();
        Assert.Equal(1, notifications);
        Assert.Same(connection, observedSender);
        Assert.Equal(ProviderConfigurationKnowledge.Unknown, observed!.ConfigurationKnowledge);
        Assert.Equal(1, connection.CacheReads);
        source.StateChanged -= observer;
        connection.Publish();
        Assert.Equal(1, notifications);
        Assert.Equal(1, connection.CacheReads);
        Assert.Equal(0, connection.CheckCalls);
        Assert.Equal(0, connection.ProtectedActions);
    }

    [Theory]
    [InlineData(GatewayConnectionError.TimedOut, ProviderDiscoveryError.TimedOut)]
    [InlineData(GatewayConnectionError.GatewayUnavailable, ProviderDiscoveryError.GatewayUnavailable)]
    public async Task DiscoveryReturnsItsOwnFailureEvenWhenHostCacheHasLaterSuccess(
        GatewayConnectionError error, ProviderDiscoveryError expected)
    {
        var connection = new ObservedConnection();
        using var caller = new CancellationTokenSource();
        CancellationToken observedToken = default;
        connection.Check = ct =>
        {
            observedToken = ct;
            connection.Cached = Status(GatewayConfigurationKnowledge.Loaded, GatewayConnectionState.Connected)
                with
            { CheckedAtUtc = new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero) };
            return Task.FromResult(Status(GatewayConfigurationKnowledge.Loaded, GatewayConnectionState.Failed)
                with
            { Error = error });
        };

        var result = await new GatewayProviderCapabilitySource(connection).DiscoverAsync(caller.Token);
        Assert.Equal(caller.Token, observedToken);
        Assert.Equal(1, connection.CheckCalls);
        Assert.Equal(0, connection.CacheReads);
        Assert.Equal(0, connection.ProtectedActions);
        Assert.Equal(expected, result.Error);
        Assert.Equal(ProviderConnectionState.Failed, result.ConnectionState);
        Assert.Null(result.CheckedAtUtc);
        Assert.Equal(GatewayConnectionState.Connected, connection.Cached.ConnectionState);
    }

    [Fact]
    public void ProjectionKeepsUnknownProtectedFailureAndKnownAbsenceDistinct()
    {
        var unknown = GatewayProviderCapabilitySource.Project(Status());
        var inaccessible = GatewayProviderCapabilitySource.Project(
            Status(GatewayConfigurationKnowledge.ProtectedStorageUnavailable)
                with
            { Error = GatewayConnectionError.SecureStorageUnavailable });
        var absent = GatewayProviderCapabilitySource.Project(
            Status(GatewayConfigurationKnowledge.Loaded, GatewayConnectionState.NotConfigured)
                with
            { Error = GatewayConnectionError.NotConfigured });

        Assert.False(unknown.IsConfigurationLoaded);
        Assert.Equal(ProviderConfigurationKnowledge.Unknown, unknown.ConfigurationKnowledge);
        Assert.False(inaccessible.IsConfigurationLoaded);
        Assert.Equal(ProviderConfigurationKnowledge.ProtectedStorageUnavailable, inaccessible.ConfigurationKnowledge);
        Assert.Equal(ProviderDiscoveryError.SecureStorageUnavailable, inaccessible.Error);
        Assert.True(absent.IsConfigurationLoaded);
        Assert.False(absent.HasConfiguration);
        Assert.False(absent.ConsentEnabled);
        Assert.False(absent.HasCredential);
        Assert.Equal(ProviderConnectionState.NotConfigured, absent.ConnectionState);
        Assert.Equal(ProviderDiscoveryError.NotConfigured, absent.Error);
        Assert.Empty(unknown.Capabilities); // An uninitialized immutable host array is safe empty metadata.
        Assert.Empty(inaccessible.Capabilities);
        Assert.Empty(absent.Capabilities);
    }

    [Fact]
    public void ProjectionPreservesPlacementAndNeverInventsAModelOrLocalImplementation()
    {
        var checkedAt = new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero);
        var snapshot = GatewayProviderCapabilitySource.Project(
            Status(GatewayConfigurationKnowledge.Loaded, GatewayConnectionState.Connected) with
            {
                HasConfiguration = true,
                ConsentEnabled = true,
                HasAccessToken = true,
                CheckedAtUtc = checkedAt,
                Capabilities =
                [
                    new("server-summary", GatewayCapabilityState.Available, GatewayCapabilityExecutionLocation.ServerLocal),
                    new("remote-summary", GatewayCapabilityState.Available, GatewayCapabilityExecutionLocation.RemoteProvider),
                    new("local-model", GatewayCapabilityState.Unsupported, GatewayCapabilityExecutionLocation.PlatformManagedLocal),
                    new("future-location", (GatewayCapabilityState)999, (GatewayCapabilityExecutionLocation)999),
                ],
            });

        Assert.True(snapshot.HasConfiguration);
        Assert.True(snapshot.ConsentEnabled);
        Assert.True(snapshot.HasCredential);
        Assert.Equal(checkedAt, snapshot.CheckedAtUtc);
        Assert.Collection(snapshot.Capabilities,
            row => { Assert.Equal("server-summary", row.Id); Assert.Equal(ProviderExecutionLocation.PrivateServer, row.ExecutionLocation); },
            row => Assert.Equal(ProviderExecutionLocation.RemoteProvider, row.ExecutionLocation),
            row => { Assert.Equal(ProviderCapabilityState.Unsupported, row.State); Assert.Equal(ProviderExecutionLocation.PlatformManagedLocal, row.ExecutionLocation); },
            row => { Assert.Equal(ProviderCapabilityState.Unsupported, row.State); Assert.Equal(ProviderExecutionLocation.Unknown, row.ExecutionLocation); });
        Assert.All(snapshot.Capabilities, row => Assert.Null(row.Model));
    }

    [Fact]
    public async Task SharedDiscoveryRetainsHostConsentAndOnePhysicalAdmissionWhenACallerCancels()
    {
        var fixture = new GatewayFixture();
        var source = new GatewayProviderCapabilitySource(fixture.Service);
        await fixture.ConfigureAsync(consent: false);
        var reads = fixture.Storage.Reads;
        var disabled = await source.DiscoverAsync();
        Assert.Equal(ProviderDiscoveryError.Disabled, disabled.Error);
        Assert.Equal(0, fixture.Client.Calls);
        Assert.Equal(reads, fixture.Storage.Reads);

        await fixture.ConfigureAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        CancellationToken workerToken = default;
        fixture.Client.Check = (_, _, ct) =>
        {
            workerToken = ct;
            entered.TrySetResult();
            return release.Task;
        };
        using var caller = new CancellationTokenSource();
        var first = source.DiscoverAsync(caller.Token);
        var second = source.DiscoverAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.False(workerToken.IsCancellationRequested);
            Assert.False(second.IsCompleted);
            Assert.Equal(1, fixture.Client.Calls);
        }
        finally
        {
            release.TrySetResult(new(
                [new("server-summary", GatewayCapabilityState.Available, GatewayCapabilityExecutionLocation.ServerLocal)],
                GatewayConnectionError.None));
        }
        var result = await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ProviderConnectionState.Connected, result.ConnectionState);
        Assert.Equal(ProviderDiscoveryError.None, result.Error);
        Assert.Equal(ProviderExecutionLocation.PrivateServer, Assert.Single(result.Capabilities).ExecutionLocation);
        Assert.Equal(1, fixture.Client.Calls);
    }

    private static GatewayConnectionStatusDto Status(
        GatewayConfigurationKnowledge knowledge = GatewayConfigurationKnowledge.Unknown,
        GatewayConnectionState connection = GatewayConnectionState.Unknown)
        => new(knowledge, connection, false, false, false, null, default, GatewayConnectionError.None);

    private sealed class ObservedConnection : IOptionalGatewayConnectionService
    {
        public event EventHandler? StateChanged;
        public GatewayConnectionStatusDto Cached { get; set; } = Status();
        public Func<CancellationToken, Task<GatewayConnectionStatusDto>> Check { get; set; }
            = _ => throw new InvalidOperationException("No explicit discovery is expected.");
        public int CacheReads { get; private set; }
        public int CheckCalls { get; private set; }
        public int ProtectedActions { get; private set; }

        public void Publish() => StateChanged?.Invoke(this, EventArgs.Empty);
        public GatewayConnectionStatusDto GetCachedStatus() { CacheReads++; return Cached; }
        public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default)
        { CheckCalls++; return Check(ct); }

        private Task<GatewayConnectionStatusDto> UnexpectedProtectedAction()
        {
            ProtectedActions++;
            throw new InvalidOperationException("The metadata adapter must not configure or load protected state.");
        }
        public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default) => UnexpectedProtectedAction();
        public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(string baseAddress, string accessToken,
            bool consentEnabled, CancellationToken ct = default) => UnexpectedProtectedAction();
        public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default) => UnexpectedProtectedAction();
        public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default) => UnexpectedProtectedAction();
        public void CancelPendingCheck() => throw new InvalidOperationException("The metadata adapter does not own the host session.");
    }
    [Fact]
    public void OriginalCapabilityRejectsMissingCompanionBeforeLegacyEntry()
    {
        var connection = new ObservedConnection();
        var source = new GatewayProviderCapabilitySource(connection);
        Assert.True(source.UsesConnection(connection));
        Assert.False(source.UsesConnection(new ObservedConnection()));
        Assert.Throws<InvalidOperationException>(() => { _ = source.BeginCheckCapabilitiesAsync(); });
        Assert.Equal(0, connection.CheckCalls);
        Assert.Equal(0, connection.ProtectedActions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OriginalCapabilityReturnsExactTaskAndRetainsRealEnteredHttpAfterCallerWait(bool cancelCaller)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var source = new GatewayProviderCapabilitySource(fixture.Service);
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        fixture.Client.Check = (_, _, _) => { entered.TrySetResult(); return release.Task; };
        using var caller = new CancellationTokenSource();
        var actual = source.BeginCheckCapabilitiesAsync();
        Task<GatewayConnectionStatusDto>? observed = null;
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(source.UsesConnection(fixture.Service));
            Assert.False(actual.IsCompleted);
            // This is caller-only observation; it neither re-enters the service nor owns its token.
            observed = actual.WaitAsync(cancelCaller ? TimeSpan.FromSeconds(5) : TimeSpan.Zero, caller.Token);
            if (cancelCaller) caller.Cancel();
            if (cancelCaller) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observed);
            else await Assert.ThrowsAsync<TimeoutException>(() => observed);
            verified.Add(observed);
            Assert.False(actual.IsCompleted);
            Assert.Equal(1, fixture.Client.Calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(new([], GatewayConnectionError.None));
            var failures = new List<Exception>();
            if (observation is not null) failures.Add(observation);
            foreach (var task in new Task?[] { observed, actual }.Where(task => task is not null).Cast<Task>())
            {
                try { await task; }
                catch (Exception failure)
                {
                    if (observation is not null || !verified.Contains(task))
                        if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
                }
            }
            if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException("Original capability fixture settlement failed.", failures);
        }
        Assert.Equal(GatewayConnectionError.None, (await actual).Error);
        Assert.Equal(1, fixture.Client.Calls);
    }


}
