# User guide

[Install](#install) · [First five minutes](#the-first-five-minutes) · [Talk to your AI](#let-your-ai-use-it) · [Search and Ask](#search-and-ask) · [Website chats](#website-chats) · [Phone](#android-phone) · [Code map](#code-map) · [Privacy](#who-can-read-what) · [Team](#team) · [Problems](#when-something-does-not-work)

## Install

Download the file for your computer from the [front page](../README.md#install). No other program is needed.

- **Windows:** open `Pebbles-Setup.exe`. It needs no administrator password.
- **Mac:** open the file, drag Pebbles to Applications, then open it. If macOS blocks it, go to System Settings, Privacy & Security and press Open Anyway.
- **Linux:** open `Pebbles-Linux.deb`, or unpack `Pebbles-Linux.tar.gz` and start `pebbles`.

## The first five minutes

1. Pebbles looks for AI chats on your computer. The first time can take a few minutes.
2. A small window shows the **setup steps**. Each one is optional. You find it again under Settings, This app.
3. Type a word you remember into the search box.

## Let your AI use it

1. Open **Settings, AI apps** and press **Connect**.
2. Restart that AI app once.
3. Talk as usual. Some sentences that work well:

- "Use Pebbles. What was I working on last week?"
- "The login feature we built earlier: show me every change and why."
- "Why did we stop using Redis?"
- "Find everything that belongs to the payment page before you change it."
- "जो reminder वाला feature पहले बनाया था, उसके सारे updates बताओ।"

**What happens then?** The AI app starts Pebbles on your computer and sends your question to it. Pebbles searches your chats, your Git history and your code, and gives back a short answer with dates. The AI writes its reply from that.

**If the AI does not look by itself,** begin with "Use Pebbles". An AI decides on its own which tools it uses.

**Websites such as ChatGPT or Gemini** cannot ask Pebbles. Open a chat in Pebbles, press **Copy for another AI** and paste it there.

## Search and Ask

- **Chats:** type words in English, Hindi or Hinglish. Spelling mistakes are fine. You can also type a whole question.
- **Search by meaning:** Settings, Local AI. A free model of 123 MB finds chats even when you use other words.
- **Ask:** shows the parts of your chats that fit. On Windows you can also choose a free model once, which writes the answer on your PC and shows the chats it used. It can be wrong, so check the source.
- **Projects:** chats are sorted by the folder they were written in. **Copy brief for another AI** copies the state of a project.
- **Map** *(Windows)*: all projects and chats as a picture.

## Website chats

**New chats:** Settings, Website chats, **Set up** next to your browser. Turn on Developer mode, press **Load unpacked** and choose the folder that Pebbles copied. The extension reads only the open chat on ChatGPT, Claude, Gemini, AI Studio, DeepSeek, Perplexity, Grok, Copilot, Meta AI, and in WhatsApp Web only the chat with Meta AI.

**Old chats:** ask the service for your data. When the file is in your Downloads folder, Pebbles adds it by itself.

| Service | Where |
|---|---|
| ChatGPT | Settings, Data controls, Export data |
| Claude | Settings, Privacy, Export data |
| Gemini | [Google Takeout](https://takeout.google.com/), My Activity, only Gemini Apps |

## Android phone

*Windows only.* Install [Pebbles-Android.apk](https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Android.apk), connect the USB cable and press **Pair phone** under Settings, Website chats. The app has no permission to use the internet. [All steps](phone.md)

**Your phone on somebody else's PC:** their Pebbles cannot read your chats. They are locked for the one PC you paired. Pairing another PC needs your phone's screen lock, and both screens show the same eight digits. [More](phone.md#what-happens-if-i-plug-my-phone-into-somebody-elses-pc)

Android does not let one app read the closed chats of another. So Pebbles can take what you share with it, what is on the screen while you turned reading on, or a data file.

## Code map

*Windows only.* Projects, choose a project, **Code map**. Nothing leaves the PC and the code is not run.

- **Map:** every function is a dot. Point at one to see who calls it (blue) and what it calls (orange).
- **Flow:** one function in the middle, its callers left, what it calls right.
- **Files:** folders and functions as a list.
- **Feature:** type a word such as `login` and choose **Show whole feature**. **Copy for AI** copies its files and lines.

![Flow](assets/screen-codemap-flow.png)

Connections marked *likely* are a guess. Calls made by name at run time are not seen.

## Who can read what

- A new AI app sees only **technical** chats. Open more under Settings, **Who can read what**. On Windows, personal chats and contacts ask for your PIN.
- You can lock single projects for an app. The page also lists what each app has read.
- Keys and passwords that Pebbles recognises go into the **Vault**. AI apps never get them. No program recognises every secret. Windows opens the vault with your PIN. On Mac and Linux you choose a vault password; nobody can open the vault without it.

More: [privacy policy](../PRIVACY.md) and [security](../SECURITY.md).

## Team

*Windows only.* Share the chats of one project with others through a private GitHub repository. Everything is encrypted with a team code first. Open **Team**, choose the project, invite your friend and send them the team code yourself. [Step by step](<../START HERE.md>)

## When something does not work

| Problem | Do this |
|---|---|
| The AI says it has no Pebbles | Restart the AI app completely. Then press Connect again. |
| An answer misses something | Name the project, or ask with a rare word from that time. |
| Website chats do not arrive | Reload the extension on the extensions page of your browser, then reload the chat. |
| It should start fresh | Settings, This app, **Restore a backup**. |
| Something else | Settings, This app, **Report a problem**. Do not write private things there. |

**New versions:** Pebbles looks once a day. Press **Update** when it tells you, or turn on **Install updates by itself**. On Mac and Linux, download the new file.

**Remove it:** uninstall the app, then delete its data folder: `%LOCALAPPDATA%\Pebbles` on Windows, `~/Library/Application Support/Pebbles` on a Mac, `~/.local/share/Pebbles` on Linux.
