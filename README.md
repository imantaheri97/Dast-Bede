# Dast Bede | دست بده

Move photos, videos and files between Windows and an iPhone on the same home network. Windows runs a small local server and the iPhone uses Safari. No account, cable, cloud storage or iPhone app is needed.

**[راهنمای فارسی](README.fa.md)** · [English build](dist/DastBede-1.1-EN.zip) · [نسخهٔ فارسی](dist/DastBede-1.1-FA.zip) · [Checksums](dist/SHA256SUMS.txt)

**1.1 beta** targets Windows 10/11. Windows 11 and desktop WebKit were tested. Real iPhone Safari and Windows 10 still need verification. The executables are unsigned.

**Unencrypted HTTP. Use only on a trusted home network.** Anyone able to intercept traffic could read or change files. Never share your QR, connection link or code.

## Connect in three steps

1. Extract one ZIP on Windows and run the EXE. Choose the local adapter and click **Start connection**. Connect the phone to the same router. Ethernet on the PC works too.
2. Scan the QR with iPhone Camera and open Safari within three minutes.
3. Compare both six-digit codes. Click **Confirm connection** only if they match.

## Transfer

- **To Windows** — tap **Photos or files**, select items and tap **Send**. Windows defaults to Downloads/Dast Bede in English or Downloads/دست بده in Persian. Change the folder before sending. Existing files are preserved.
- **To iPhone** — click **Choose files** on Windows. Tap **Download** for each file in Safari. Check Downloads in Files or your configured Safari destination. Downloads do not automatically enter Photos.
- Keep Safari open and the screen awake. The app saves the bytes the browser supplies. Photos may export a converted version. Choose a known original in Files for byte comparisons.
- Click **Disconnect** to revoke access and discard partial uploads. Completed files stay on disk.

## Troubleshooting

For temporary Wi-Fi loss, reconnect to the same network and keep the same tab open. Uploads retry from the last completed 16 MiB block. Tap Resume if needed. Download resumption depends on Safari. If the tab or access was lost, click **New code** and pair again. Check guest isolation and private-network firewall permissions if the link is unreachable.

One paired browser, one transfer per direction, 500 incoming items per session and a 30-minute idle timeout. No app-defined file size cap. Check storage, browser limits and destination filesystem. Use NTFS or exFAT for files of 4 GiB or more.

## Build from source

Run in PowerShell on 64-bit Windows with the .NET Framework 4.x compiler and WPF installed.

```powershell
.\build.ps1
.\build.ps1 -English
```

Outputs are release/DastBede.exe and release/DastBede-EN.exe. Shared assets live in src. English code and UI are in src-en. See [test notes](TESTS.md), [third-party notices](release/NOTICE.txt) and [font license](release/OFL.txt).

## Screenshots

![Windows Persian edition](desktop.png)
![Mobile WebKit test](mobile.png)

## License

Dast Bede is available under the [MIT License](LICENSE). See the separate licenses for [QRCoder](release/NOTICE.txt) and [Vazirmatn](release/OFL.txt).
