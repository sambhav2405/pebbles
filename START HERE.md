# Pebbles: start here

> **Full visual User Guide & Direct Downloads (v2.29.0 Desktop + v3.6 Android):** [docs/USER_GUIDE.md](docs/USER_GUIDE.md) · [Latest Releases](https://github.com/sambhav2405/pebbles/releases/latest)

Pebbles collects the AI chats already on this PC (Claude Code, Codex, Antigravity, ChatGPT app) so you can search them, and so any new AI app can know your work. Everything stays on this PC unless you share it.

Chats on the ChatGPT, Claude and Gemini websites can be added too: Settings, Website chats, Bring chats from websites. Press Get my data, ask the service for your file, and download it. Pebbles adds it by itself.

To save new browser chats without any file: Settings, Website chats, Save browser chats automatically, press Set up next to your browser. Turn on Developer mode, press Load unpacked, paste the folder Pebbles copied for you. You do this once in each browser. The browser may remind you that developer mode is on; keep the extension.

## 1. Open it
1. Run `Pebbles-Setup.exe`. It needs no administrator rights and nothing else to install. Then open Pebbles from the Start menu.
2. Windows may say "Windows protected your PC", because the app is not signed yet. If you got the file directly from the person you trust, choose More info, then Run anyway.
3. Write your name and choose how AI should reply to you. The first read takes about a minute.

## 2. Connect your AI apps
Settings, AI apps, Connect. Then restart that AI app and ask it: "Use Pebbles. Who am I and what was I working on?"

## 3. Work on one project with a friend
You both need Pebbles and a free GitHub account. Nothing else.

**You**
1. Open Team, choose the project or press New project, write your friend's GitHub name and press Invite. Pebbles makes a private repository for the two of you.
2. Press Copy a message for them, and send it directly, not through GitHub. It holds the team code that opens your chats.
3. Look at the chats on the right and untick what you do not want to share. Click a chat to see exactly what will be sent. Then press Sync now.

**Your friend**
1. Open Team, press "I was invited" and sign in to GitHub in the browser. Then press Join and enter the team code. Your chats arrive, and nothing of theirs is sent yet.
2. Check the list on the right, then press Sync now to share theirs.

If your friend calls the project something else, they choose it under Project before pressing Sync now. After the first Sync now, Pebbles keeps both sides in sync by itself, about once a minute, while it is open or minimized. New chats in that project are sent too; untick this if you want to choose each time. Settings, This app, Start with Windows keeps it running.

Team shares chats. Your code has its own button: open the project under Projects and press Code on GitHub. Pebbles makes a private repository if there is none, and can save and get by itself. Keys, very large files and folders like node_modules stay on your PC.

For messages that arrive at once, one of you opens Settings, Accounts and presses Connect Cloudflare. Your browser opens, sign in and press Authorize. It is free, and the others need no Cloudflare account. Without it, everything goes through GitHub a little slower. If this PC knows several GitHub accounts, Pebbles asks which one to use.

If the code or a teammate's PC falls into the wrong hands, press Make a new code under More options, then Sync now, and send the new code. What was already copied cannot be taken back. Everybody in the team needs Pebbles 2.9 or newer.

Your friend's AI can now answer "What did you change in login, and why?" from your chats. Pebbles shares chats, on a separate branch named `pebbles-sync`. Your code still goes through Git as usual, with your own branches.

## 4. Your GitHub and LinkedIn
Open Settings, Accounts.
- **GitHub:** press Connect GitHub. You see all your repositories and what each public one is missing. New repository makes one (private unless you change it) and can invite a teammate. Use for Team puts a private repository into the Team page.
- **LinkedIn:** LinkedIn does not let apps read your old posts, so press Ask LinkedIn for it, request the larger archive, and open the .zip here when it arrives.
- **Improve both profiles:** press Copy review for my AI and paste it into any AI. A connected AI app can also do it if you ask: "Use Pebbles and review my public profiles." Pebbles never posts anything.

## 5. Write your About text
Open About you, Write a text. Choose how many words (or type any number), the style, where it will be used and the language, then press Write it. The local AI you chose in Settings writes it, on your PC. Otherwise press Copy the request and paste it into any AI. Read it before you publish it.

## 6. Find chats by meaning
Settings, Local AI, Search by meaning, Get it. It downloads 123 MB once, then learns your chats in the background, which can take half an hour the first time. You can keep working, and it goes on where it was.

## 7. Ask your own chats
The quick way: open Ask and press Set up answers. It gets the search model and the free AI that fits this PC, once. The single steps are below.

Settings, Local AI shows which free model fits this PC. Press Get it, then Read new chats now. It reads on the graphics card, or more slowly on the processor if there is none. To see how much of each AI app is there and from when, press What Pebbles has on the Ask page. Then open Ask and type a question, like "When is my exam?". About you shows what it has learned from all your chats.

## Good to know
- Public repositories are refused.
- Keys and passwords that Pebbles recognises are hidden before anything is shared. No tool finds every secret, so look at the preview.
- Unticking a chat removes it for your friend at the next sync, but Git keeps older versions in its history.
- The Vault opens with your Windows PIN, face or fingerprint. AI apps cannot read it.
- Uninstalling keeps your data. The Store version is different: Windows removes its data with the app.
- Your data is in `%LOCALAPPDATA%\Pebbles`. Never send that folder to anyone.
