using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Platform.Android.Services;

public sealed class AndroidBiometricUnlockService : IBiometricUnlockService
{
    private const string AndroidKeyStore = "AndroidKeyStore";
    private const string KeyAlias = "kanakkupilla.biometric.unlock.v1";
    private const string CipherTransformation = "AES/CBC/PKCS7Padding";

    private readonly AndroidActivityProvider _activityProvider;
    private readonly object _keyStoreGate = new();

    public AndroidBiometricUnlockService(AndroidActivityProvider activityProvider)
    {
        _activityProvider = activityProvider;
    }

    public bool IsAvailable
    {
        get
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.R)
                return false;

            try
            {
                var activity = _activityProvider.Current;
                var manager = activity?.GetSystemService(Context.BiometricService) as BiometricManager;
                return manager?.CanAuthenticate((int)BiometricManagerAuthenticators.BiometricStrong)
                    == BiometricCode.Success;
            }
            catch (Java.Lang.Exception)
            {
                return false;
            }
        }
    }

    public async Task<bool> AuthenticateAsync(CancellationToken ct = default)
    {
        var activity = _activityProvider.Current;
        if (activity is null || !IsAvailable || Build.VERSION.SdkInt < BuildVersionCodes.R)
            return false;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellationSignal = new CancellationSignal();
        using var registration = ct.Register(() =>
        {
            cancellationSignal.Cancel();
            tcs.TrySetResult(false);
        });

        Cipher cipher;
        try
        {
            cipher = CreateAuthenticatedCipher();
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }

        using (cipher)
        {
            var challenge = RandomNumberGenerator.GetBytes(32);
            try
            {
                var mainExecutor = activity.MainExecutor
                    ?? throw new InvalidOperationException("Android main executor is unavailable.");

                using var cryptoObject = new BiometricPrompt.CryptoObject(cipher);
                using var prompt = new BiometricPrompt.Builder(activity)
                    .SetTitle("Unlock Kanakkupilla")
                    .SetSubtitle("Use your device biometrics")
                    .SetDescription("Your financial data stays on this device.")
                    .SetAllowedAuthenticators((int)BiometricManagerAuthenticators.BiometricStrong)
                    .SetNegativeButton("Use PIN", mainExecutor, new NegativeButtonListener(tcs))
                    .Build();

                prompt.Authenticate(
                    cryptoObject,
                    cancellationSignal,
                    mainExecutor,
                    new AuthenticationCallback(tcs, challenge));

                return await tcs.Task.ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(challenge);
            }
        }
    }

    private Cipher CreateAuthenticatedCipher()
    {
        lock (_keyStoreGate)
        {
            try
            {
                return CreateAuthenticatedCipherCore();
            }
            catch (InvalidKeyException)
            {
                DeleteKey();
                return CreateAuthenticatedCipherCore();
            }
        }
    }

    private static Cipher CreateAuthenticatedCipherCore()
    {
        var key = GetOrCreateKey();
        var cipher = Cipher.GetInstance(CipherTransformation)
            ?? throw new InvalidOperationException("Android biometric cipher is unavailable.");

        try
        {
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);
            return cipher;
        }
        catch
        {
            cipher.Dispose();
            throw;
        }
    }

    private static IKey GetOrCreateKey()
    {
        using var keyStore = KeyStore.GetInstance(AndroidKeyStore)
            ?? throw new InvalidOperationException("Android Keystore is unavailable.");
        keyStore.Load(null, null);

        var existingKey = keyStore.GetKey(KeyAlias, null);
        if (existingKey is not null)
            return existingKey;

        using var keyGenerator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, AndroidKeyStore)
            ?? throw new InvalidOperationException("Android Keystore AES generator is unavailable.");
        using var parameters = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt)
            .SetBlockModes(KeyProperties.BlockModeCbc)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingPkcs7)
            .SetUserAuthenticationRequired(true)
            .SetUserAuthenticationParameters(
                0,
                (int)KeyPropertiesAuthType.BiometricStrong)
            .SetInvalidatedByBiometricEnrollment(true)
            .Build();

        keyGenerator.Init(parameters);
        return keyGenerator.GenerateKey()
            ?? throw new InvalidOperationException("Android biometric key generation failed.");
    }

    private static void DeleteKey()
    {
        using var keyStore = KeyStore.GetInstance(AndroidKeyStore);
        keyStore?.Load(null, null);
        if (keyStore?.ContainsAlias(KeyAlias) == true)
            keyStore.DeleteEntry(KeyAlias);
    }

    private sealed class AuthenticationCallback : BiometricPrompt.AuthenticationCallback
    {
        private readonly TaskCompletionSource<bool> _tcs;
        private readonly byte[] _challenge;

        public AuthenticationCallback(TaskCompletionSource<bool> tcs, byte[] challenge)
        {
            _tcs = tcs;
            _challenge = challenge;
        }

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result)
        {
            byte[]? proof = null;
            try
            {
                proof = result?.CryptoObject?.Cipher?.DoFinal(_challenge);
                _tcs.TrySetResult(proof is { Length: > 0 });
            }
            catch (Java.Lang.Exception)
            {
                _tcs.TrySetResult(false);
            }
            finally
            {
                if (proof is not null)
                    CryptographicOperations.ZeroMemory(proof);
            }
        }

        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString)
            => _tcs.TrySetResult(false);

        public override void OnAuthenticationFailed()
        {
        }
    }

    private sealed class NegativeButtonListener : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        private readonly TaskCompletionSource<bool> _tcs;

        public NegativeButtonListener(TaskCompletionSource<bool> tcs)
        {
            _tcs = tcs;
        }

        public void OnClick(IDialogInterface? dialog, int which)
            => _tcs.TrySetResult(false);
    }
}
