using System.Net.Sockets;
using PhoneNet.Core.Android;
using PhoneNet.Core.Networking;

await ShowFirstRunSetupAsync();

while (true)
{
    Console.Clear();
    Console.WriteLine("=================================");
    Console.WriteLine("          PHONENET v0.1");
    Console.WriteLine("=================================");
    Console.WriteLine();
    Console.WriteLine("1. Detect Ethernet adapters");
    Console.WriteLine("2. Test Internet Connectivity");
    Console.WriteLine("3. Detect Android Devices");
    Console.WriteLine("4. Manage ADB Port Forwarding");
    Console.WriteLine("5. Start SOCKS5 Proxy (127.0.0.1:27184)");
    Console.WriteLine("6. Start SOCKS5 Proxy with Android reverse forwarding");
    Console.WriteLine("7. Exit");
    Console.WriteLine();
    Console.Write("Select an option: ");

    switch (Console.ReadLine())
    {
        case "1":
            DisplayEthernetAdapters();
            break;
        case "2":
            await TestInternetConnectivityAsync();
            break;
        case "3":
            await DetectAndroidDevicesAsync();
            break;
        case "4":
            await ManagePortForwardingAsync();
            break;
        case "5":
            await RunSocks5ProxyAsync();
            break;
        case "6":
            await RunSocks5WithAndroidAsync();
            break;
        case "7":
            return;
        default:
            Console.WriteLine("Invalid selection.");
            Pause();
            break;
    }
}

static void DisplayEthernetAdapters()
{
    Console.WriteLine();
    var adapters = EthernetDetector.GetEthernetAdapters();

    if (adapters.Count == 0)
    {
        Console.WriteLine("No Ethernet adapters found.");
        Pause();
        return;
    }

    foreach (var adapter in adapters)
    {
        Console.WriteLine($"Name: {adapter.Name}");
        Console.WriteLine($"Description: {adapter.Description}");
        Console.WriteLine($"Status: {adapter.OperationalStatus}");
        Console.WriteLine($"MAC address: {Display(adapter.MacAddress)}");
        Console.WriteLine($"IPv4 addresses: {DisplayList(adapter.IPv4Addresses)}");
        Console.WriteLine($"IPv4 gateways: {DisplayList(adapter.IPv4GatewayAddresses)}");
        Console.WriteLine($"IPv4 DNS servers: {DisplayList(adapter.IPv4DnsServerAddresses)}");
        Console.WriteLine();
    }

    Pause();
}

static async Task TestInternetConnectivityAsync()
{
    Console.Clear();
    Console.WriteLine("========== INTERNET CONNECTIVITY TEST ==========");
    Console.WriteLine();

    var adapters = EthernetDetector.GetEthernetAdapters();
    var activeAdapters = adapters
        .Where(adapter => adapter.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
        .ToArray();

    if (activeAdapters.Length == 0)
    {
        Console.WriteLine("Warning: No active Ethernet adapter is available.");
    }
    else
    {
        foreach (var adapter in activeAdapters)
        {
            Console.WriteLine($"Ethernet Adapter : {adapter.Name}");
            Console.WriteLine($"Adapter Status   : {adapter.OperationalStatus}");
            Console.WriteLine($"IPv4 Address     : {DisplayList(adapter.IPv4Addresses)}");
            Console.WriteLine($"Gateway          : {DisplayList(adapter.IPv4GatewayAddresses)}");
            Console.WriteLine();
        }
    }

    Console.WriteLine("Testing internet connectivity...");
    Console.WriteLine();

    var result = await InternetConnectivityChecker.CheckAsync();
    Console.WriteLine($"Internet Status  : {(result.IsConnected ? "CONNECTED" : "NOT CONNECTED")}");
    if (result.ResponseTime is { } responseTime)
    {
        Console.WriteLine($"Response Time    : {responseTime.TotalMilliseconds:0} ms");
    }

    Console.WriteLine();
    Console.WriteLine(result.Message);
    Pause();
}

static async Task DetectAndroidDevicesAsync()
{
    Console.Clear();
    Console.WriteLine("========== ANDROID DEVICE DETECTION ==========");
    Console.WriteLine();
    Console.WriteLine("Searching for Android devices...");
    Console.WriteLine();

    var result = await new AndroidDeviceDetector().DetectDevicesAsync();
    if (!result.IsAdbAvailable)
    {
        Console.WriteLine(result.Message);
        Pause();
        return;
    }

    Console.WriteLine($"Readiness state: {result.State}");
    Console.WriteLine(result.Message);
    Console.WriteLine();

    if (result.Devices.Count == 0)
    {
        Pause();
        return;
    }

    for (var index = 0; index < result.Devices.Count; index++)
    {
        var device = result.Devices[index];
        Console.WriteLine($"Device {index + 1}");
        Console.WriteLine();
        Console.WriteLine($"Device ID       : {device.SerialNumber}");
        Console.WriteLine($"Model           : {Display(device.Model)}");
        Console.WriteLine($"Product         : {Display(device.Product)}");
        Console.WriteLine($"Device Name     : {Display(device.Device)}");
        Console.WriteLine($"Transport ID    : {Display(device.TransportId)}");
        Console.WriteLine($"Device State    : {device.State}");
        Console.WriteLine($"Status          : {GetDeviceStatus(device.State)}");
        if (device.State == "unauthorized")
        {
            Console.WriteLine();
            Console.WriteLine("Unlock the phone, enable USB debugging, and accept the USB debugging authorization prompt.");
        }
        else if (device.State == "offline")
        {
            Console.WriteLine();
            Console.WriteLine("Reconnect the USB data cable, unlock the phone, and run detection again.");
        }
        Console.WriteLine();
    }

    Console.WriteLine("Android device detection completed.");
    Pause();
}

static async Task ManagePortForwardingAsync()
{
    Console.Clear();
    Console.WriteLine("========== ADB PORT FORWARDING ==========");
    Console.WriteLine();

    var detector = new AndroidDeviceDetector();
    var detection = await detector.DetectDevicesAsync();
    if (!detection.IsAdbAvailable)
    {
        Console.WriteLine(detection.Message);
        Pause();
        return;
    }

    var devices = detection.Devices.Where(device => device.State == "device").ToArray();
    if (devices.Length == 0)
    {
        Console.WriteLine("No authorized Android devices available.");
        Console.WriteLine("Unauthorized and offline devices cannot be selected.");
        Pause();
        return;
    }

    for (var index = 0; index < devices.Length; index++)
    {
        Console.WriteLine($"{index + 1}. {devices[index].SerialNumber} - {Display(devices[index].Model)}");
    }
    Console.Write("Select device: ");
    if (!int.TryParse(Console.ReadLine(), out var selection) || selection < 1 || selection > devices.Length)
    {
        Console.WriteLine("Invalid device selection.");
        Pause();
        return;
    }

    var selected = devices[selection - 1];
    var server = new TcpCommunicationServer();
    var forwarder = new AdbPortForwarder(detector.AdbPath);
    try
    {
        await server.StartAsync();
        var created = await forwarder.CreateReverseAsync(selected.SerialNumber);
        Console.WriteLine();
        Console.WriteLine($"Device: {selected.SerialNumber}");
        Console.WriteLine($"Server : 127.0.0.1:27183");
        Console.WriteLine($"Forward: {created.Message}");
        if (!created.Success) return;

        var rules = await forwarder.ListReverseAsync(selected.SerialNumber);
        Console.WriteLine("Configuration:");
        foreach (var rule in rules) Console.WriteLine($"  {rule}");
        Console.WriteLine();
        Console.Write("Press R to remove forwarding and stop server, or any key to stop: ");
        Console.ReadKey(intercept: true);
    }
    catch (SocketException exception)
    {
        Console.WriteLine($"TCP server could not start: {exception.Message}");
    }
    finally
    {
        await forwarder.RemoveReverseAsync(selected.SerialNumber);
        await server.StopAsync();
    }

    Console.WriteLine();
    Console.WriteLine("Forwarding removed and server stopped.");
    Pause();
}

static async Task RunSocks5ProxyAsync()
{
    Console.Clear();
    Console.WriteLine("========== SOCKS5 PROXY ==========");
    Console.WriteLine();

    await using var proxy = new Socks5ProxyServer();
    proxy.EventReported += report =>
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {report.Message}");
        if (report.Destination is not null) Console.WriteLine($"  Destination: {report.Destination}");
        if (report.BytesFromClient != 0 || report.BytesToClient != 0)
            Console.WriteLine($"  Bytes: client->destination {report.BytesFromClient}, destination->client {report.BytesToClient}");
    };

    try
    {
        await proxy.StartAsync();
        Console.WriteLine("Listening: 127.0.0.1:27184");
        Console.WriteLine("Future ADB reverse command: adb reverse tcp:27184 tcp:27184");
        Console.WriteLine("Press Enter to stop the proxy.");
        Console.ReadLine();
    }
    catch (SocketException exception)
    {
        Console.WriteLine($"SOCKS5 proxy could not start: {exception.Message}");
        Pause();
        return;
    }

    await proxy.StopAsync();
    Console.WriteLine("SOCKS5 proxy stopped gracefully.");
    Pause();
}

static async Task RunSocks5WithAndroidAsync()
{
    Console.Clear();
    Console.WriteLine("========== SOCKS5 + ANDROID REVERSE FORWARDING ==========");
    Console.WriteLine();

    var detector = new AndroidDeviceDetector();
    var detection = await detector.DetectDevicesAsync();
    if (!detection.IsAdbAvailable)
    {
        Console.WriteLine(detection.Message);
        Pause();
        return;
    }

    var devices = detection.Devices.Where(device => device.State == "device").ToArray();
    if (devices.Length == 0)
    {
        Console.WriteLine(detection.Message);
        Console.WriteLine("No authorized Android device is available. Unlock the phone and accept USB debugging authorization.");
        Pause();
        return;
    }

    for (var index = 0; index < devices.Length; index++)
    {
        Console.WriteLine($"{index + 1}. {devices[index].SerialNumber} - {Display(devices[index].Model)}");
    }
    Console.Write("Select device: ");
    if (!int.TryParse(Console.ReadLine(), out var selection) || selection < 1 || selection > devices.Length)
    {
        Console.WriteLine("Invalid device selection.");
        Pause();
        return;
    }

    var selected = devices[selection - 1];
    var forwarder = new AdbPortForwarder(detector.AdbPath);
    await using var proxy = new Socks5ProxyServer();
    proxy.EventReported += report =>
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {report.Message}");
        if (report.Destination is not null) Console.WriteLine($"  Destination: {report.Destination}");
        if (report.BytesFromClient != 0 || report.BytesToClient != 0)
            Console.WriteLine($"  Bytes: client->destination {report.BytesFromClient}, destination->client {report.BytesToClient}");
    };

    var serverStarted = false;
    var reverseAttempted = false;
    try
    {
        Console.WriteLine($"Selected Android device: {selected.SerialNumber} - {Display(selected.Model)}");
        await proxy.StartAsync();
        serverStarted = true;
        Console.WriteLine("SOCKS5 server started: 127.0.0.1:27184");

        reverseAttempted = true;
        var created = await forwarder.CreateSocks5ReverseAsync(selected.SerialNumber);
        if (!created.Success)
        {
            Console.WriteLine($"SOCKS5 ADB reverse forwarding failed: {created.Message}");
            return;
        }

        Console.WriteLine("ADB reverse forwarding created and verified: tcp:27184 -> tcp:27184");
        Console.WriteLine("Android proxy endpoint: 127.0.0.1:27184");
        Console.WriteLine("Existing tcp:27183 forwarding is not changed.");
        Console.WriteLine("Press Enter to remove only tcp:27184 and stop the SOCKS5 server.");
        Console.ReadLine();
    }
    catch (SocketException exception)
    {
        Console.WriteLine($"SOCKS5 server could not start: {exception.Message}");
    }
    finally
    {
        if (reverseAttempted)
        {
            var removed = await forwarder.RemoveReverseAsync(selected.SerialNumber, AdbPortForwarder.Socks5Port);
            Console.WriteLine(removed.Success
                ? "ADB reverse forwarding removed: tcp:27184. tcp:27183 was preserved."
                : $"ADB reverse forwarding cleanup failed: {removed.Message}");
        }

        if (serverStarted)
        {
            await proxy.StopAsync();
            Console.WriteLine("SOCKS5 server stopped gracefully.");
        }
    }

    Pause();
}

static async Task ShowFirstRunSetupAsync()
{
    var marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneNet", "setup-complete");
    if (File.Exists(marker))
    {
        return;
    }

    Console.Clear();
    Console.WriteLine("========== FIRST-RUN SETUP ==========");
    Console.WriteLine();
    Console.WriteLine("PhoneNet needs an Android phone connected by USB.");
    Console.WriteLine("1. Connect the phone with a USB data cable.");
    Console.WriteLine("2. Enable Developer Options if needed.");
    Console.WriteLine("3. Enable USB debugging.");
    Console.WriteLine("4. Unlock the phone.");
    Console.WriteLine("5. Accept the USB debugging authorization prompt.");
    Console.WriteLine("6. Check that Windows recognizes the phone.");
    Console.WriteLine("7. Run the device detection test.");
    Console.WriteLine();
    Console.WriteLine("If detection fails, try another data cable or USB port, select File Transfer mode, and check Windows Device Manager. A manufacturer-specific USB driver might be required. PhoneNet does not install drivers automatically.");

    while (true)
    {
        Console.WriteLine();
        Console.Write("Press Enter to test the phone, or C to continue without testing: ");
        if (Console.ReadLine()?.Trim().Equals("C", StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }

        var result = await new AndroidDeviceDetector().DetectDevicesAsync();
        Console.WriteLine();
        Console.WriteLine(result.Message);
        if (result.State == AndroidReadinessState.Ready)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                File.WriteAllText(marker, "setup-complete");
            }
            catch (IOException) { }
            Console.WriteLine("Setup complete. These instructions will not be shown again after a successful setup.");
            Pause();
            return;
        }

        Console.Write("Press R to retry, or C to continue: ");
        if (!(Console.ReadLine() ?? string.Empty).Trim().Equals("R", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
    }
}

static string GetDeviceStatus(string state) => state switch
{
    "device" => "READY",
    "unauthorized" => "ACTION REQUIRED",
    "offline" => "OFFLINE",
    _ => "UNKNOWN"
};

static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "None available" : value;

static string DisplayList(IReadOnlyList<string> values) => values.Count == 0 ? "None assigned" : string.Join(", ", values);

static void Pause()
{
    Console.WriteLine();
    Console.Write("Press Enter to continue...");
    Console.ReadLine();
}
