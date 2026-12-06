namespace PhoneNet.Core.Android;

public sealed record AdbPathResolution(bool IsAvailable, string? Path, bool IsBundled, string Message);

public static class AdbPathResolver
{
    public static AdbPathResolution Resolve(
        string? configuredPath = null,
        string? applicationDirectory = null,
        string? environmentOverride = null,
        string? pathEnvironment = null)
    {
        var baseDirectory = applicationDirectory ?? AppContext.BaseDirectory;
        var bundledPath = Path.Combine(baseDirectory, "platform-tools", "adb.exe");
        if (File.Exists(bundledPath))
        {
            return new(true, Path.GetFullPath(bundledPath), true, "Bundled ADB selected.");
        }

        foreach (var candidate in new[]
        {
            configuredPath,
            environmentOverride ?? Environment.GetEnvironmentVariable("PHONENET_ADB_PATH")
        })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(candidate.Trim().Trim('"'));
            }
            catch (ArgumentException)
            {
                return new(false, null, false, "Configured ADB path is invalid.");
            }

            if (File.Exists(fullPath))
            {
                return new(true, fullPath, false, "Configured ADB selected.");
            }

            return new(false, null, false, $"ADB path does not exist: {fullPath}");
        }

        var path = pathEnvironment ?? Environment.GetEnvironmentVariable("PATH");
        foreach (var directory in path?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [])
        {
            var candidate = Path.Combine(directory.Trim().Trim('"'), "adb.exe");
            if (File.Exists(candidate))
            {
                return new(true, Path.GetFullPath(candidate), false, "ADB found on PATH.");
            }
        }

        return new(false, null, false,
            "ADB was not found. PhoneNet checked its bundled platform-tools folder, PHONENET_ADB_PATH, and Windows PATH.");
    }
}

internal static class AndroidReadinessMessages
{
    public const string AdbMissing = "ADB executable is missing. PhoneNet expected platform-tools\\adb.exe beside the application. Reinstall or extract the official Android SDK Platform-Tools into that folder. Development override: set PHONENET_ADB_PATH.";
    public const string AdbServerFailed = "ADB server could not be started. Close other ADB tools, reconnect the phone, and run device detection again. If this continues, restart Windows and check that security software is not blocking adb.exe.";
    public const string NoDevice = "No Android device detected. Check the USB data cable, try another USB port, unlock the phone, enable USB debugging, and select File Transfer mode if appropriate. Check Windows Device Manager. A manufacturer-specific USB driver might be required, but a missing device does not always mean a driver is missing.";
    public const string Unauthorized = "Android device detected but unauthorized. Unlock the phone, enable USB debugging, and accept the USB debugging authorization prompt on the phone. Then run detection again.";
    public const string Offline = "Android device detected but offline. Reconnect the USB data cable, unlock the phone, confirm USB debugging, and run detection again.";
    public const string Ready = "Android device is ready.";
    public const string UsbProblem = "ADB could not communicate with the phone. Check the USB data cable, try another USB port, select File Transfer mode if appropriate, and check Windows Device Manager. A manufacturer-specific USB driver or a USB connection problem is possible. PhoneNet does not install drivers automatically.";
}

public enum AndroidReadinessState
{
    AdbMissing,
    AdbServerFailed,
    NoDevice,
    Unauthorized,
    Offline,
    Ready,
    PossibleUsbProblem
}
