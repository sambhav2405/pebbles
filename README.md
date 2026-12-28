# Pebbles

Find an old ChatGPT answer in Hindi, pick up a Codex task in Claude Code, or check which Git branch an agent is about to edit. Pebbles keeps the searchable history on your Windows PC.

[Build and test](CONTRIBUTING.md) · [Import phone chats](docs/phone.md) · [Why I built Pebbles](docs/launch.md) · [Privacy](PRIVACY.md)

**Source snapshot 2.24.0** includes [encrypted Android USB transfer](docs/phone.md), optional private web imports and compact find_evidence results. LAN sync is disabled. The installer below may be an earlier release. Check the release tag before comparing behavior.

Pebbles reads the chats that Claude Code, Codex, Antigravity and the ChatGPT app already save on your PC. You can search them all in one place, and any AI app that supports MCP can look up what you did before. Search forgives wrong spelling, a missing space, and Hindi letters for an English name. Switch AI apps without explaining yourself again.

Chats on the ChatGPT, Claude and Gemini websites can be added too: Settings, Bring chats from websites. Press Get my data, ask the service for your file, and download it. Pebbles adds it by itself. The optional browser extension collects supported conversations you open in that browser. Chats seen only in a phone app need another export.

![Searching all chats](docs/search.png)

## Install

1. Download [Pebbles-Setup.exe](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe) and open it. It needs no administrator rights.
2. Windows may flag an unsigned installer. Keep system protections enabled and build from source if the download is blocked. [SHA256SUMS.txt](https://github.com/sambhav2405/pebbles/releases/latest/download/SHA256SUMS.txt) lets you check the file first.
3. In Pebbles, open Settings and press Connect next to your AI app. Restart that app and ask: "Use Pebbles. What was I working on?"

Windows 10 (1809) or newer, 64-bit. The full guide is in [START HERE.md](<START HERE.md>).

## What it does

- **Ask** your own chats anything in English, Hindi or Hinglish. The local AI joins the chats that fit, weighs what disagrees and names the chats it used. It also answers general questions and says when an answer is not from your chats.
- **Projects and topics:** chats without a project get a topic such as Study and exams, Java help or Images and video. The local AI checks the ones that words alone cannot place. A chat you moved stays where you put it.
- **About you:** the local AI joins what it learned from all your chats into one dated profile, sorted by study, work and project.
- **Search** every chat, in English, Hindi and other languages.
- **One button to start:** Set up answers on the Ask page gets everything Ask needs for this PC. Without a graphics card a smaller model answers on the processor, more slowly.
- **What Pebbles has:** the Ask page shows for each AI app how many chats are there, from which day to which day, and which months are empty. Questions like "how old are my Gemini chats" or "which coding language do I use" are counted, not guessed.
- **Search by meaning** (optional): finds chats about the same thing even when the words differ. A free model of 123 MB is downloaded once and runs on your PC. It knows English, Hindi and many other languages, but Hindi written in English letters only a little.
- **Continue a chat** in Claude Code, Codex or on its website with one click, or copy what another AI needs to carry on.
- **Commits:** a chat shows the Git commits made during it, and an AI app can ask which chat led to a commit.
- **Summaries and your About text:** short and sweet, very long, or any number of words, for LinkedIn, GitHub, a website or your AI apps. The About text is written only by a local AI on your PC. Summaries use it too, or your own Claude Code if you have no local AI. Only when you click. Without either, copy the request into any AI.
- **Projects** are found from your folders. Rename or join them when Pebbles gets it wrong.
- **Who can read what:** chats are sorted into technical, professional, study and personal. Each AI app gets only the parts you tick, and a new app starts with technical. Personal chats are encrypted, and you see what each app read.
- **Local AI** (optional): a free model corrects that sorting and notes facts worth remembering, on your PC. Pebbles looks at your PC and suggests Qwen3.5 2B, 4B or 9B. You can also use your own .gguf file or Ollama. With no graphics card it runs on the processor, more slowly, and reads recent chats only. For NVIDIA cards there is an optional engine that keeps its speed while other programs use the card. It runs at a time you set, with a shortcut, or when you press the button. You see what it has learned, and a reading that was cut short goes on the next time.
- **Saved at once:** new messages from Claude Code, Codex and Antigravity arrive within seconds while Pebbles is open.
- **Browser chats saved automatically:** the extension in the app folder saves questions and answers from ChatGPT, Claude, Gemini, AI Studio, DeepSeek, Perplexity, Grok and Copilot while you chat. Settings, Save browser chats automatically, Set up. It is not in the Chrome store, so you turn on Developer mode once. Open an old chat and Pebbles adds only what it does not have yet. Turn single sites off in its menu.
- **New versions:** Pebbles tells you when there is one. You decide when to install it.
- **Task and result without AI:** each chat shows what you asked for and how it ended, taken from its own words.
- **Vault:** keys and passwords that Pebbles recognises are taken out of the text and kept encrypted, behind your Windows PIN, face or fingerprint. AI apps cannot read it.
- **Team:** share a project's AI chats with a friend, even if one uses Claude and the other Antigravity. Press New project, write its name and your friend's GitHub name, and send them the invitation. Pebbles makes a private GitHub repository for each project, and new chats come and go by themselves. You can also send one single chat or a message, see how many chats came from which AI app, and open each one to read the chat, the files the AI changed and how it thought. Everything is encrypted before it reaches GitHub. Your AI apps can ask Pebbles what your team did just now.
- **Live teams, if you like:** connect a free Cloudflare account once, and messages and new chats reach your friends at once, even if your PC is off later. They need no Cloudflare account.
- **Code on GitHub:** save a project, get what your team sent, look back and change branches with one press, or let Pebbles do it by itself.
- **Accounts:** see what your public GitHub repositories are missing, create private ones, and read your LinkedIn data file.

![Sharing one project with a teammate](docs/team.png)
![Choosing what each AI app may read](docs/privacy.png)
![Asking your own chats](docs/ask.png)
![What Pebbles learned about you](docs/about.png)
![A map of your projects](docs/map.png)

All pictures show made-up chats.

## Privacy

There is no Pebbles server, account or tracking. A connected AI app sends what it reads to its own company. No tool recognises every secret, so look before you share. Details: [PRIVACY.md](PRIVACY.md).

## Licence

Copyright 2026 Sambhav Jain. Source in this revision is available under the [Apache License 2.0](LICENSE). Earlier downloads retain their accompanying terms. Third-party components keep their own licenses.

The download also contains software by other people, see [THIRD-PARTY.md](THIRD-PARTY.md). Found a problem? [Open an issue](https://github.com/sambhav2405/pebbles/issues), without private chats or keys.
