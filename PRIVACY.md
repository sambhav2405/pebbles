# Privacy

Pebbles has no server, no account, no ads and no usage tracking. The people who make it cannot see your data.

**What it reads on your PC:** chat history files of Claude Code, Codex and Antigravity, the copy of recent chats that the ChatGPT app keeps for its search, notes saved by Claude Code, and files you choose yourself. It never changes the chat files. After you press Get my data for ChatGPT, Claude or Gemini, it also looks at new .zip files in your Downloads folder for 30 days, to find that export. In other .zip files it reads only the list of file names.

**What it keeps:** a searchable copy in your Windows user folder. Keys and passwords it recognises are taken out of the text and kept in a vault encrypted for your Windows account. No tool recognises every secret.

**When data leaves your PC**
- An AI app you connect can ask Pebbles for your profile, projects and chats. What it reads goes to the company behind that AI app, under that company's terms. The vault is never available to it.
- Team sync sends the chats you ticked, from one project, to the private Git repository you chose. Before that, Pebbles asks the repository's host whether it is public.
- Connecting GitHub reads your repositories from GitHub, using the sign-in Git keeps in Windows. Pebbles does not store it.
- Summarize and Write it send that chat, or your profile and project list, to the AI named on the screen: Claude Code on your own plan, or a model on this PC. Only when you click.
- Search by meaning downloads its model once from huggingface.co. Your chats are not sent.
- LinkedIn data is only read from the file you open.

**Removing it:** delete `%LOCALAPPDATA%\Pebbles`. The Microsoft Store version's data is removed when you uninstall it. Chats already shared stay in that Git repository's history.

Questions: open an issue in this repository. Do not put private data in it.
