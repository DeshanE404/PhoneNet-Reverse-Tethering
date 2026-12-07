using PhoneNet.Core.Android;

internal static class AdbForwardingTests
{
    public static async Task RunAsync()
    {
        var adb = new FakeAdbExecutor
        {
            Rules = ["serial tcp:27183 tcp:27183", "serial tcp:27184 tcp:27184"]
        };
        var forwarder = new AdbPortForwarder(adb);

        var created = await forwarder.CreateSocks5ReverseAsync("serial");
        Assert(created.Success, "27184 reverse creation");
        Assert(await forwarder.ExistsAsync("serial", 27183, 27183), "27183 preserved after 27184 creation");
        Assert(await forwarder.ExistsAsync("serial", 27184, 27184), "27184 verification");
        Assert(adb.Commands.Any(command => command.SequenceEqual(["-s", "serial", "reverse", "tcp:27184", "tcp:27184"])), "27184 create command");

        var removed = await forwarder.RemoveReverseAsync("serial", AdbPortForwarder.Socks5Port);
        Assert(removed.Success, "27184 reverse removal");
        Assert(adb.Commands.Any(command => command.SequenceEqual(["-s", "serial", "reverse", "--remove", "tcp:27184"])), "27184 remove command");
        Assert(!adb.Commands.Any(command => command.Contains("--remove") && command.Contains("tcp:27183")), "27183 remove command not issued");
        Assert(adb.Rules.Any(rule => rule.Contains("tcp:27183", StringComparison.OrdinalIgnoreCase)), "27183 rule preserved after 27184 removal");
        Assert(!adb.Rules.Any(rule => rule.Contains("tcp:27184", StringComparison.OrdinalIgnoreCase)), "27184 rule removed");

        var failed = new AdbPortForwarder(new FakeAdbExecutor { ExitCode = 1, Output = "unauthorized" });
        var failure = await failed.CreateSocks5ReverseAsync("unauthorized");
        Assert(!failure.Success && failure.Message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase), "ADB failure reported");
        Console.WriteLine("ADB reverse coexistence, selective cleanup, and failure checks passed.");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"ADB forwarding test failed: {name}");
    }

    private sealed class FakeAdbExecutor : IAdbCommandExecutor
    {
        public string AdbPath => "fake-adb.exe";
        public int ExitCode { get; init; }
        public string Output { get; init; } = string.Empty;
        public IReadOnlyList<string> Rules { get; set; } = [];
        public List<string[]> Commands { get; } = [];

        public Task<AdbCommandResult> RunAsync(params string[] arguments)
        {
            Commands.Add(arguments);
            if (arguments.Contains("--list"))
            {
                return Task.FromResult(new AdbCommandResult(true, ExitCode, string.Join(Environment.NewLine, Rules), false, string.Empty));
            }

            if (arguments.Contains("--remove"))
            {
                var port = arguments.Last();
                Rules = Rules.Where(rule => !rule.Contains(port, StringComparison.OrdinalIgnoreCase)).ToArray();
            }

            return Task.FromResult(new AdbCommandResult(true, ExitCode, Output, false, string.Empty));
        }
    }
}
