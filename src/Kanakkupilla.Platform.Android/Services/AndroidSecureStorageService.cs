using Android.Content;
using AndroidX.Security.Crypto;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Secure key-value storage backed by AndroidX EncryptedSharedPreferences.
/// Keys and values are encrypted using AES-256-SIV (keys) and AES-256-GCM (values),
/// with the master key stored in the Android Keystore (hardware-backed on supported devices).
/// DPDPA 2023 compliant: encryption key never leaves the hardware-backed keystore.
/// </summary>
public sealed class AndroidSecureStorageService : ISecureStorageService
{
    private const string PrefsFileName = "kanakkupilla_secure_prefs";

    private ISharedPreferences GetPreferences()
    {
        var context = global::Android.App.Application.Context
            ?? throw new InvalidOperationException("Android Application.Context is null");

        var masterKey = new MasterKey.Builder(context)
            .SetKeyScheme(MasterKey.KeyScheme.Aes256Gcm)
            .Build();

        // EncryptedSharedPreferences is marked @Deprecated in Android 35+ bindings
        // but remains the standard AndroidX Security Crypto approach for API 23–34.
        // No replacement API exists in AndroidX as of March 2026.
#pragma warning disable CS0618
        return EncryptedSharedPreferences.Create(
            context,
            PrefsFileName,
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.Aes256Siv,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.Aes256Gcm)
            ?? throw new InvalidOperationException("Failed to create EncryptedSharedPreferences");
#pragma warning restore CS0618
    }

    public Task<string?> GetAsync(string key)
    {
        var prefs = GetPreferences();
        var value = prefs.GetString(key, null);
        return Task.FromResult(value);
    }

    public Task SetAsync(string key, string value)
    {
        var prefs = GetPreferences();
        using var editor = prefs.Edit();
        editor?.PutString(key, value);
        editor?.Apply();
        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key)
    {
        var prefs = GetPreferences();
        var existed = prefs.Contains(key);
        if (existed)
        {
            using var editor = prefs.Edit();
            editor?.Remove(key);
            editor?.Apply();
        }
        return Task.FromResult(existed);
    }
}
