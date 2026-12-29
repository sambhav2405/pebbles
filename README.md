<div align="center">

<img src="docs/assets/banner-architecture.jpg" alt="Pebbles Local-First Architecture" width="100%" />

# Pebbles

**Local-First Shared AI Memory, Privacy Vault & Encrypted USB Phone Companion**

Search saved ChatGPT, Claude, Gemini, Codex, Antigravity, Copilot, Grok, Perplexity & WhatsApp Meta AI conversation in one Windows workspace — and share bounded, redacted context with any AI agent in **~300 tokens**.

<p>
  <a href="https://github.com/sambhav2405/pebbles/releases/latest">
    <img src="https://img.shields.io/badge/Release-GitHub%20Releases-0F6458?style=for-the-badge" alt="GitHub Releases" />
  </a>
  <a href="https://github.com/sambhav2405/pebbles/actions/workflows/windows.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/sambhav2405/pebbles/windows.yml?style=for-the-badge&label=Windows%20CI" alt="Windows CI" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-Apache%202.0-3341A0?style=for-the-badge" alt="Apache 2.0 License" />
  </a>
  <a href="PRIVACY.md">
    <img src="https://img.shields.io/badge/Cloud%20%26%20Telemetry-Zero%20Server-1B2A1E?style=for-the-badge" alt="Zero Cloud" />
  </a>
</p>

<p>
  <a href="#-quick-download"><strong>Quick Download</strong></a> ·
  <a href="docs/USER_GUIDE.md"><strong>Full User Guide</strong></a> ·
  <a href="#-system-architecture"><strong>Architecture</strong></a> ·
  <a href="#-visual-tour"><strong>Screenshots</strong></a> ·
  <a href="#-benchmarks--ecosystem-comparison"><strong>Benchmarks</strong></a> ·
  <a href="#-privacy--security"><strong>Privacy</strong></a>
</p>

</div>

---

## 📦 Quick Download

> [!TIP]
> **Self-Contained Packages (Zero Extra Installs):** Both Windows builds bundle the .NET runtime natively — no *"Install .NET"* popup on fresh laptops. Open the app and start typing immediately.

| Platform | Package | Download | Notes |
| --- | --- | --- | --- |
| **Windows 10 / 11 (x64)** | **`Pebbles-Setup.exe`** | [![Download EXE](https://img.shields.io/badge/Download-Pebbles--Setup.exe-0F6458?style=for-the-badge&logo=windows)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe) | 1-click installer (no Admin needed), bundles MinGit & Search DLLs |
| **Windows Portable** | **`Pebbles-Portable.zip`** | [![Download ZIP](https://img.shields.io/badge/Download-Pebbles--Portable.zip-3341A0?style=for-the-badge&logo=files)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Portable.zip) | Extract anywhere and run `Pebbles.exe` directly |
| **Android 9+ Companion** | **`Pebbles-Android.apk`** | [![Download APK](https://img.shields.io/badge/Download-Pebbles--Android%20companion.apk-2E6F40?style=for-the-badge&logo=android)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Android.apk) | **Zero `INTERNET` permission** · USB encrypted sync & Meta AI guard |

Checksums: [`SHA256SUMS.txt`](https://github.com/sambhav2405/pebbles/releases/latest/download/SHA256SUMS.txt) · Step-by-step setup: **[User Guide (`docs/USER_GUIDE.md`)](docs/USER_GUIDE.md)**

---

## ✨ Why Pebbles?

- **99.9% MCP Context Token Savings:** Serves bounded excerpts (`~302` tokens via `find_evidence` and PageRank `get_repo_map`) to **Claude Code, Codex, Antigravity, and Cursor** instead of pasting 300k-token chat histories.
- **Multilingual Search & Offline Ask:** SQLite **FTS5** + phonetic Hindi/Hinglish matching + optional `123 MB` **E5-small ONNX** vectors (`242–315 ms` warm queries) + offline **Qwen3.5 / Ollama** Q&A citing exact source chats.
- **Hardware-Bound Privacy & Key Vault:** Personal chats (`Windows DPAPI` + `AES-256-GCM`) and `.env`/API secrets require **Windows Hello PIN / biometrics**; connected AI tools start with **`Technical` only** and never see raw API keys (`36/36` privacy tests passing).
- **WhatsApp `Meta AI` Safe Guard:** Across Android Accessibility Auto-Capture, Chrome/Edge Extension, and `.txt`/`.zip` exports, WhatsApp reading is strictly **header-locked to `Meta AI` only** — human and group chats are never touched.
- **Air-Gapped Android Companion (`companion`):** Captures AI chats automatically on new replies or scrolled threads  and transfers `.pbu` packets over **USB ADB (`RSA-3072 OAEP + AES-GCM`)** every **45 seconds** with **LAN disabled**.
- **Bi-Temporal Knowledge Graph & Branch Guard:** Tracks active vs. superseded architectural decisions, cross-project Tunnels, Journey metrics, and blocks stale-branch edits via `check_before_work`.

---

## 🧠 System Architecture

```mermaid
flowchart LR
    subgraph Sources["1 · Local & Mobile AI Inputs (Zero Cloud Server)"]
        A1["Local Coding Agents\nClaude Code · Codex · Antigravity"]
        A2["Browser Extension\nChatGPT · Claude · Gemini · Meta AI\nWhatsApp Web (Meta AI Header Only)"]
        A3["Android companion (No INTERNET)\nAuto-Capture + Share -> .pbu"]
    end

    subgraph Brain["2 · Encrypted Local Brain (Windows PC)"]
        B1["SQLite WAL + FTS5 + E5 ONNX\nBi-Temporal Knowledge Graph"]
        B2["DPAPI + AES-256-GCM Vault\nWindows Hello PIN · Secret Scrubber"]
    end

    subgraph Out["3 · Controlled Consumers"]
        C1["MCP Server (30 Tools)\n~300 Token Excerpts · Branch Guard"]
        C2["Desktop WPF UI\nAsk · Map · Journey · User Guide"]
        C3["Team Sync (GitHub / Cloudflare)\n& PIN-Locked Phone Reader"]
    end

    A1 --> B1
    A2 -->|Native Messaging| B1
    A3 -->|USB ADB every 45s\nRSA-3072 + AES-GCM| B2
    B1 <--> B2
    B2 -->|Redacted + Scoped| C1
    B1 --> C2
    B2 --> C3
```

---

## 🖼️ Visual Tour (Synthetic Demo Data)

> All screenshots below use isolated synthetic demo data (`tests/demo_data.py`) — zero private chats or keys are displayed.

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-chats.png" alt="Multilingual Search and Chat Reader" />
      <br /><strong>Multilingual Search &amp; Task/Result Cards</strong>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screen-ask.png" alt="Ask AI with Source Citations" />
      <br /><strong>Ask Your Chats Offline (With Citations)</strong>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-map.png" alt="Interactive Knowledge Graph Map" />
      <br /><strong>3D Orbit / Branch / Galaxy Knowledge Map</strong>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screen-guide.png" alt="Built-in In-App User Guide" />
      <br /><strong>Built-In In-App User Guide (Desktop)</strong>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-privacy.png" alt="Per-AI Scopes and Token Telemetry" />
      <br /><strong>Per-AI Privacy Gates &amp; Token-Savings Audit</strong>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screen-vault.png" alt="Windows Hello Secret Vault" />
      <br /><strong>PIN-Locked Key Vault (Hidden from AI)</strong>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-usb.png" alt="Browser Extension and USB Sync" />
      <br /><strong>Website Auto-Save &amp; Encrypted USB Controls</strong>
    </td>
    <td width="50%" align="center">
      <a href="docs/phone.md">Android setup and USB pairing</a>
    </td>
  </tr>
</table>

---

## 🗺️ Code Map

Comes with version 2.32.0. Open **Projects**, choose a project and click **Code map**, or open any folder with code. The pictures show a made-up garden planner.

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-codemap-map.png" alt="A function on the map with its callers and calls" />
      <br /><strong>Map: every function is a dot</strong>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screen-codemap-flow.png" alt="Callers on the left, calls on the right" />
      <br /><strong>Flow: who calls it, what it calls</strong>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screen-codemap-files.png" alt="Folders, files and functions as a list" />
      <br /><strong>Files: folders and functions as a list</strong>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screen-codemap-feature.png" alt="All functions that belong to watering" />
      <br /><strong>Feature: everything that belongs to it</strong>
    </td>
  </tr>
</table>

- **Fewer tokens for your AI:** connected apps call `find_feature` and get the files and line ranges of a feature, then read only those. `trace_calls` shows what a change can reach.
- **On your PC:** Pebbles reads the text of the code. It does not run it and does not send it anywhere.
- **Languages:** C#, Java, Kotlin, Python, JavaScript, TypeScript, Go, Rust, Swift, Dart, PHP, C, C++ and PowerShell.
- **Limits:** connections marked *likely* are a guess, calls made by name at run time are not seen, and a feature search can miss parts that use other words.

---

## 📊 Benchmarks & Ecosystem Comparison

Run the synthetic Windows tests to measure browser and export imports, access control, and bounded MCP retrieval. Results vary with the device, search query, and data set. See [Contributing](CONTRIBUTING.md) for commands.

---

## 🛡️ Privacy & Security

- **Zero Telemetry / Zero LAN Ports:** Pebbles leaves LAN discovery and LAN listening off. GitHub updates and optional team sync send network requests (`LanOff` enforced).
- **Scoped MCP Access:** New AI tools only read `Technical` items. Enabling `Personal` or `Contacts` requires Windows Hello verification, and raw API tokens stay masked inside `Vault`.
- **Safe Mobile Boundary:** Pebbles never roots Android or bypasses OS sandboxing. See [`docs/USER_GUIDE.md`](docs/USER_GUIDE.md#6-why-android-cannot-silently-read-closed-chats) and [`PRIVACY.md`](PRIVACY.md) for the complete security model.

---

## 🛠️ Build from Source

<details>
<summary><strong>Click to expand developer build &amp; test commands (.NET 8 + Android JDK 24)</strong></summary>

```powershell
# 1. Build Windows Desktop (Release)
dotnet build -c Release

# 2. Run core security, privacy, vault, guard & USB tests
python tests/run_checks.py bin/Release/net8.0-windows10.0.19041.0/Pebbles.exe privacy vault guard secure_inbox

# 3. Build & pair Android Companion APK (requires ADB + JDK 24 + Android SDK 36)
powershell -ExecutionPolicy Bypass -File phone/build.ps1
```

See [`CONTRIBUTING.md`](CONTRIBUTING.md) and [`START HERE.md`](<START HERE.md>) for contributor setup.

</details>

---

## 📄 Licence

Copyright © 2026 **Pebbles contributors**. Licensed under the **[Apache License 2.0](LICENSE)**. Third-party notices are listed in [`THIRD-PARTY.md`](THIRD-PARTY.md).
