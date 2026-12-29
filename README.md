# LAR Hub — Lovebringer's Animated Realms

**LAR Hub** is a lightweight, standalone local server and module hub for **Foundry VTT** by **Lovebringer's Animated Realms**. It connects your running Foundry VTT world to player phones, tablets, and tabletop screens over your local Wi-Fi — and keeps track of LAR modules and updates in one place.

* **Download Latest Release:** [GitHub Releases](https://github.com/Lovebringer-F/Lar-hub/releases/latest)
* **Support & 4K Animated Battlemaps:** [Patreon — Lovebringer's Animated Realms](https://www.patreon.com/larbattlemaps)

---

## How It Works

```text
Foundry VTT (GM's PC)  ⇄  WebSocket & HTTP Proxy (LAR Hub, Local Wi-Fi)  ⇄  Player Phones / Tablets / TV
```

1. **Local Bridge, Not a Cloud Service:** LAR Hub runs on the GM's computer (default port `30001`) and listens on your local network. When you launch a world in Foundry VTT with a compatible module (such as **LAR - Daggerheart IRL**), Foundry connects to LAR Hub via local WebSocket (`ws://localhost:30001/dh-companion`).
2. **Live Companion Proxying:** LAR Hub proxies the companion web interface and assets directly from your running Foundry VTT instance to player devices on the same Wi-Fi. When a Foundry module updates, the mobile companion updates automatically — no need to reinstall LAR Hub.
3. **Foundry-Native Module Management:** LAR Hub displays available LAR modules, checks for new versions via `catalog.json`, and gives you one-click **Manifest URL**, **Foundry Marketplace**, and **GitHub** links. Actual module installation and updates always happen natively inside Foundry VTT.
4. **System Tray + Clean Web Dashboard:** On Windows, LAR Hub runs quietly in the system tray and opens its dashboard at `http://localhost:30001/hub` in a clean standalone window.

---

## Installation & Quick Start

### Windows (Recommended — Single `.exe`, No Dependencies)
1. Download `LAR-Hub.exe` from the [Latest Release](https://github.com/Lovebringer-F/Lar-hub/releases/latest).
2. Place `LAR-Hub.exe` anywhere you like (Desktop, Documents, etc.) — **do not** put it inside Foundry's `Data/modules/` folder.
3. Double-click `LAR-Hub.exe`. The LAR Hub dashboard will open automatically, and the icon will appear in your system tray.
4. Open your Foundry VTT world with a supported LAR module enabled — LAR Hub connects automatically.
5. Share the Wi-Fi link or open the **QR Code** in LAR Hub so players can connect from their phones.

> **Note about Windows SmartScreen:** Because I am an independent solo creator and `LAR-Hub.exe` does not have a paid commercial code-signing certificate, Windows Defender SmartScreen may show a warning on first launch (*"Windows protected your PC"*). Click **More info → Run anyway**, or inspect the source code and compile it yourself in one click (see below).

### macOS & Linux
Requires [Node.js](https://nodejs.org/) (no `npm install` or external packages needed):
1. Download or clone this repository.
2. Run `start_mac_linux.command` (or execute `node server/server.js` in a terminal).
3. Open `http://localhost:30001/hub` in your browser.

### Installing LAR Modules
Install and update modules directly inside Foundry VTT:
1. In **LAR Hub**, click **Manifest URL** on a module card (or open its **Marketplace** page).
2. In Foundry VTT, go to **Add-on Modules → Install Module**, paste the Manifest URL, and click **Install**.

---

## Privacy & Security

Your data stays on your own machine and local network:

* **Zero Telemetry or Tracking:** LAR Hub does not collect analytics, usage stats, personal information, Foundry credentials, or world data. There are no accounts, logins, or remote relay servers.
* **100% Local Tabletop Traffic:** All character sheets, rolls, and MindMap updates travel strictly inside your local Wi-Fi between your Foundry VTT instance and connected devices.
* **Never Touches Foundry Files:** LAR Hub does not read, modify, or inject files into your Foundry VTT installation or `Data/` folder. It only communicates over standard local HTTP/WebSocket.
* **Minimal Local Storage:** The only files stored on your PC are your local preferences (`settings.json`), an offline copy of the module list (`catalog-cache.json`), and an isolated window profile inside `%APPDATA%\LAR-Hub` (Windows) or `~/.lar-hub` (macOS/Linux).
* **Minimal Outbound Requests:** The only external requests LAR Hub makes are:
  * Read-only checks to GitHub (`catalog.json` and listed module `module.json` manifests) to check for updates.
  * Optional QR image generation (`api.qrserver.com`) containing only your local LAN address (e.g., `http://192.168.1.x:30001`) when you open the QR modal.
* **Fully Open Source & Auditable:** Every line of code (`server/LAR-Hub.cs`, `server/server.js`, and `hub/*`) is open in this repository. Official Windows `.exe` binaries in Releases are built automatically and transparently from this public source via [GitHub Actions](.github/workflows/build-release.yml).
* **Build It Yourself (Windows):** If you prefer not to run precompiled binaries, download the repo, inspect `server/LAR-Hub.cs`, and double-click `build_exe.bat` — it compiles `LAR-Hub.exe` locally using Windows' built-in .NET Framework 4 compiler (`csc.exe`).

---

## Transparency: AI-Assisted Development

This project is designed, tested, and maintained by a solo creator (**Lovebringer's Animated Realms**) and was built with **significant AI assistance** for writing, structuring, and refactoring the code.

I believe in being upfront about how tools are made. Everything in this repository is open for inspection — if you spot a bug, security concern, or a cleaner way to handle something, issues and pull requests are always welcome.

---

## Support

If LAR Hub and my Foundry VTT modules make your tabletop sessions smoother, consider supporting ongoing development (and grabbing 4K animated battlemaps) on Patreon:

* **Patreon:** [https://www.patreon.com/larbattlemaps](https://www.patreon.com/larbattlemaps)
* **Bug Reports & Feedback:** [GitHub Issues](https://github.com/Lovebringer-F/Lar-hub/issues)
