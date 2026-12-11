# Belal

**Against Censorship.**

Belal is a free, open-source Windows control center for GoodbyeDPI.

Belal is **not a VPN**. It does not encrypt your traffic, hide your IP address, or provide anonymity.

## Features

- Simple Connect and Disconnect controls.
- Multiple connection modes.
- Built-in GoodbyeDPI engine.
- Runtime integrity verification using SHA-256.
- No accounts, telemetry, analytics, tracking, or advertisements.

## Requirements

- Windows 10 or Windows 11 (64-bit).
- .NET 10 SDK for building from source.
- Administrator privileges to run the connection engine.

## Build from Source

1. Clone the repository.
2. Open PowerShell in the project directory.
3. Download and verify the required runtime:

   ```powershell
   powershell -ExecutionPolicy Bypass -File ".\scripts\Download-Runtime.ps1"
   ```

4. Build Belal:

   ```powershell
   dotnet build .\Belal.slnx -c Release
   ```

5. Run Belal:

   ```powershell
   dotnet run --project .\Belal.App
   ```

The runtime download script retrieves the official GoodbyeDPI release and verifies the SHA-256 hashes before installing the required binaries.

## Privacy

Belal collects no personal data. No telemetry, analytics, tracking, accounts, or ads. Belal is open source, and its code is publicly available for anyone to inspect. Your settings stay on your device.

## Third-Party Components

Belal uses:

- [GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI) — Apache License 2.0.
- [WinDivert](https://github.com/basil00/WinDivert) — LGPL v3 or GPL v2.

Their respective license notices are included in the runtime licenses directory.

## License

Belal is licensed under the MIT License. See [LICENSE](LICENSE).