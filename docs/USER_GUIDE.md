# Pebbles User Guide

Setup and privacy guide for Pebbles on Windows and Android.

> [!IMPORTANT]
> **Privacy First:** Pebbles has no cloud account, no analytics, and no LAN listener. All local data lives in `%LOCALAPPDATA%\Pebbles` — **never upload or share this folder**.

---

## Quick Download & Install

| Package | Best For | Direct Link |
| --- | --- | --- |
| **Windows Installer (`Pebbles-Setup.exe`)** | Standard 1-click install on Windows 10/11 (self-contained runtime bundled — no extra `.NET` download needed) | [`Pebbles-Setup.exe`](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe) |
| **Windows Portable (`Pebbles-Portable.zip`)** | Extract & run `Pebbles.exe` directly without installing | [`Pebbles-Portable.zip`](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Portable.zip) |
| **Android Companion (`Pebbles-Android.apk`)** | Capture phone AI chats & sync over encrypted USB | [`Pebbles-Android.apk`](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Android.apk) |

### First-Launch Setup (30 Seconds)
1. Run `Pebbles-Setup.exe` (no administrator password required). If Windows SmartScreen warns on an unsigned open-source binary, choose **More info → Run anyway** (or verify [`SHA256SUMS.txt`](https://github.com/sambhav2405/pebbles/releases/latest/download/SHA256SUMS.txt)).
2. Enter your **Name**, **Role**, and preferred **Reply Language** (`English`, `Hindi`, or `Hinglish`), then click **Find my chats**.
3. Pebbles opens immediately with your **Search** bar focused — start typing keywords in English, Hindi, or Hinglish right away.
4. Click **User guide** in the bottom-left sidebar any time to open the built-in interactive manual inside the app.

---

## 1. Connect AI Apps via MCP (Claude Code, Codex, Antigravity, Cursor)

1. Open **Settings → AI apps**.
2. Click **Connect** beside each coding assistant you use, then restart that AI tool once.
3. Ask your AI:
   ```text
   Use Pebbles. What was I working on?
   ```
4. **How it saves ~99% tokens:** Instead of dumping 300k raw conversation tokens, Pebbles serves bounded excerpts (`~300` tokens via `find_evidence`), PageRank codebase maps (`get_repo_map`), and runs `check_before_work` so agents never edit outdated branches or duplicate solved bugs.

---

## 2. Search, Ask AI & Knowledge Graph Map

- **Multilingual Search:** Handles typos, missing spaces, phonetic Hinglish, and Hindi script (`Devanagari`) across ChatGPT, Claude, Gemini, Codex, Antigravity, Perplexity, Copilot, Grok, and Meta AI.
- **Ask Your Own Chats:** Go to **Ask → Set up answers** to download the optional `123 MB` multilingual **E5-small ONNX** semantic index and a hardware-matched local **Qwen3.5** model (`2B`, `4B`, or `9B`) or use **Ollama**. Questions run offline on your GPU/CPU and cite exact source chats.
- **Interactive Knowledge Map (`Map`):** Switch between **Orbit**, **Branch**, and **Galaxy** layouts, toggle **KG** nodes (`Active` vs `Superseded` facts), drag the **Timeline slider**, filter live, and export high-resolution PNG snapshots.
- **Projects & Journey (`Projects`):** Auto-groups folders and commits, tracks hours worked and lines of code in **Journey**, and offers **1-Click Limit Handoff**, **Code Map**, **Viva / Pitch**, and **Make report (PDF)** under **More**.

---

## 3. Browser Extension & Official Exports

### Live Browser Capture (Zero Re-Importing)
1. Open **Settings → Website chats → Save browser chats automatically**.
2. Click **Set up** next to Chrome, Edge, or Brave, enable **Developer mode**, and click **Load unpacked** with the copied folder path.
3. Supported sites auto-save while you chat (including scrolled threads):
   - `chatgpt.com`, `claude.ai`, `gemini.google.com`, `aistudio.google.com`
   - `chat.deepseek.com`, `www.perplexity.ai`, `grok.com`, `copilot.microsoft.com`
   - `meta.ai` / `www.meta.ai` and `web.whatsapp.com` (**strictly header-locked to `Meta AI` only** — human and group chats are never read)

### One-Time Historical Exports (`Downloads`)
Download your full history ZIP once and leave it in Windows `Downloads` (Pebbles detects and imports it automatically):
- **ChatGPT:** Settings → Data Controls → Export Data (`.zip` with `conversations.json`).
- **Claude.ai:** Settings → Export Data (`.zip`).
- **Gemini:** [Google Takeout](https://takeout.google.com/) → **My Activity → Gemini Apps** (`.zip`).
- **WhatsApp Meta AI:** Open the **Meta AI** chat on WhatsApp → Menu → **Export chat** (`.txt` or `.zip` containing `WhatsApp Chat with Meta AI.txt`; regular personal exports are skipped).

---

## 4. Android Companion and encrypted USB

Pebbles Android has **zero `INTERNET` permission** — nothing ever leaves your phone over Wi-Fi or mobile data.

1. **Install APK:** Install [`Pebbles-Android.apk`](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Android.apk) on Android 9+ (`minSdk 28`).
2. **Pair with your own Windows PC (for USB sync into your desktop DB):**
   ```powershell
   dotnet build -c Release
   powershell -ExecutionPolicy Bypass -File phone/build.ps1
   ```
   This embeds your PC's RSA public receiver key and installs the paired APK over authorized USB ADB.
3. **Auto Tab:** Tap **Enable Service** once to turn on `Pebbles Auto-Capture`. Toggle which AI apps are captured (`ChatGPT`, `Gemini`, `Claude`, `Perplexity`, `Copilot`, `Grok`, `Meta AI`). New replies and scrolled old chats merge automatically via **Scroll-Accumulation Merge**.
   - **WhatsApp Safety Rule:** Pebbles inspects the top bar (`r.top < 360`) and captures **only** when the chat header says `Meta AI`. All friend/family/group chats are ignored.
4. **Share Tab:** Highlight text anywhere → **Share → Pebbles**, or paste text directly, choose the source chip, and tap **Encrypt & Queue**.
5. **Automatic 45s USB Sync & Laptop Reader:** While plugged into your Windows PC with USB debugging enabled, Pebbles Desktop automatically pulls queued `.pbu` packets every **45 seconds** (`RSA-3072 OAEP + AES-256-GCM`) and optionally pushes recent non-Personal summaries back to your phone's **Laptop** tab (unlocked via device PIN/biometrics).

---

## 5. Privacy Gates, Key Vault & Team Sync

- **Who can read what (`Settings → Who can read what`):** Every chat is classified into `Technical`, `Professional`, `Study`, or `Personal`. Every new AI tool starts with **`Technical` only**. Granting `Personal` or `Contacts` prompts for your Windows Hello PIN / fingerprint.
- **Per-Project Lock:** Block specific AI tools from reading sensitive projects even when a category is enabled.
- **Vault (`Vault`):** Automatically extracts API keys, tokens, `.env`, `.pem`, `.key`, and credentials out of indexed text into DPAPI/Windows Hello protection. Connected AI tools **never** receive raw API secrets.
- **Encrypted Team Sync (`Team`):** Collaborate on shared projects across different AI tools without cluttering GitHub: the optional **Single Hub Repo** keeps all shared groups inside **one** private `pebbles-teams` repository on **separate encrypted branches** (`team/<hash>`), each protected by its own independent 140-bit `TeamCode` (`AES-256-GCM` + obfuscated filenames). GitHub access covers the whole repository. Each TeamCode controls decryption of that team’s chat content. The default creates a separate private repository per team. Add optional Cloudflare Live Relay for instant offline-PC delivery. Local LAN discovery/server is permanently disabled.

---

## 6. Why Android Cannot Silently Read Closed Chats

On unrooted stock Android, OS UID sandboxing, SELinux, and `allowBackup="false"` isolate every app's private database. Rooting/unlocking the bootloader wipes `userdata` and breaks UPI/banking apps. To capture full threads effortlessly:
1. Keep **Auto-Capture** enabled (captures every new reply & scrolled chat automatically),
2. Use the **Chrome/Edge extension** when chatting on desktop web (reads the full DOM with zero scrolling), and
3. Drop a **one-time export `.zip`/`.txt`** into `Downloads` for older phone history.


## GitHub updates

In **Settings → This app**, turn on **Show GitHub release notifications** for an in-app banner and release notes when a newer stable release is available. Pebbles checks about once a day while open. **Check now** runs a manual check. This uses public release metadata and does not use a GitHub token.

**Automatically install GitHub updates** is off by default and works with the Windows setup edition. Pebbles downloads the installer, checks its SHA-256 against the release manifest, and restarts after starting setup. Turning the toggle off cancels an automatic download in progress. Portable users can download the latest ZIP from the release page. Microsoft Store manages updates for its own edition.

## Code map

Open **Projects**, choose a project and click **Code map**. Comes with version 2.32.0. It opens on the same page, nothing leaves the PC.

![Map](assets/screen-codemap-map.png)

- **Map:** every function is a dot, grouped by file and folder. Point at a dot to see who calls it (blue) and what it calls (orange).
- **Flow:** one function in the middle, its callers on the left and the functions it calls on the right. Click a box to go on from there.
- **Files:** folders, files and functions as a list.
- **Open a folder** shows code that is not a Pebbles project yet.
- **Show whole feature:** type a feature in the search box, such as `login`, and click it. The map shows only the functions that belong to it. **Copy for AI** then copies their files and lines, so an AI reads those instead of the whole project. Connected AI apps do the same with `find_feature`.
- **Copy for AI** on one function copies that function's connections as short text. AI apps connected to Pebbles can ask for the same with `trace_calls`.

A feature is found by names, words and calls. A part that uses other words can be missing, so let the AI check before a large change.

![Flow](assets/screen-codemap-flow.png)

![Files](assets/screen-codemap-files.png)

![A whole feature](assets/screen-codemap-feature.png)

Pebbles reads the text of the code and does not run it. Calls marked *likely* are a guess, and calls made by name at run time are not seen.
