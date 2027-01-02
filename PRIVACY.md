# Privacy policy

For Pebbles on Windows, macOS, Linux and Android, and for its browser extension. Valid from 29 December 2026. Pebbles is made by Sambhav Jain.

**In short:** your chats stay on your computer. We run no server for Pebbles, so we receive nothing: no account, no ads, no tracking, nothing to sell. Data leaves your computer only in the cases listed below, and you start each of them yourself, except the daily look for a new version, which you can turn off.

## The details

The makers of Pebbles run no server for it. It has no account, no ads and no usage tracking. The people who make it cannot see your data.

**What it reads on your PC:** chat history files of Claude Code, Codex and Antigravity, the copy of recent chats that the ChatGPT app keeps for its search, notes saved by Claude Code, and files you choose yourself. It never changes the chat files. After you press Get my data for ChatGPT, Claude or Gemini, it also looks at new .zip files in your Downloads folder for 30 days, to find that export. In other .zip files it reads only the list of file names.

**The browser extension**, if you set it up, reads the open chat on chatgpt.com, claude.ai, gemini.google.com, aistudio.google.com, chat.deepseek.com, www.perplexity.ai, grok.com, copilot.microsoft.com, meta.ai (and www.meta.ai), and in web.whatsapp.com only the chat with Meta AI, and no other site. It hands the text straight to Pebbles on this PC, without the internet and without an open port. Temporary chats and private windows are left out. On a page whose layout it does not know, it saves the visible text of the chat. You can turn off single sites or everything in its menu.

**What it keeps:** a searchable copy in your Windows user folder. Keys and passwords it recognises are taken out of the text and kept in a vault encrypted for your Windows account. No tool recognises every secret. Questions are sorted into technical, professional, study and personal. Personal ones are encrypted for your Windows account in this copy. The original files that AI apps keep on your PC stay as they are.

**When data leaves your PC**
- An AI app you connect can ask Pebbles for your profile, projects and chats. It gets only the parts you ticked for it under Settings, Who can read what, technical at first, and Pebbles lists what it read. An app says its own name, so this keeps honest apps in their lane; it is not a wall against a harmful program on your PC. What an app reads goes to the company behind it, under that company's terms. The vault is never available to it.
- Team sync sends the chats of the project you chose, the chats you sent one by one and the messages you wrote on the Team page to the private Git repository of that team. With each chat goes what the AI app noted about its work in the last 30 days: changed files with short before and after text, commands, and its notes on its thinking. Files that usually hold keys are named without their content, and personal chats keep no such notes. Everything is encrypted with your team code first, so GitHub or someone inside a GitHub account cannot read them without the code. Before sending, Pebbles asks the repository's host whether it is public. Send the code to your teammate directly, not through GitHub. After the first sync, new chats of that project are sent by themselves until you untick "Send and receive by itself" or leave the project. Your GitHub name and a public key of this PC travel along, encrypted, so a friend who once had your code gets the code of your next shared project without typing it. Chats can hold details about other people: share only what you may share.
- Connecting GitHub reads your repositories from GitHub, using the sign-in Git keeps in Windows. Pebbles does not store it. Inviting someone or making a new team project creates a private repository in your account, and Pebbles deletes it only when you ask and type its name.
- **Live teams**, only if someone in the team connected Cloudflare: the same chats, notes and messages also go through a small server in that person's own Cloudflare account, encrypted with the team code first. Cloudflare sees internet addresses, times, sizes and how many PCs are connected, not names or text. Pieces are deleted there after 30 days. Setting it up downloads Cloudflare's tool from registry.npmjs.org, and Node.js from nodejs.org if this PC has none. You sign in on Cloudflare's page in your browser; Pebbles signs that tool out again when the server is ready and keeps no access to the account. The server stays in the account until its owner deletes pebbles-relay there.
- **Code on GitHub**, only for a project where you press the button: Pebbles sends its files to your GitHub repository, not encrypted, like any code on GitHub. By itself only after you tick that for the project, and only to private repositories. Files that hold keys it recognises, files over 50 MB and folders that tools can make again are held back. No tool recognises every key.
- Summarize sends that chat to a model on this PC, or to Claude Code on your own plan if you have no local AI. The About text is written only by a model on this PC. Both only when you click.
- Search by meaning downloads its model once from huggingface.co. Your chats are not sent.
- The optional local AI is downloaded once from huggingface.co and github.com. It reads your chats on this PC only.
- Once a day Pebbles asks GitHub for the number of its newest version, so it can tell you about it. The update check sends public release requests without a GitHub token or chat content. GitHub sees the internet address of the connection. The separate notification and auto-install switches are under Settings, This app. Automatic installation starts off. When you press Update, it downloads the installer from GitHub and checks its fingerprint before opening it. The Microsoft Store version does neither; the Store updates it.
- Ask answers with a model on this PC. Your question and the chats it reads stay here. Personal chats are used only after you turn that on with your Windows PIN.
- LinkedIn data is only read from the file you open.

**On macOS and Linux** the copy is in `~/Library/Application Support/Pebbles` or `~/.local/share/Pebbles`. The key for locked parts is a file there that only your user account may read, which is weaker than the lock of Windows. Personal chats are encrypted with it. The vault is encrypted with a password only you know. If you forget it, nobody can open the vault.

**Android:** the app has no permission to use the internet. It sends encrypted chats to your own PC over the USB cable only. Another PC cannot read them. Pairing a different PC needs the screen lock of the phone.

**Your rights:** as we receive no data, there is nothing we could show, correct or delete for you. You do it yourself on your own computer. Pebbles is not made for children under 13.

**Changes** to this policy are listed in the [history of this file](https://github.com/sambhav2405/pebbles/commits/main/PRIVACY.md).

**Removing it:** delete `%LOCALAPPDATA%\Pebbles`, or the folder named above. The Microsoft Store version's data is removed when you uninstall it. Chats already shared stay in that Git repository's history.

**AI answers** are written by a model and can be wrong. Report a wrong or offensive one with Report this answer. It opens an empty public page on GitHub; Pebbles sends nothing by itself.

Questions: open an issue in this repository. Do not put private data in it.
