# LAR Hub — Lovebringer's Animated Realms

Standalone IRL server and Foundry VTT module hub by **Lovebringer's Animated Realms**.

* **Support development & 4K animated battlemaps:** [Patreon — Lovebringer's Animated Realms](https://www.patreon.com/larbattlemaps)

## Features

* **Single standalone `.exe` on Windows** (no Node.js, no installation inside Foundry folders, runs cleanly in the system tray).
* **Cross-platform support** for macOS and Linux via `server/server.js` (Node.js).
* **Dynamic Module Catalog (`catalog.json`):** add new modules, update GitHub / Marketplace / Manifest URLs, and notify users about updates without rebuilding `LAR-Hub.exe`.
* **Foundry-first module installation:** one-click **Manifest URL** copy and links to Foundry Marketplace & GitHub.
* **Live tabletop companion relay:** automatically proxies the mobile Daggerheart sheet and MindMap from your running Foundry VTT instance to player phones and tablets over local Wi-Fi.

## Quick Start

### Windows
1. Download `LAR-Hub.exe` from [Releases](https://github.com/Lovebringer-F/Lar-hub/releases/latest) (or run `build_exe.bat` locally).
2. Launch `LAR-Hub.exe` from anywhere (Desktop, Documents, etc.).
3. Open your Foundry VTT world with **LAR - Daggerheart IRL** enabled — LAR Hub connects automatically.

### macOS / Linux
```bash
node server/server.js
```
Then open `http://localhost:30001/hub` (or run `start_mac_linux.command`).

## Updating the Module Catalog

Edit `catalog.json` directly on GitHub to add a new module or publish links:

```json
{
  "id": "lar-heights",
  "title": "LAR - Heights",
  "badge": "Universal",
  "description": {
    "ru": "Описание на русском...",
    "en": "English description..."
  },
  "version": "2.0.0",
  "manifestUrl": "https://raw.githubusercontent.com/Lovebringer-F/lar-heights/main/module.json",
  "githubUrl": "https://github.com/Lovebringer-F/lar-heights",
  "marketplaceUrl": "https://foundryvtt.com/packages/lar-heights",
  "launchPath": "/c/lar-dnd-irl/",
  "launchLabel": { "ru": "Запустить D&D компаньон", "en": "Launch D&D Companion" }
}
```

Any empty URL field (`""`) automatically hides its corresponding button until you fill it in.

## Releasing a New `LAR-Hub.exe`

Push a version tag (e.g. `v1.0.0`) or trigger **Actions → Build LAR Hub Release** on GitHub — the Windows workflow automatically compiles `LAR-Hub.exe` and attaches it to the Release.
