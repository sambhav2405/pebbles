# Pebbles

One private memory for all your AI apps, on your own Windows PC.

Pebbles reads the chats that Claude Code, Codex, Antigravity and the ChatGPT app already save on your PC. You can search them all in one place, and any AI app that supports MCP can look up what you did before. Search forgives wrong spelling, a missing space, and Hindi letters for an English name. Switch AI apps without explaining yourself again.

Chats on the ChatGPT, Claude and Gemini websites can be added too: Settings, Bring chats from websites. Press Get my data, ask the service for your file, and download it. Pebbles adds it by itself.

![Searching all chats](docs/search.png)

## Install

1. Download [Pebbles-Setup.exe](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe) and open it. It needs no administrator rights.
2. Windows may show "Windows protected your PC", because the app is not signed yet. Choose More info, then Run anyway. [SHA256SUMS.txt](https://github.com/sambhav2405/pebbles/releases/latest/download/SHA256SUMS.txt) lets you check the file first.
3. In Pebbles, open Settings and press Connect next to your AI app. Restart that app and ask: "Use Pebbles. What was I working on?"

Windows 10 (1809) or newer, 64-bit. The full guide is in [START HERE.md](<START HERE.md>).

## What it does

- **Search** every chat, in English, Hindi and other languages.
- **Search by meaning** (optional): finds chats about the same thing even when the words differ. A free model of 123 MB is downloaded once and runs on your PC. It knows English, Hindi and many other languages, but Hindi written in English letters only a little.
- **Continue a chat** in Claude Code, Codex or on its website with one click, or copy what another AI needs to carry on.
- **Commits:** a chat shows the Git commits made during it, and an AI app can ask which chat led to a commit.
- **Summaries and your About text:** short and sweet, very long, or any number of words, for LinkedIn, GitHub, a website or your AI apps. Written by your own Claude Code or a local Ollama model, only when you click. Without either, copy the request into any AI.
- **Projects** are found from your folders. Rename or join them when Pebbles gets it wrong.
- **Vault:** keys and passwords that Pebbles recognises are taken out of the text and kept encrypted, behind your Windows PIN, face or fingerprint. AI apps cannot read it.
- **Team:** two people can share one project's chats through a private GitHub repository, even if one uses Claude and the other Codex. Invite them by GitHub name, they press Join in their Pebbles. You see exactly what is sent.
- **Accounts:** see what your public GitHub repositories are missing, create private ones, and read your LinkedIn data file.

![Sharing one project with a teammate](docs/team.png)
![Writing an About text](docs/about.png)
![A map of your projects](docs/map.png)

All pictures show made-up chats.

## Privacy

There is no Pebbles server, account or tracking. A connected AI app sends what it reads to its own company. No tool recognises every secret, so look before you share. Details: [PRIVACY.md](PRIVACY.md).

## Licence

Pebbles is free to use, at home and at work. It is not open source: you may not sell it, change it or publish it as your own. See the [licence](LICENSE). Copyright (c) 2026 Sambhav Jain.

The download also contains software by other people, see [THIRD-PARTY.md](THIRD-PARTY.md). Found a problem? [Open an issue](https://github.com/sambhav2405/pebbles/issues), without private chats or keys.
