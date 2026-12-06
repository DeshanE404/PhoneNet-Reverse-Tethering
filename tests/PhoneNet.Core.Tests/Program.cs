using System.Net.Sockets;
using System.Text;
using PhoneNet.Core.Android;
using PhoneNet.Core.Networking;

await Socks5Tests.RunAsync();
await AdbForwardingTests.RunAsync();

var root = Path.Combine(Path.GetTempPath(), "PhoneNetResolverCheck", Guid.NewGuid().ToString("N"));
var bundledDirectory = Path.Combine(root, "portable build with spaces", "platform-tools");
var overrideDirectory = Path.Combine(root, "override");
var pathDirectory = Path.Combine(root, "path");
Directory.CreateDirectory(bundledDirectory);
Directory.CreateDirectory(overrideDirectory);
Directory.CreateDirectory(pathDirectory);
var bundled = Path.Combine(bundledDirectory, "adb.exe");
var overridePath = Path.Combine(overrideDirectory, "adb.exe");
var pathAdb = Path.Combine(pathDirectory, "adb.exe");
File.WriteAllText(bundled, string.Empty);
File.WriteAllText(overridePath, string.Empty);
File.WriteAllText(pathAdb, string.Empty);

try
{
    var selectedBundled = AdbPathResolver.Resolve(applicationDirectory: Path.GetDirectoryName(Path.GetDirectoryName(bundled))!, environmentOverride: null, pathEnvironment: pathDirectory);
    Assert(selectedBundled.IsBundled && selectedBundled.Path == Path.GetFullPath(bundled), "bundled executable-relative path");

    var selectedOverride = AdbPathResolver.Resolve(applicationDirectory: root, environmentOverride: overridePath, pathEnvironment: pathDirectory);
    Assert(!selectedOverride.IsBundled && selectedOverride.Path == Path.GetFullPath(overridePath), "environment override path");

    var previousOverride = Environment.GetEnvironmentVariable("PHONENET_ADB_PATH");
    Environment.SetEnvironmentVariable("PHONENET_ADB_PATH", overridePath);
    try
    {
        var selectedEnvironmentVariable = AdbPathResolver.Resolve(applicationDirectory: root, pathEnvironment: pathDirectory);
        Assert(selectedEnvironmentVariable.Path == Path.GetFullPath(overridePath), "PHONENET_ADB_PATH");
    }
    finally
    {
        Environment.SetEnvironmentVariable("PHONENET_ADB_PATH", previousOverride);
    }

    var selectedPath = AdbPathResolver.Resolve(applicationDirectory: root, environmentOverride: null, pathEnvironment: pathDirectory);
    Assert(selectedPath.Path == Path.GetFullPath(pathAdb), "PATH fallback");

    var missing = AdbPathResolver.Resolve(applicationDirectory: root, environmentOverride: Path.Combine(root, "missing.exe"), pathEnvironment: string.Empty);
    Assert(!missing.IsAvailable && missing.Message.Contains("does not exist", StringComparison.Ordinal), "missing executable message");

    var bundledAdb = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "publish", "windows-x64", "platform-tools", "adb.exe"));
    if (File.Exists(bundledAdb))
    {
        var noDevice = await new AndroidDeviceDetector(bundledAdb).DetectDevicesAsync();
        Assert(noDevice.State == AndroidReadinessState.NoDevice, "no-device readiness state");
    }

    await using var server = new TcpCommunicationServer();
    await server.StartAsync();
    using var client = new TcpClient();
    await client.ConnectAsync("127.0.0.1", 27183);
    using var stream = client.GetStream();
    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
    using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
    await writer.WriteLineAsync("PING");
    Assert(await reader.ReadLineAsync() == "PONG", "PING protocol");
    await writer.WriteLineAsync("HELLO");
    Assert(await reader.ReadLineAsync() == "PHONENET_READY", "HELLO protocol");
    await server.StopAsync();
    Console.WriteLine("ADB path, no-device, and TCP protocol checks passed.");
}
finally
{
    Directory.Delete(root, recursive: true);
}

static void Assert(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException($"Failed: {name}");
}
