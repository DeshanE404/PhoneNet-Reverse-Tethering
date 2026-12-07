using System.Diagnostics;

namespace PhoneNet.Core.Android;

public sealed record AdbCommandResult(bool Started, int ExitCode, string Output, bool TimedOut, string Error)
{
    public static AdbCommandResult NotStarted(string error) => new(false, -1, string.Empty, false, error);
}

public interface IAdbCommandExecutor
{
    string AdbPath { get; }
    Task<AdbCommandResult> RunAsync(params string[] arguments);
}

internal sealed class AdbProcessRunner : IAdbCommandExecutor
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly AdbPathResolution adb;

    public AdbProcessRunner(string? configuredPath = null)
    {
        adb = AdbPathResolver.Resolve(configuredPath);
    }

    public bool IsAdbAvailable => adb.IsAvailable;
    public string AdbPath => adb.Path ?? string.Empty;
    public string ResolutionMessage => adb.Message;

    public async Task<AdbCommandResult> RunAsync(params string[] arguments)
    {
        if (!adb.IsAvailable)
        {
            return AdbCommandResult.NotStarted(adb.Message);
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = adb.Path!,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            foreach (var argument in arguments)
            {
                process.StartInfo.ArgumentList.Add(argument);
            }

            if (!process.Start())
            {
                return AdbCommandResult.NotStarted("ADB process could not be started.");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var cancellation = new CancellationTokenSource(Timeout);
            try
            {
                await process.WaitForExitAsync(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new AdbCommandResult(false, -1, string.Empty, true, "ADB command timed out.");
            }

            return new AdbCommandResult(true, process.ExitCode, await outputTask + await errorTask, false, string.Empty);
        }
        catch (Exception)
        {
            return AdbCommandResult.NotStarted("ADB process could not be started.");
        }
    }
}
