# 🛠️ Djn

**[العربية](README.ar.md)** | English

**Djn** — an all-in-one, bilingual (Arabic / English) Windows
toolbox with **163 tools** and a library of **357 real, verified programs
and games** you can install in one click. Cleanup, performance & gaming,
files & backup, network, security & privacy, system & drivers, software,
smart maintenance, utilities and favorites. No ads, no telemetry, no
bundled junk.

![icon](docs/icon.png)

## ⬇️ Download

Grab the latest release, extract the ZIP, and run `Djn.exe`:

**[Download the latest Djn release](https://github.com/Ziad-Dev187/djn-windows-toolbox/releases/latest)**

The app is self-contained (no .NET install needed) and **updates itself**:
it checks GitHub on startup and can download and install new versions
with one click.

## Highlights

- 📚 **357-app library, categorized** — browsers, games & emulators,
  development, media & design, security, communication, office, cloud,
  AI tools, downloads, finance, 3D & science and utilities. Every package
  was verified against the official winget repository; installs retry
  with fallback arguments and direct official downloads when winget is
  missing or outdated.
- 👑 **One-click full maintenance** — scan, preview reclaimable space,
  confirm, then clean temp files, browser caches, error reports, shader
  cache, Recycle Bin and DNS in one run.
- 📊 **Live dashboard** — CPU / RAM / disk gauges, device health score,
  and on laptops a **battery gauge with real health** (full-charge vs
  designed capacity). Hidden completely on desktops.
- 🔎 **Global tool search + ⭐ Favorites** — find any of the 163 tools
  instantly and pin the ones you use most.
- 📈 **Progress bar for every operation**, with percentage, current step
  and completion time.
- 🚀 **Real startup manager** — disable/enable startup apps reversibly.
- 🩹 **Fix-it center** — stuck Windows Update, Microsoft Store, audio,
  Bluetooth, stuck print jobs and Windows Search.
- 🧽 **Debloat** — detects 39 preinstalled junk apps, removes only what
  you pick after a restore point, with a full undo.
- 🎮 **Gaming boost** — Ultimate Performance plan, Game Mode, RAM trimming.
- 🔐 **Security audit** — Defender status (including the versioned
  Platform folder), firewall, UAC, RDP, TPM/Secure Boot, BitLocker,
  proxy hijack check, suspicious processes, hosts-file check.
- 📁 **Files** — organize by type, largest files, duplicate finder,
  ZIP/RAR/7z/TAR extraction, PDF merge, QR generator, internal
  screenshot, batch rename, secure delete.
- 🌐 **Network** — internet repair wizard, ping, internal traceroute,
  speed test, DNS benchmark & changer, listening ports, bandwidth
  monitor, port checker, network reset.
- 🎨 **Modern UI** — gradient theme, rounded glass cards, hover glow,
  smooth transitions, full Arabic RTL / English LTR with one-click
  switching; the choice is remembered.

## Self-reliant by design

Djn does not depend on external command-line tools that may be missing or
moved on real machines. DNS flushing, traceroute, firewall status, driver
lists, scheduled tasks, battery health and more are implemented
internally (Win32 APIs, registry, WMI), and the PDF / QR / archive
engines are bundled inside the executable.

## Safety first

- Every deletion or system change asks for confirmation first.
- Cleanup is restricted to an allow-list of known temp/cache folders;
  paths are canonicalized and reparse points are never followed.
- System tools run directly with fixed arguments — no shell, no
  string-built commands, so input can never inject extra commands.
- Archive extraction is guarded against zip-slip path traversal.
- Duplicate finder and audits are report-only; nothing is deleted silently.
- No secrets are embedded in the app; nothing leaves your machine except
  network tests you explicitly start (public IP, ping, speed test) and
  update checks against this repository's releases.

## Architecture

| Layer | Technology |
|---|---|
| UI | C# / WPF on .NET 8, modern dark theme, RTL-aware |
| Native core | Rust (`djn_core.dll`): secure deletion, SHA-256 file hashing, integrity checks — compiled, stripped, LTO |
| Bundled engines | PDFsharp (PDF merge), QRCoder (QR), SharpCompress (RAR/7z/TAR), System.Drawing (screenshots) |
| System access | Win32 APIs, WMI, registry (fixed keys only), fixed internal scripts for Appx management |

The Rust core is optional at runtime: if the DLL is absent, managed
fallbacks are used, so a source-only build still works.

## Build

Requirements: .NET 8 SDK, Rust (stable) — Windows for the final EXE.

```powershell
# 1) Native core
cargo build --release --manifest-path src/djn-core/Cargo.toml

# 2) App (single-file, self-contained)
dotnet publish src/DjnToolbox/DjnToolbox.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

GitHub Actions (`.github/workflows/build.yml`) builds both layers on
`windows-latest` and attaches the EXE to tagged releases.

## Project layout

```
src/DjnToolbox/     WPF app (UI, tool catalog, services)
src/djn-core/       Rust native core
docs/               Security notes and assets
.github/workflows/  CI build + release
```

## License

MIT — see [LICENSE](LICENSE).
