PhoneNet Portable Edition

Windows x64 portable distribution

PhoneNet uses the official Android SDK Platform-Tools executable beside PhoneNet.CLI.exe. Normal users do not need Android Studio, an Android SDK installation, PATH changes, or PHONENET_ADB_PATH.

Required bundled files

platform-tools\adb.exe
platform-tools\AdbWinApi.dll
platform-tools\AdbWinUsbApi.dll
platform-tools\NOTICE.txt

Prepare official Platform-Tools

1. Open the official Android SDK Platform-Tools page:
   https://developer.android.com/tools/releases/platform-tools
2. Download the Windows Platform-Tools ZIP from that page. The official stable archive URL is https://dl.google.com/android/repository/platform-tools-latest-windows.zip. Do not use a third-party mirror or an unverified executable.
3. Verify the download came from dl.google.com, then extract the ZIP into a temporary folder.
4. Copy adb.exe, AdbWinApi.dll, AdbWinUsbApi.dll, and NOTICE.txt into:
   src\PhoneNet.CLI\platform-tools\
5. Keep NOTICE.txt with the binaries. Do not remove or alter notices supplied by Google or other component copyright holders.
6. Confirm files came from the official archive before publishing.

Platform-Tools binaries are kept as separate files under src\PhoneNet.CLI\platform-tools so publishing can validate and copy them. Replace them only with files extracted from an official Google release; PhoneNet does not download executables at runtime.

Build

From repository root:

dotnet build .\PhoneNet.slnx -c Release

Publish portable Windows x64:

dotnet publish .\src\PhoneNet.CLI\PhoneNet.CLI.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish\windows-x64

The publish target stops if required Platform-Tools files are missing. This prevents an incomplete distribution.

ADB path resolution

1. platform-tools\adb.exe beside the running executable
2. Explicit constructor path or PHONENET_ADB_PATH, for development and troubleshooting compatibility
3. adb.exe in Windows PATH

The bundled ADB is preferred when present. Overrides remain useful when testing a different ADB build in a folder without bundled tools.

Paths resolve from the executable directory, not the current working directory. Every ADB command in PhoneNet uses the same resolved path.

Device and driver limits

PhoneNet checks ADB, the ADB server, Android device state, and USB communication. It does not install USB drivers, modify Windows drivers, request administrator rights, or claim that every missing device is a driver problem. A manufacturer USB driver can be one possible cause when Windows or ADB cannot see a phone.

Protocol

PhoneNet keeps the Windows communication server at 127.0.0.1:27183, ADB reverse forwarding at tcp:27183, PING -> PONG, and HELLO -> PHONENET_READY.

SOCKS5 proxy

Select `5. Start SOCKS5 Proxy (127.0.0.1:27184)` in the console menu. The proxy accepts SOCKS5 no-authentication CONNECT requests for IPv4, domain names, and IPv6, then forwards TCP data through the Windows network connection. It does not support BIND or UDP ASSOCIATE.

The proxy listens only on 127.0.0.1. Future Android reverse forwarding will use:

adb reverse tcp:27184 tcp:27184

Phase 8.1 does not modify the Android application or create the ADB reverse rule automatically.

Phase 8.2 workflow

Select `6. Start SOCKS5 Proxy with Android reverse forwarding`. PhoneNet detects authorized devices, lets you select one, starts `127.0.0.1:27184`, creates and verifies `tcp:27184 -> tcp:27184`, then displays Android endpoint `127.0.0.1:27184`. Cleanup removes only `tcp:27184`; existing `tcp:27183` remains untouched. If ADB creation fails, PhoneNet stops the SOCKS5 server and reports the ADB error.

License and attribution

Platform-Tools remain subject to Google Android SDK terms and included third-party notices. Review and distribute NOTICE.txt and applicable official license terms with each distribution:
https://developer.android.com/studio/terms
