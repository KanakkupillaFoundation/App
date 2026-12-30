using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>Maps the application's canonical database path to its lifetime ownership sentinel.</summary>
/// <remarks>Acquire before recovery, secure-storage access, key creation or DB configuration.</remarks>
public static class DatabaseProfileLease
{
    public static IProcessProfileLease Acquire(
        IProtectedDatabaseProfileAdmission originalAdmission, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(originalAdmission);
        return Acquire(new ProcessProfileLeaseProvider(originalAdmission), databasePath);
    }

    /// <summary>
    /// Acquires a profile ownership lease strictly through the Framework owner's explicit C04
    /// <see cref="IProfileLeaseAdmissionBinding"/>.
    /// </summary>
    /// <remarks>
    /// Genuine regular-file inode and trusted-root ancestor admission for the ownership sentinel
    /// and database/WAL/SHM entries comes strictly from the Framework owner's C04
    /// <see cref="IProtectedDatabaseProfileAdmission"/> / <see cref="IProfileLeaseAdmissionBinding"/>,
    /// and never from managed device-attribute flags, timestamps, or path equality.
    /// </remarks>
    public static IProcessProfileLease Acquire(
        IProfileLeaseAdmissionBinding originalBinding, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(originalBinding);
        return Acquire(new ProcessProfileLeaseProvider(originalBinding), databasePath);
    }

    public static IProcessProfileLease Acquire(IProcessProfileLeaseProvider provider, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (!Path.IsPathFullyQualified(databasePath))
            throw new ArgumentException("An absolute database path is required.", nameof(databasePath));
        databasePath = Path.GetFullPath(databasePath);
        RequireOrdinaryDatabaseEntries(databasePath);
        return provider.Acquire(databasePath + ".profile.lock");
    }

    private static void RequireOrdinaryDatabaseEntries(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            try
            {
                // LinkTarget also refuses a dangling alias without following its data.
                if (new FileInfo(path).LinkTarget is not null)
                    throw new ProcessProfileLeaseUnavailableException(
                        ProcessProfileLeaseUnavailableReason.AccessFailure);
                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new ProcessProfileLeaseUnavailableException(
                        ProcessProfileLeaseUnavailableReason.AccessFailure);
            }
            catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
            {
                // An absent database/sidecar is a valid startup state; no content is read.
            }
            catch (Exception failure) when (
                (failure is IOException or UnauthorizedAccessException) &&
                failure is not ProcessProfileLeaseUnavailableException)
            {
                throw new ProcessProfileLeaseUnavailableException(
                    ProcessProfileLeaseUnavailableReason.AccessFailure, failure);
            }
        }
    }
}
