using System.Text.RegularExpressions;

namespace PhoneNet.Core.Android;

public sealed record AndroidDeviceInfo(
    string SerialNumber,
    string State,
    string? Product,
    string? Model,
    string? Device,
    string? TransportId);

public sealed record AndroidDetectionResult(
    AndroidReadinessState State,
    bool IsAdbAvailable,
    IReadOnlyList<AndroidDeviceInfo> Devices,
    string Message);

public sealed class AndroidDeviceDetector
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(10);
    private readonly AdbProcessRunner adb;

    public AndroidDeviceDetector(string? adbPath = null)
    {
        adb = new AdbProcessRunner(adbPath);
    }

    public string AdbPath => adb.AdbPath;

    public async Task<bool> IsAdbAvailableAsync()
    {
        var result = await adb.RunAsync("version");
        return result.Started && result.ExitCode == 0;
    }

    public async Task<AndroidDetectionResult> DetectDevicesAsync()
    {
        var adbCheck = await adb.RunAsync("version");
        if (!adbCheck.Started)
        {
            return new(AndroidReadinessState.AdbMissing, false, [], AndroidReadinessMessages.AdbMissing);
        }

        if (adbCheck.ExitCode != 0)
        {
            return new(AndroidReadinessState.AdbServerFailed, false, [], AndroidReadinessMessages.AdbServerFailed);
        }

        var server = await adb.RunAsync("start-server");
        if (!server.Started || server.ExitCode != 0)
        {
            return new(AndroidReadinessState.AdbServerFailed, true, [], AndroidReadinessMessages.AdbServerFailed);
        }

        var devices = await adb.RunAsync("devices", "-l");
        if (!devices.Started || devices.TimedOut || devices.ExitCode != 0)
        {
            return new(AndroidReadinessState.PossibleUsbProblem, true, [], AndroidReadinessMessages.UsbProblem);
        }

        var parsedDevices = ParseDevices(devices.Output);
        if (parsedDevices.Count == 0)
        {
            return new(AndroidReadinessState.NoDevice, true, [], AndroidReadinessMessages.NoDevice);
        }

        if (parsedDevices.Any(device => device.State == "unauthorized"))
        {
            return new(AndroidReadinessState.Unauthorized, true, parsedDevices, AndroidReadinessMessages.Unauthorized);
        }

        if (parsedDevices.Any(device => device.State == "offline"))
        {
            return new(AndroidReadinessState.Offline, true, parsedDevices, AndroidReadinessMessages.Offline);
        }

        if (parsedDevices.Any(device => device.State == "device"))
        {
            return new(AndroidReadinessState.Ready, true, parsedDevices, AndroidReadinessMessages.Ready);
        }

        return new(AndroidReadinessState.PossibleUsbProblem, true, parsedDevices, AndroidReadinessMessages.UsbProblem);
    }

    private static IReadOnlyList<AndroidDeviceInfo> ParseDevices(string output)
    {
        return output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(ParseDevice)
            .Where(device => device is not null)
            .Cast<AndroidDeviceInfo>()
            .ToArray();
    }

    private static AndroidDeviceInfo? ParseDevice(string line)
    {
        var fields = Regex.Split(line.Trim(), "\\s+");
        if (fields.Length < 2 || fields[1] is not ("device" or "unauthorized" or "offline"))
        {
            return null;
        }

        var attributes = fields.Skip(2)
            .Select(field => field.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

        attributes.TryGetValue("product", out var product);
        attributes.TryGetValue("model", out var model);
        attributes.TryGetValue("device", out var device);
        attributes.TryGetValue("transport_id", out var transportId);
        return new AndroidDeviceInfo(fields[0], fields[1], product, model, device, transportId);
    }

}
