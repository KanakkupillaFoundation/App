namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>
/// Platform abstraction for secure key-value storage.
/// Android stores authenticated envelopes whose wrapping key is held by Android Keystore.
/// Apple hosts use Keychain generic-password items with device-only data protection.
///
/// Used primarily to store the SQLCipher database encryption key.
/// Platform hardware protection varies by device and must not be assumed by callers.
/// </summary>
public interface ISecureStorageService : Innvt.Framework.Abstractions.Security.ISecureStorageService
{
}
