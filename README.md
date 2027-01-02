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

[Guide](docs/USER_GUIDE.md) · [Results](#does-it-really-help) · [Privacy](PRIVACY.md) · [What is new](CHANGELOG.md)

</div>

<img src="docs/assets/numbers.png" alt="An AI reads 2 pages instead of 80 per question. 78% of answers on the first try (83% overall), 56% by word search. 100% of a function's callers and 96% of an older feature's code changes. No account, tracker, server or cost. Windows, Mac and Linux." width="100%" />

### See it in 15 seconds

<img src="docs/assets/demo.gif" alt="Pebbles walkthrough: search all AI apps offline, Ask with exact chat citations, inspect Code Map callers and Feature History, trace execution flow, and lock projects or secrets per AI app." width="100%" />

<sub>Averages on made-up projects, without any AI model. For an ordinary question the difference in reading is smaller, about 2 times. [How it was measured](#does-it-really-help)</sub>

## What you can do with it

**Say it as you would to a colleague.** *"The login feature we built earlier, show me every change."* Your AI app gets every code change, what was said about it and where the code is now.

- **Find any old chat** by any word, in English, Hindi or Hinglish, even misspelled.
- **Move between AI apps.** Start in one, go on in another. It already knows the project.
- **Save website chats** with a small browser extension.
- **See how your code is connected.** Click a function to see who uses it.
- **Ask your own chats.** A free model on your PC answers and shows the chats it used.
- **Decide who reads what.** A new AI app sees only technical chats. Keys go into a locked vault.
- **Work as a team** and share the chats of one project, encrypted.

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

Measured on made-up developers and projects that were **not** used while building. Repeated with 2.41.0, without any AI model installed. Three ways to answer the same questions:

| | Without Pebbles | Old Pebbles (2.33) | Now (2.41.0) |
|---|---|---|---|
| Answer from an old chat, on the first try | 56% | 34% | **78%** *(83% across all 48 Qs)* |
| Read per question, average | 51,754 tokens | not measured | **1,210 tokens** |
| Read per question, middle value | 1,523 tokens | not measured | **724 tokens** |
| Users of a function found | not measured | 49% | **100%** |
| Code changes of an older feature found | 22% | 0% | **96%** *(100% chat & code)* |

<img src="docs/benchmark/first-try.png" alt="Of 100 questions, 56 answered on the first try without Pebbles, 78 with it" width="49%" /> <img src="docs/benchmark/reading.png" alt="An AI reads 80 pages per answer without Pebbles, 2 with it" width="49%" />
<img src="docs/benchmark/feature-story.png" alt="Story of a feature: 96% of the code changes with Pebbles, 22% without" width="49%" /> <img src="docs/benchmark/kinds.png" alt="Strong: bugs, long answers, files. Weak: questions in Hinglish about English chats, 58%" width="49%" />

**The honest part**

- These tests look at what Pebbles hands over. **No AI took part.** The one test with a real AI, on version 2.33.1, went against Pebbles: 86% correct with it, 100% without, although three times faster. It has not been repeated with the new version.
- The average without Pebbles is high because a few searches ran into the limit. Look at the middle value for an ordinary question.
- Hinglish questions about English chats are still weak: 58% on the first try.
- The numbers of questions are small, and the maker of Pebbles measured them. [All numbers, limits and scripts](docs/benchmark/README.md) are public, so you can repeat it.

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
