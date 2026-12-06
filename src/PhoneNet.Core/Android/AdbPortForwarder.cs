namespace PhoneNet.Core.Android;

public sealed record AdbReverseRule(string SerialNumber, int RemotePort, int LocalPort);

public sealed record AdbOperationResult(bool Success, string Message);

public sealed class AdbPortForwarder
{
    public const int CommunicationPort = 27183;
    public const int Socks5Port = 27184;
    private readonly IAdbCommandExecutor adb;

    public AdbPortForwarder(string? adbPath = null)
        : this(new AdbProcessRunner(adbPath))
    {
    }

    public AdbPortForwarder(IAdbCommandExecutor adb)
    {
        this.adb = adb;
    }

    public string AdbPath => adb.AdbPath;

    public async Task<AdbOperationResult> CreateReverseAsync(string serial, int remotePort = 27183, int localPort = 27183)
    {
        var result = await adb.RunAsync("-s", serial, "reverse", $"tcp:{remotePort}", $"tcp:{localPort}");
        return Result(result, "Reverse forwarding created.");
    }

    public async Task<IReadOnlyList<string>> ListReverseAsync(string serial)
    {
        var result = await adb.RunAsync("-s", serial, "reverse", "--list");
        return result.Started && result.ExitCode == 0
            ? result.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            : [];
    }

    public async Task<bool> ExistsAsync(string serial, int remotePort = CommunicationPort, int localPort = CommunicationPort)
    {
        var rules = await ListReverseAsync(serial);
        return rules.Any(rule => IsRule(rule, remotePort, localPort));
    }

    public async Task<AdbOperationResult> CreateSocks5ReverseAsync(string serial) =>
        await CreateReverseAndVerifyAsync(serial, Socks5Port, Socks5Port);

    public async Task<AdbOperationResult> CreateReverseAndVerifyAsync(string serial, int remotePort, int localPort)
    {
        var created = await CreateReverseAsync(serial, remotePort, localPort);
        if (!created.Success)
        {
            return created;
        }

        return await ExistsAsync(serial, remotePort, localPort)
            ? created
            : new(false, $"ADB reverse forwarding was not listed after creation: tcp:{remotePort} -> tcp:{localPort}.");
    }

    private static bool IsRule(string rule, int remotePort, int localPort)
    {
        var fields = rule.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return fields.Any(field => field.Equals($"tcp:{remotePort}", StringComparison.OrdinalIgnoreCase))
            && fields.Any(field => field.Equals($"tcp:{localPort}", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<AdbOperationResult> RemoveReverseAsync(string serial, int remotePort = CommunicationPort)
    {
        var result = await adb.RunAsync("-s", serial, "reverse", "--remove", $"tcp:{remotePort}");
        return Result(result, "Reverse forwarding removed.");
    }

    private static AdbOperationResult Result(AdbCommandResult result, string successMessage) =>
        result.TimedOut
            ? new(false, "ADB command timed out.")
            : !result.Started
                ? new(false, "ADB could not be started.")
                : result.ExitCode == 0
                    ? new(true, successMessage)
                    : new(false, string.IsNullOrWhiteSpace(result.Output) ? "ADB reverse forwarding command failed." : result.Output.Trim());
}

