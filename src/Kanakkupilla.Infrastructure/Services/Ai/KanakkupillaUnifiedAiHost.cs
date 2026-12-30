using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.AI.Ava;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kanakkupilla.Infrastructure.Services.Ai;

/// <summary>
/// Centralized composition helper anchoring Framework's <see cref="UnifiedAiHostFactory"/>
/// and <see cref="AvaLocalModelCachePathResolver"/> onto Kanakkupilla's admitted profile role
/// without duplicating model-cache or cloud-credential governance plumbing.
/// </summary>
public static class KanakkupillaUnifiedAiHost
{
    public static UnifiedAiGovernanceRegistration CreateFailClosedDefault(
        UnifiedAiServiceOptions? options = null,
        IAiCloudCredentialProvider? cloudCredentialProvider = null,
        CanonicalLocalInstanceRoleBinding? roleBinding = null,
        IMemKernelStore? memKernelStore = null,
        MemKernelStoreConfig? memKernelConfig = null,
        IFirecrawlEngine? firecrawlEngine = null)
    {
        var effectiveOptions = options ?? new UnifiedAiServiceOptions
        {
            DefaultRoutingPolicy = AiRoutingPolicy.OfflineOnlyDefault,
            AllowCloudEgress = false,
            RequireSystem1PiiGuard = true,
            AllowStagedNativeRuntimeOpen = false,
            PreferNativeSystem1Guard = false,
        };
        effectiveOptions.Validate();

        var resolvedStore = memKernelStore ?? CreateInMemoryMemKernelStore(roleBinding, memKernelConfig);
        return UnifiedAiHostFactory.Create(
            sessionHost: null,
            options: effectiveOptions,
            roleBinding: roleBinding,
            cloudCredentialProvider: cloudCredentialProvider ?? NullFailClosedCloudCredentialProvider.Instance,
            safetyGuard: AvaSystem1BaselineSafetyGuard.Instance,
            cachePathResolver: AvaLocalModelCachePathResolver.Instance,
            runtimeOpenAttempted: false,
            memKernelStore: resolvedStore,
            firecrawlEngine: firecrawlEngine);
    }

    public static AvaMemKernelStore CreateInMemoryMemKernelStore(
        CanonicalLocalInstanceRoleBinding? roleBinding = null,
        MemKernelStoreConfig? config = null)
    {
        var effectiveConfig = ResolveMemKernelConfig(roleBinding, config);
        return AvaMemKernelStore.CreateInMemory(effectiveConfig);
    }

    public static async Task<UnifiedAiGovernanceRegistration> OpenStagedForProfileAsync(
        CanonicalLocalInstanceRoleBinding roleBinding,
        UnifiedAiServiceOptions? options = null,
        IAiCloudCredentialProvider? cloudCredentialProvider = null,
        IUnifiedAiChatClient? rawCloudChatClient = null,
        IUnifiedAiEmbeddingClient? rawCloudEmbeddingClient = null,
        CancellationToken ct = default,
        IMemKernelStore? memKernelStore = null,
        MemKernelStoreConfig? memKernelConfig = null,
        IFirecrawlEngine? firecrawlEngine = null)
    {
        ArgumentNullException.ThrowIfNull(roleBinding);
        var effectiveOptions = options ?? new UnifiedAiServiceOptions
        {
            DefaultRoutingPolicy = AiRoutingPolicy.OfflineOnlyDefault,
            AllowCloudEgress = false,
            RequireSystem1PiiGuard = true,
            AllowStagedNativeRuntimeOpen = true,
            PreferNativeSystem1Guard = true,
        };
        effectiveOptions.Validate();

        var registration = await UnifiedAiHostFactory.OpenStagedAsync(
            roleBinding: roleBinding,
            options: effectiveOptions,
            cloudCredentialProvider: cloudCredentialProvider ?? NullFailClosedCloudCredentialProvider.Instance,
            safetyGuard: AvaSystem1BaselineSafetyGuard.Instance,
            rawCloudChatClient: rawCloudChatClient,
            rawCloudEmbeddingClient: rawCloudEmbeddingClient,
            cachePathResolver: AvaLocalModelCachePathResolver.Instance,
            ct: ct,
            memKernelStore: memKernelStore,
            firecrawlEngine: firecrawlEngine).ConfigureAwait(false);

        if (memKernelStore is not null && firecrawlEngine is not null)
            return registration;

        var resolvedConfig = ResolveMemKernelConfig(roleBinding, memKernelConfig);
        AvaNativeLibraryApi? nativeApi = null;
        if (registration.RuntimeOpenAttempted &&
            registration.RuntimeOpenError is null &&
            (string.IsNullOrWhiteSpace(effectiveOptions.TargetRid) ||
             string.Equals(effectiveOptions.TargetRid, AvaNativeLibraryApi.GetCurrentHostRid(), StringComparison.Ordinal)))
        {
            _ = AvaNativeLibraryApi.TryLoadDefault(out nativeApi, out _, effectiveOptions.StagedBaseDirectory);
        }

        IMemKernelStore? ownedMemKernelStore = null;
        var nativeAdopted = false;
        IMemKernelStore resolvedStore;
        if (memKernelStore is not null)
        {
            resolvedStore = memKernelStore;
        }
        else if (nativeApi is not null &&
                 nativeApi.HasMemKernelExports &&
                 nativeApi.TryCreateMemKernelNativeApi(out var memKernelNativeApi) &&
                 AvaMemKernelStore.TryOpenNative(memKernelNativeApi, resolvedConfig, out var nativeStore, out _))
        {
            resolvedStore = nativeStore;
            ownedMemKernelStore = nativeStore;
            nativeAdopted = true;
        }
        else
        {
            resolvedStore = AvaMemKernelStore.CreateInMemory(resolvedConfig);
            ownedMemKernelStore = resolvedStore;
        }

        var resolvedFirecrawl = firecrawlEngine;
        if (resolvedFirecrawl is null &&
            nativeApi is not null &&
            nativeApi.HasFirecrawlExports &&
            AvaFirecrawlEngine.TryCreate(nativeApi, out var nativeFirecrawl, out _))
        {
            resolvedFirecrawl = nativeFirecrawl;
            nativeAdopted = true;
        }

        if (nativeApi is not null && !nativeAdopted)
            nativeApi.TryReleaseUnenteredLibrary();

        return new UnifiedAiGovernanceRegistration(
            client: registration.Client,
            credentialProvider: registration.CredentialProvider,
            cachePathResolver: registration.CachePathResolver,
            options: registration.Options,
            cacheLocation: registration.CacheLocation,
            ownedDisposable: ownedMemKernelStore is not null
                ? new CompositeAsyncDisposable(registration, ownedMemKernelStore)
                : registration,
            runtimeOpenAttempted: registration.RuntimeOpenAttempted,
            runtimeOpenError: registration.RuntimeOpenError,
            consentGate: registration.ConsentGate,
            memKernelStore: resolvedStore,
            firecrawlEngine: resolvedFirecrawl);
    }

    private static MemKernelStoreConfig ResolveMemKernelConfig(
        CanonicalLocalInstanceRoleBinding? roleBinding,
        MemKernelStoreConfig? config)
    {
        if (config is not null)
        {
            config.Validate();
            return config;
        }

        var roleNamespace = roleBinding is not null
            ? $"kanakkupilla.{roleBinding.Role.ToString().ToLowerInvariant()}"
            : "kanakkupilla.default";
        return new MemKernelStoreConfig(
            CapacityBytes: MemKernelStoreConfig.DefaultCapacityBytes,
            PersistenceSnapshotPath: null,
            Namespace: roleNamespace,
            EnforceStrictTrustPrecedence: true);
    }

    private sealed class CompositeAsyncDisposable(
        IAsyncDisposable primary,
        IAsyncDisposable secondary) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                await secondary.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await primary.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public static IFinanceAiIntelligenceService CreateFinanceIntelligenceService(
        UnifiedAiGovernanceRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        return new FinanceAiIntelligenceService(
            registration.Client,
            unloadLocalBrainAsync: ct => registration.Client is AvaUnifiedAiClient ava
                ? ava.UnloadLocalBrainAsync(ct)
                : Task.FromResult(false),
            configureLanguageTrackAsync: async (policy, ct) =>
            {
                if (registration.Client is not AvaUnifiedAiClient ava || policy.LanguageTrack is not { } track)
                    return false;
                var availability = await ava.GetAvailabilityAsync(ct).ConfigureAwait(false);
                if (!availability.IsLocalAvaCoreReady)
                    return false;
                var route = await ava.ConfigureHybridRouteAsync(
                    new AvaHybridRouteConfigureRequest(
                        policy,
                        AirGapped: policy.Mode == AiExecutionRoutingMode.OfflineOnly || !policy.AllowCloudEgress,
                        LanguageTrack: track),
                    ct).ConfigureAwait(false);
                return route.Succeeded;
            });
    }

    public static void RegisterUnifiedAiServices(
        IServiceCollection services,
        UnifiedAiGovernanceRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registration);

        UnifiedAiHostFactory.RegisterServices(
            registration,
            (serviceType, instance) => services.Replace(ServiceDescriptor.Singleton(serviceType, instance)));

        services.Replace(ServiceDescriptor.Singleton(registration));
        services.Replace(ServiceDescriptor.Singleton<IFinanceAiIntelligenceService>(
            CreateFinanceIntelligenceService(registration)));
    }
}
