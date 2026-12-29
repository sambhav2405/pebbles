# Security

**Found a hole?** Please report it privately: open the [Security tab](https://github.com/sambhav2405/pebbles/security) and press **Report a vulnerability**. Do not write it in a public issue, and use made-up chats and keys in your example. Pebbles is made by one person in their free time, so there is no promised answer time and no reward.

Only the newest version gets fixes.

## What protects you, and what does not

| Protected | Not protected |
|---|---|
| Personal chats and the vault are encrypted for your Windows account | A program that runs as you can use the same account |
| A new AI app sees only technical chats | An app gives its own name, so this is for honest apps, not a wall against harmful ones |
| Known kinds of keys and passwords are taken out of the text | No program recognises every secret |
| Team data is encrypted before it leaves the PC | Whoever has the team code can read it |
| The original chat files are never changed | They stay readable on the disk, as the AI app left them |

On macOS and Linux the key is a file that only your user account may read. That is weaker than on Windows.
The downloads are not signed with a paid certificate yet. Compare them with `SHA256SUMS.txt` on the release page.
