using Innvt.Framework.AI.Abstractions;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Infrastructure.Services.Ai;

/// <summary>
/// Fail-closed <see cref="IAiCloudCredentialProvider"/> reading optional cloud AI credentials
/// from Kanakkupilla's admitted <see cref="ISecureStorageService"/> strictly when explicit user
/// opt-in permits cloud egress. Missing opt-in, unavailable protected storage, or missing secrets
/// always deny cloud credentials without inventing fallback keys or writing secrets into logs.
/// </summary>
public sealed class KanakkupillaCloudAiCredentialProvider : IAiCloudCredentialProvider
{
    public const string KeyPrefix = "kanakkupilla.ai.cloud.credential.";

    private readonly ISecureStorageService? _secureStorage;
    private readonly Func<bool> _isCloudOptInEnabled;

    public KanakkupillaCloudAiCredentialProvider(
        ISecureStorageService? secureStorage,
        Func<bool>? isCloudOptInEnabled = null)
    {
        _secureStorage = secureStorage;
        _isCloudOptInEnabled = isCloudOptInEnabled ?? (static () => false);
    }

    public async Task<AiCloudCredentialLease> TryAcquireAsync(
        string providerId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ct.ThrowIfCancellationRequested();

        var normalized = providerId.Trim();
        if (normalized.Contains('\0', StringComparison.Ordinal) ||
            normalized.Contains('/', StringComparison.Ordinal) ||
            normalized.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("ProviderId contains invalid characters.", nameof(providerId));
        }

        if (!_isCloudOptInEnabled())
        {
            return new AiCloudCredentialLease(
                ProviderId: normalized,
                Status: AiCloudCredentialStatus.RevokedOrDenied,
                SecretMaterial: null,
                DiagnosticCode: "cloud_ai_opt_in_disabled");
        }

        if (_secureStorage is null)
        {
            return new AiCloudCredentialLease(
                ProviderId: normalized,
                Status: AiCloudCredentialStatus.ProtectedStorageUnavailable,
                SecretMaterial: null,
                DiagnosticCode: "protected_storage_unavailable");
        }

        string? secret;
        try
        {
            secret = await _secureStorage.GetAsync(GetStorageKey(normalized)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new AiCloudCredentialLease(
                ProviderId: normalized,
                Status: AiCloudCredentialStatus.ProtectedStorageUnavailable,
                SecretMaterial: null,
                DiagnosticCode: "protected_storage_read_failed");
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            return new AiCloudCredentialLease(
                ProviderId: normalized,
                Status: AiCloudCredentialStatus.NotConfigured,
                SecretMaterial: null,
                DiagnosticCode: "cloud_credentials_not_configured");
        }

        return new AiCloudCredentialLease(
            ProviderId: normalized,
            Status: AiCloudCredentialStatus.Available,
            SecretMaterial: secret.Trim(),
            DiagnosticCode: "protected_storage_credential_leased");
    }

    public static string GetStorageKey(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        return $"{KeyPrefix}{providerId.Trim().ToLowerInvariant()}";
    }
}
