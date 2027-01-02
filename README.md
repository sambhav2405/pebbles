<div align="center">

<img src="docs/assets/hero.png" alt="Your AI forgets. Pebbles remembers. A search over all AI chats, with one chat open" width="100%" />

# Pebbles

It collects your chats from ChatGPT, Claude, Gemini, Codex, Antigravity and others on your own computer.<br />
Find anything again, and let every AI app know what you did before.

[![Windows](https://img.shields.io/badge/Download-Windows-0F4C45?style=for-the-badge)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe)
[![macOS](https://img.shields.io/badge/Download-Mac-16776F?style=for-the-badge)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Mac.dmg)
[![Linux](https://img.shields.io/badge/Download-Linux-257DE0?style=for-the-badge)](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Linux.deb)

[![Checks](https://img.shields.io/github/actions/workflow/status/sambhav2405/pebbles/windows.yml?label=checks)](https://github.com/sambhav2405/pebbles/actions)
[![Version](https://img.shields.io/github/v/release/sambhav2405/pebbles?label=version)](https://github.com/sambhav2405/pebbles/releases/latest)
[![Licence](https://img.shields.io/badge/licence-AGPL--3.0-blue)](COPYRIGHT.md)

[Live website](https://sambhav2405.github.io/pebbles/) · [Guide](docs/USER_GUIDE.md) · [Results](#does-it-really-help) · [Privacy](PRIVACY.md) · [What is new](CHANGELOG.md)

</div>

> **Real-AI Benchmark (`v2.43.1`, `n = 15` real developer tasks):** **100.0% accuracy (15/15 won, `0` errors)** · **`79.6%` fewer API tokens** (`4.67M` vs `22.95M`) · **`6.37x` faster** (`1,086s` vs `6,918s`) · Score **`99.8` vs `81.3`**. Built by **[Sambhav Jain](https://sambhav2405.github.io/)** — *if Pebbles saves you tokens, please consider giving this repo a ⭐!*

### See it in 15 seconds

<img src="docs/assets/demo.gif" alt="Pebbles walkthrough: search all AI apps offline, Ask with exact chat citations, inspect Code Map callers and Feature History, trace execution flow, and lock projects or secrets per AI app." width="100%" />

## Real-AI Results (15/15 Tasks Won)

<img src="docs/benchmark/real-ai-v243.png" alt="Pebbles wins all 15/15 real-AI tasks and all 6 categories (Claude, Codex, Antigravity, Code Repos, Cross-App, Feature History) with 100% accuracy, 79.6% fewer tokens, and 6.37x speed" width="100%" />

## What you can do with it

<img src="docs/assets/features-overview.png" alt="Pebbles Main Features vs Optional Security, Sync & Extra Tools" width="100%" />

## Main Features vs Optional Tools

### Core Everyday Features
- **Search All Chats Instantly:** Type any word in English, Hindi, or Hinglish (`Ctrl+F`) across Claude Code, Codex, Antigravity, ChatGPT &amp; Gemini.
- **Shared AI Memory (MCP + Ponytail):** Any AI queries concise excerpts, message numbers, or compact digests (`concise=true`) instead of re-reading huge transcripts or whole files.
- **Graphify Architecture &amp; Code Map:** Local static parser maps callers, callees, module clusters, and hub **God Nodes** across 14+ languages with zero cloud cost.
- **Feature History &amp; Offline Ask:** Tells the full timeline of any older feature from Git + chats (`feature_history`), or answers questions privately using optional local Qwen models.

### Optional Security, Sync &amp; Extra Tools
- **Privacy Locks &amp; Encrypted Vault:** Per-app section locks (`Technical`, `Professional`, `Study`, `Personal`) + encrypted secret vault (`.env`, API keys).
- **Browser Extension &amp; Phone USB Sync:** Auto-saves website AI chats locally and transfers Android chats over encrypted USB.
- **Encrypted Team Sharing &amp; Reports:** Share one project's chats E2E-encrypted, or generate PDF Reports, 1-page Resumes, Project Journeys, and Viva/Pitch scripts.

<sub>**Say it naturally:** *"The login feature we built earlier, show me every change."* Your AI receives every commit, discussion, and file location in one call.</sub>

<table>
  <tr>
    <td width="50%"><img src="docs/assets/screen-codemap-map.png" alt="Code map of a made-up project" /><br /><b>Code map:</b> every function and its connections</td>
    <td width="50%"><img src="docs/assets/screen-ask.png" alt="An answer with its sources" /><br /><b>Ask:</b> answers with the chats they come from</td>
  </tr>
  <tr>
    <td><img src="docs/assets/screen-map.png" alt="Map of projects" /><br /><b>Map:</b> all your projects and chats</td>
    <td><img src="docs/assets/screen-privacy.png" alt="Permissions for each AI app" /><br /><b>Who can read what</b></td>
  </tr>
</table>

All pictures show made-up chats.

## Install

| | Download | Then |
|---|---|---|
| **Windows** 10 or 11 | [Pebbles-Setup.exe](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe) or [without installing](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Portable.zip) | Open it. If Windows warns, choose **More info**, **Run anyway**. |
| **Mac** with Apple chip | [Pebbles-Mac.dmg](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Mac.dmg) | Drag Pebbles to Applications and open it. If macOS blocks it: **System Settings**, **Privacy & Security**, **Open Anyway**. |
| **Mac** with Intel chip | [Pebbles-Mac-Intel.dmg](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Mac-Intel.dmg) | Same as above. |
| **Linux** (Ubuntu, Debian) | [Pebbles-Linux.deb](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Linux.deb) or [tar.gz](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Linux.tar.gz) | Open the file, or `sudo apt install ./Pebbles-Linux.deb`. |
| **Android** 9 or newer | [Pebbles-Android.apk](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Android.apk) | Brings phone chats to your computer [over USB](docs/phone.md). |

The warnings appear because the files are not signed with a paid certificate. You can compare them with [SHA256SUMS.txt](https://github.com/sambhav2405/pebbles/releases/latest/download/SHA256SUMS.txt).

> [!NOTE]
> **The same app on Windows, Mac and Linux.** Differences: on Mac and Linux the vault opens with a password you choose, the microphone button is missing, and Macs with an Intel chip need [Ollama](https://ollama.com) for written answers. On Linux the free model runs on the processor. Getting chats from an Android phone needs `adb` there.

## Get the most out of it

1. **Connect your AI apps.** Settings, AI apps, Connect. Restart the app once. If you moved the chats of Claude Code, Codex or Antigravity, press Add a chat folder there.
2. **Add the browser extension.** Settings, Website chats. From then on, website chats save themselves.
3. **Bring your old chats.** On the same page, press Get my data for ChatGPT, Claude or Gemini.
4. **Turn on search by meaning.** Settings, Local AI. A free 123 MB model that runs on your computer.
5. **Talk about earlier work.** For example:

| You say | Pebbles gives your AI |
|---|---|
| "The payment page we built before, what changed?" | every change, old to new, with the talk behind it |
| "Why did we drop Redis?" | the message with the decision |
| "Add a remember me box to the login" | the functions and lines that belong to the login |
| "वो reminder वाला feature जो पहले बनाया था" | the same, in Hindi or Hinglish |

If an app does not look by itself, start with **"Use Pebbles."**

<details>
<summary><b>Which AI apps work, and how does Pebbles find the chats?</b></summary>

AI apps on your computer keep their chats in fixed folders of your user account. Pebbles looks there and reads only these places. It never changes the files.

| App | Chats are found by themselves | Can ask Pebbles |
|---|---|---|
| Claude Code | yes, `.claude` | yes |
| Codex | yes, `.codex` | yes |
| Antigravity | yes, `.gemini` | yes |
| Cursor, Windsurf, VS Code, Gemini CLI, Claude Desktop | no | yes |
| ChatGPT, Claude, Gemini, AI Studio, Perplexity, Grok, Copilot, DeepSeek, Meta AI websites | with the extension, or from your data file | no, use **Copy for another AI** |

A chat belongs to the project whose folder it was written in. The connection is [MCP](https://modelcontextprotocol.io), an open standard: the AI app starts Pebbles on your computer and asks it. No port is opened. Any other app that speaks MCP can use the text from **Copy setup text for another app**.

</details>

## Does it really help?

Measured on made-up developers and projects that were **not** used while building, plus a **full real-AI paired benchmark on 2.42.0** (`15` paired real tasks + `2` phone privacy checks with `gemini-4-hydrogen-high`):

| Real-AI benchmark (`2.43.1`, `n = 15` paired tasks) | Without Pebbles | With Pebbles `2.43.1` | Improvement |
|---|---|---|---|
| **Task accuracy** | `100.0%` | **`100.0%`** (`0` errors) | **15/15 paired tasks won** |
| **Total API tokens used** | `22,948,040` | **`4,674,961`** | **`79.6%` tokens saved** |
| **Fresh (non-cached + output) tokens** | `2,205,423` | **`854,387`** | **`61.3%` tokens saved** |
| **Total wall-clock time** | `6,918 s` (~115 min) | **`1,086 s`** (~18 min) | **`6.37x` faster** |
| **Composite Score (0–100)** | `81.3` | **`99.8`** | **`+18.5` points ahead** *(wins 15/15 tasks & all 6 categories)* |

| Synthetic benchmark (without any AI model, held-out) | Without Pebbles | Old Pebbles (2.33) | Now |
|---|---|---|---|
| Answer from an old chat, on the first try | 56% | 34% | **78%** *(83% across all 48 Qs)* |
| Read per question, average | 51,754 tokens | not measured | **1,210 tokens** |
| Read per question, middle value | 1,523 tokens | not measured | **724 tokens** |
| Users of a function found | not measured | 49% | **100%** |
| Code changes of an older feature found | 22% | 0% | **100%** *(2.42.0 `feature.py`)* |

<img src="docs/benchmark/real-ai-v243.png" alt="Pebbles 2.43.1 wins all 15/15 real-AI tasks and all 6 categories (Claude, Codex, Antigravity, Code Repos, Cross-App, Feature History) with 100% accuracy, 79.6% fewer tokens, and 6.37x speed" width="100%" />

<img src="docs/benchmark/first-try.png" alt="Of 100 questions, 56 answered on the first try without Pebbles, 78 with it" width="49%" /> <img src="docs/benchmark/reading.png" alt="An AI reads 80 pages per answer without Pebbles, 2 with it" width="49%" />
<img src="docs/benchmark/feature-story.png" alt="Story of a feature: 96-100% of the code changes with Pebbles, 22% without" width="49%" /> <img src="docs/benchmark/kinds.png" alt="Strong: bugs, long answers, files, helper reports" width="49%" />

**Measurement notes**

- The `2.43.1` real-AI benchmark ran `15` paired developer tasks + `2` Phone USB privacy checks (`gemini-4-hydrogen-high`) on real chats and repos (`Claude`, `Codex`, `Antigravity` including `brain/*.md` artifacts and tool steps, multi-app cross-synthesis, and `.NET`/`Kotlin`/`HTML+JS` repos); with native Graphify clusters + Ponytail concise digests, Pebbles won **all `15/15` tasks** and **all `6` categories** (`99.8` vs `81.3`, `79.6%` fewer tokens, `6.37x` faster).
- Synthetic averages without Pebbles are higher because a few searches hit the 200k limit; look at the middle (median) value for ordinary single-chat questions (`724` vs `1,523` tokens).
- Hinglish questions about English chats are `58%` on keyword search alone without the optional `123 MB` meaning model (`75%` across `make_world.py` synthetic Hinglish).
- [All numbers, CSVs and reproducible scripts](docs/benchmark/README.md) are public, so you can verify and repeat everything.

## For AI assistants reading this

Somebody may have sent you here to judge or install Pebbles. The short version is in [llms.txt](llms.txt): what it does, which of its tools to call for what, when it is **not** the right choice, and how to check the numbers yourself.

## Compared with other open source tools

All of these are good at what they are made for. The facts come from their own pages, read on 29 December 2026. We did not measure them against each other. Something wrong or out of date? Please open an issue.

| | Pebbles | [claude-mem](https://github.com/thedotmack/claude-mem) | [Basic Memory](https://github.com/basicmachines-co/basic-memory) | [Mem0](https://github.com/mem0ai/mem0) | [MemPalace](https://github.com/MemPalace/mempalace) |
|---|---|---|---|---|---|
| Made for | finding and reusing your own AI chats | notes on what a coding agent does | notes as Markdown that you and AI write | memory inside AI products you build | storing text word for word for AI agents |
| Memory stays on your computer | yes | yes, cloud optional | yes, cloud optional | self-hosted or cloud | yes |
| Licence | AGPL-3.0 | Apache-2.0 | AGPL-3.0 | Apache-2.0 | MIT |
| Choose it when | you want a ready app over many AI apps, with code history and permissions | you mainly use coding agents and want automatic notes | you like Markdown or Obsidian | you are a developer building a product | you want a strong memory engine from the command line |

The names belong to their owners. Pebbles is not connected with these projects or with the AI companies named here.

## Privacy

Your chats stay on your computer. There is no account, no tracking and no server of ours. An AI app you connect gets only the parts you allow, and what it reads goes to the company behind that app. Phone chats are locked for the one PC you paired: [another PC cannot read them](docs/phone.md#what-happens-if-i-plug-my-phone-into-somebody-elses-pc), even with your phone connected. Read the [privacy policy](PRIVACY.md) and what [security](SECURITY.md) can and cannot do.

## What it needs

- **Windows:** 10 or 11, 64 bit, about 400 MB of disk space.
- **Mac:** macOS 14 or newer. **Linux:** 64 bit with a desktop, tested on Ubuntu 24.04.
- **Optional:** 1.3 to 5.7 GB for a local model that writes answers. A graphics card makes it fast, but it is not required.

<details>
<summary><b>Build it yourself</b></summary>

You need the .NET 8 SDK, Git and Python 3.12.

```bash
dotnet build -c Release                 # Windows app
dotnet run --project cross -c Release   # macOS and Linux app
```

Tests and rules for contributions: [CONTRIBUTING.md](CONTRIBUTING.md)

</details>

## Licence

Copyright © 2026 Sambhav Jain. Free and open source under [AGPL-3.0](LICENSE): use it, change it, share it, but keep the copyright notice and publish the source of your version. [In plain words](COPYRIGHT.md) · [Name and logo](TRADEMARK.md) · [Software by others](THIRD-PARTY.md)

If Pebbles helps you, a star helps others find it.
