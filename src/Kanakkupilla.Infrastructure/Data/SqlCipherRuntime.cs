using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>The native SQLCipher linkage selected by the platform composition root.</summary>
public enum SqlCipherProviderMode
{
    Dynamic,
    StaticIos
}

/// <summary>
/// Owns the process-wide SQLite provider. Configure during composition, then initialize
/// on the database worker before constructing the first SQLite connection or options.
/// </summary>
public static class SqlCipherRuntime
{
    private const string DynamicLibraryName = "e_sqlcipher";
    private const string StaticLibraryName = "__Internal";

    // EF's supported SQLite baseline: https://learn.microsoft.com/en-us/ef/core/providers/sqlite/
    private const int MinimumSqliteVersion = 3_046_001;

    /// <summary>Inert receiver for the SAME process-retained dynamic SQLCipher image.</summary>
    /// <remarks>Receive before CaptureOnce. This creates no native owner or admission.</remarks>
    public static OriginalDarwinImageBorrow CreateOriginalDarwinImageBorrow() => new();

    // Root the receiver before any loader/provider effect, including a failed attempt.
    private static readonly NativeInitialization Native = new();
    private static readonly SqlCipherInitializationState State = new(Native.Initialize);

    /// <summary>Records the platform mode without loading a library or calling SQLite.</summary>
    public static void Configure(SqlCipherProviderMode mode) => State.Configure(mode);

    /// <summary>
    /// Initializes the configured provider once. Failure remains latched for this process;
    /// changing provider, unloading its native code, or falling back to SQLite is unsafe.
    /// </summary>
    public static void EnsureInitialized() => State.EnsureInitialized();

    internal static void RequireSupportedVersion(int version)
    {
        if (version < MinimumSqliteVersion)
            throw new InvalidOperationException("The selected SQLCipher engine requires SQLite 3.46.1 or newer.");
    }

    internal static void RequireEncryptionExports(SQLitePCL.IGetFunctionPointer resolver)
    {
        if (resolver.GetFunctionPointer("sqlite3_key") == IntPtr.Zero
            || resolver.GetFunctionPointer("sqlite3_rekey") == IntPtr.Zero)
            throw new EntryPointNotFoundException("The selected native library does not export SQLCipher key and rekey functions.");
    }

    private sealed class NativeInitialization
    {
        private IntPtr _libraryHandle;
        private NativeFunctionResolver? _resolver;
        private SQLitePCL.ISQLite3Provider? _provider;
        private SqlCipherProviderMode? _originalMode;
        private bool _initializationReturned;

        internal void ReceiveOriginalOperands(out IntPtr handle, out object? resolver, out object? provider)
        { handle = _libraryHandle; resolver = _resolver; provider = _provider; }

        internal void RequireOriginalDynamicOperands(IntPtr handle, object? resolver, object? provider)
        {
            if (!_initializationReturned || _originalMode != SqlCipherProviderMode.Dynamic
                || handle == IntPtr.Zero || handle != _libraryHandle || _resolver is null || _provider is null
                || !ReferenceEquals(resolver, _resolver) || !ReferenceEquals(provider, _provider))
                throw new InvalidOperationException("The same initialized dynamic SQLCipher receiver is unavailable.");
        }

        internal IntPtr ReadOriginalExport(IntPtr handle, object? resolver, object? provider, string name)
        {
            RequireOriginalDynamicOperands(handle, resolver, provider);
            return _resolver!.GetFunctionPointer(name);
        }

        internal void Initialize(SqlCipherProviderMode mode)
        {
            _originalMode = mode; // Retain actual selected mode before any loader/provider effect.
            var expectedLibrary = mode == SqlCipherProviderMode.Dynamic ? DynamicLibraryName : StaticLibraryName;
            if (mode == SqlCipherProviderMode.Dynamic)
            {
#if KANAKKUPILLA_GENERATE_COMPILED_MODEL
                // EF resolves provider assemblies from its package cache. Load only the
                // admitted host artifact copied beside this generation assembly.
                var libraryFile = OperatingSystem.IsMacOS() ? "libe_sqlcipher.dylib"
                    : OperatingSystem.IsLinux() ? "libe_sqlcipher.so"
                    : throw new PlatformNotSupportedException("Compiled-model generation requires a macOS or Linux host.");
                var assemblyDirectory = Path.GetDirectoryName(typeof(SqlCipherRuntime).Assembly.Location);
                if (string.IsNullOrEmpty(assemblyDirectory) || !Path.IsPathFullyQualified(assemblyDirectory))
                    throw new InvalidOperationException("Compiled-model generation requires an absolute assembly location.");
                _libraryHandle = NativeLibrary.Load(Path.Combine(assemblyDirectory, libraryFile));
#else
                // Use the selected provider assembly's native-asset resolution. Load only
                // the owned e_sqlcipher name; keep its handle even if later setup fails.
                _libraryHandle = NativeLibrary.Load(DynamicLibraryName,
                    typeof(SQLitePCL.SQLite3Provider_dynamic_cdecl).Assembly, searchPath: null);
#endif
                _resolver = new NativeFunctionResolver(_libraryHandle);
                RequireEncryptionExports(_resolver);
                SQLitePCL.SQLite3Provider_dynamic_cdecl.Setup(DynamicLibraryName, _resolver);
                _provider = new SQLitePCL.SQLite3Provider_dynamic_cdecl();
            }
            else
            {
                if (!OperatingSystem.IsIOS())
                    throw new PlatformNotSupportedException("The static SQLCipher provider is reserved for the iOS app.");
                _provider = new SQLitePCL.SQLite3Provider_internal();
            }

            // Admission binds this process-retained receiver exactly and fails on conflict.
            SQLitePCL.raw.InstallAndFreezeProvider(_provider);

            // The library check is additional validation, not the provider identity proof.
            if (!string.Equals(SQLitePCL.raw.GetNativeLibraryName(), expectedLibrary, StringComparison.Ordinal))
                throw new InvalidOperationException("Another SQLite provider already owns this process.");
            RequireSupportedVersion(SQLitePCL.raw.sqlite3_libversion_number());
            _initializationReturned = true;
        }
    }

    /// <summary>Read-only location correspondence over the original loaded image, not a native grant.</summary>
    /// <remarks>
    /// The existing NativeInitialization remains the sole process-retained loader/provider owner.
    /// This borrow never frees/unloads/replaces it. dladdr locates four actually resolved exports;
    /// it proves no file identity, VFS/SQL handle, signing, privacy, recovery or calling-context policy.
    /// The real original source must provide those separately and retain this receiver on failure.
    /// </remarks>
    public sealed class OriginalDarwinImageBorrow
    {
        private const int MaximumPathBytes = 4096;
        private static readonly string[] ExportNames =
            ["sqlite3_libversion_number", "sqlite3_open_v2", "sqlite3_key", "sqlite3_rekey"];
        private readonly object _gate = new();
        private readonly SymbolReceipt[] _capture = ExportNames.Select(n => new SymbolReceipt(n)).ToArray();
        private SymbolReceipt[]? _lastCheck;
        private IntPtr _handle;
        private object? _resolver, _provider;
        private Action? _nativeContext, _captureCurrent;
        private bool _captureClaimed, _captured, _checking;
        private ExceptionDispatchInfo? _first;
        private readonly List<Exception> _later = [];

        internal OriginalDarwinImageBorrow() { }

        /// <summary>Pure selected location, available only after the actual owned capture returned.</summary>
        public string ActualImagePath
        { get { RequireCaptured(); return _capture[0].Path!; } }
        public object OriginalImageDependencyOwner
        { get { RequireCaptured(); return this; } }

        public void CaptureOnce(Action requireOriginalNativeContext, Action verifyOriginalCaptureCurrent)
        {
            lock (_gate)
            {
                if (_captureClaimed)
                {
                    var failure = new InvalidOperationException("The original image capture is already claimed.");
                    RememberUnderGate(failure); throw failure;
                }
                _captureClaimed = true;
                _nativeContext = requireOriginalNativeContext;
                _captureCurrent = verifyOriginalCaptureCurrent;
            }
            try
            {
                ArgumentNullException.ThrowIfNull(requireOriginalNativeContext);
                ArgumentNullException.ThrowIfNull(verifyOriginalCaptureCurrent);
                CheckCaptureBoundary();
                if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Darwin image selection requires macOS.");
                State.RequireConfigured(SqlCipherProviderMode.Dynamic);
                CheckCaptureBoundary();
                State.EnsureInitialized(); // SAME existing latched receiver; never another Load or provider fallback.
                Native.ReceiveOriginalOperands(out _handle, out _resolver, out _provider);
                CheckCaptureBoundary();
                Native.RequireOriginalDynamicOperands(_handle, _resolver, _provider);
                foreach (var receipt in _capture) ReadSymbol(receipt, CheckCaptureBoundary);
                RequireSameImage(_capture);
                CheckCaptureBoundary();
                lock (_gate) { ThrowIfHeldUnderGate(); _captured = true; }
            }
            catch (Exception actual)
            {
                Remember(actual); // FIRST precedes even the pure partial-output observation.
                Native.ReceiveOriginalOperands(out _handle, out _resolver, out _provider);
                throw;
            }
        }

        /// <summary>Reobserves the SAME retained exports/image. Actual native policy remains the caller's duty.</summary>
        public void RequireOriginalImageSelection(Action verifyOriginalPhaseCurrent)
        {
            RequireCaptured();
            ArgumentNullException.ThrowIfNull(verifyOriginalPhaseCurrent);
            lock (_gate)
            {
                if (_checking)
                {
                    var failure = new InvalidOperationException("The original image check reentered.");
                    RememberUnderGate(failure); throw failure;
                }
                _checking = true;
            }
            try
            {
                _lastCheck = null; // No stale completed receipt array may stand in for this check.
                _lastCheck = ExportNames.Select(n => new SymbolReceipt(n)).ToArray();
                void CheckCurrentBoundary()
                {
                    ThrowIfHeld(); verifyOriginalPhaseCurrent(); ThrowIfHeld();
                    CheckNativeBoundary(); // Actual retained native-context callback may reenter.
                    verifyOriginalPhaseCurrent(); ThrowIfHeld();
                }
                var received = _lastCheck;
                foreach (var receipt in received) ReadSymbol(receipt, CheckCurrentBoundary);
                RequireSameImage(received);
                for (var i = 0; i < received.Length; i++)
                    if (received[i].Function != _capture[i].Function
                        || received[i].Info.ImageBase != _capture[i].Info.ImageBase
                        || !StringComparer.Ordinal.Equals(received[i].Path, _capture[i].Path))
                        throw new InvalidOperationException("The original loaded-image selection changed.");
                CheckCurrentBoundary();
            }
            catch (Exception actual) { Remember(actual); throw; }
            finally { lock (_gate) _checking = false; }
        }

        private void ReadSymbol(SymbolReceipt receipt, Action check)
        {
            check();
            receipt.ResolveEntered = true;
            receipt.Function = Native.ReadOriginalExport(_handle, _resolver, _provider, receipt.Name);
            receipt.ResolveReturned = true;
            check();
            if (receipt.Function == IntPtr.Zero) throw new EntryPointNotFoundException(receipt.Name);
            receipt.DladdrEntered = true;
            receipt.DladdrCode = Dladdr(receipt.Function, out receipt.Info);
            receipt.DladdrReturned = true;
            check();
            if (receipt.DladdrCode == 0 || receipt.Info.ImageBase == IntPtr.Zero || receipt.Info.FileName == IntPtr.Zero)
                throw new InvalidOperationException("The actual SQLCipher export image was not located.");
            receipt.Path = ReadBoundedPath(receipt.Info.FileName);
            check();
            if (!Path.IsPathFullyQualified(receipt.Path))
                throw new InvalidOperationException("The actual SQLCipher image location is not absolute.");
        }

        private static string ReadBoundedPath(IntPtr actualPath)
        {
            var bytes = new byte[MaximumPathBytes];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Marshal.ReadByte(actualPath, i);
                if (bytes[i] == 0)
                {
                    if (i == 0) throw new InvalidOperationException("The actual image location is empty.");
                    return new UTF8Encoding(false, true).GetString(bytes, 0, i);
                }
            }
            throw new InvalidOperationException("The actual image location exceeds the explicit copy bound.");
        }

        private static void RequireSameImage(SymbolReceipt[] receipts)
        {
            foreach (var r in receipts)
                if (!r.DladdrReturned || r.DladdrCode == 0 || r.Info.ImageBase != receipts[0].Info.ImageBase
                    || !StringComparer.Ordinal.Equals(r.Path, receipts[0].Path))
                    throw new InvalidOperationException("SQLCipher exports do not resolve to one actual image.");
            // A loader handle is not compared with the image's mach_header/base address.
        }
        private void RequireCaptured()
        { lock (_gate) { ThrowIfHeldUnderGate(); if (!_captured) throw new InvalidOperationException("The original image capture has not returned."); } }
        private void CheckCaptureBoundary()
        {
            ThrowIfHeld(); _captureCurrent!(); ThrowIfHeld();
            _nativeContext!(); ThrowIfHeld(); _captureCurrent!(); ThrowIfHeld();
        }
        private void CheckNativeBoundary()
        { ThrowIfHeld(); _nativeContext!(); ThrowIfHeld(); Native.RequireOriginalDynamicOperands(_handle, _resolver, _provider); }
        private void ThrowIfHeld() { lock (_gate) ThrowIfHeldUnderGate(); }
        private void ThrowIfHeldUnderGate() { _first?.Throw(); }
        private void Remember(Exception actual) { lock (_gate) RememberUnderGate(actual); }
        private void RememberUnderGate(Exception actual)
        {
            if (_first is null) _first = ExceptionDispatchInfo.Capture(actual);
            else if (!ReferenceEquals(_first.SourceException, actual) && !_later.Any(e => ReferenceEquals(e, actual))) _later.Add(actual);
        }
        private sealed class SymbolReceipt(string name)
        {
            internal readonly string Name = name;
            internal IntPtr Function;
            internal DlInfo Info;
            internal int DladdrCode;
            internal string? Path;
            internal bool ResolveEntered, ResolveReturned, DladdrEntered, DladdrReturned;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct DlInfo
        {
            internal IntPtr FileName, ImageBase, SymbolName, SymbolAddress;
        }
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dladdr", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Dladdr(IntPtr actualAddress, out DlInfo actualInfo);
    }

    private sealed class NativeFunctionResolver(IntPtr libraryHandle) : SQLitePCL.IGetFunctionPointer
    {
        public IntPtr GetFunctionPointer(string name)
            => NativeLibrary.TryGetExport(libraryHandle, name, out var address) ? address : IntPtr.Zero;
    }
}

/// <summary>
/// Serializes initialization independently of native loading so ownership and failure
/// behavior can be verified without changing the process-wide SQLite provider.
/// </summary>
internal sealed class SqlCipherInitializationState(Action<SqlCipherProviderMode> initialize)
{
    private readonly object _gate = new();
    private SqlCipherProviderMode? _mode;
    private bool _initializing;
    private bool _initialized;
    private ExceptionDispatchInfo? _failure;

    internal void Configure(SqlCipherProviderMode mode)
    {
        if (mode is not SqlCipherProviderMode.Dynamic and not SqlCipherProviderMode.StaticIos)
            throw new ArgumentOutOfRangeException(nameof(mode));

        lock (_gate)
        {
            if (_mode is { } configured && configured != mode)
                throw new InvalidOperationException("The SQLCipher provider mode cannot change within a process.");
            _mode = mode;
        }
    }

    internal void RequireConfigured(SqlCipherProviderMode expectedMode)
    {
        lock (_gate)
        {
            _failure?.Throw();
            if (_mode != expectedMode)
                throw new InvalidOperationException("The original configured SQLCipher mode differs.");
        }
    }

    internal void EnsureInitialized()
    {
        lock (_gate)
        {
            if (_mode is not { } mode)
                throw new InvalidOperationException("Configure the SQLCipher provider before using the database.");
            _failure?.Throw();
            if (_initialized)
                return;
            if (_initializing)
            {
                var failure = new InvalidOperationException("Recursive SQLCipher initialization is not supported.");
                _failure = ExceptionDispatchInfo.Capture(failure);
                throw failure;
            }

            _initializing = true;
            try
            {
                initialize(mode);
                // A loader callback may catch the recursive-entry exception. That
                // cannot clear the failure or turn partial initialization into success.
                _failure?.Throw();
                _initialized = true;
            }
            catch (Exception exception)
            {
                if (_failure is null)
                {
                    _failure = ExceptionDispatchInfo.Capture(exception);
                    throw;
                }
                _failure.Throw();
            }
            finally
            {
                _initializing = false;
            }
        }
    }
}
