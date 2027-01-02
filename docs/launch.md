# I asked in Hindi on my phone. Where did that answer go?

A useful answer is easy to lose when the question starts in ChatGPT on Android, the code changes in an IDE, and the next debugging session starts in Claude Code. I wanted to find one decision without sending a new assistant an entire archive.

That is the problem behind Pebbles, a desktop app for Windows, Mac and Linux that indexes conversations on your own computer. The source is available under AGPL-3.0.

## Try the handoff

Create a demo project called CampusBee. Ask a question about its login flow, then bring the conversation into Pebbles using a [provider export](phone.md). Search for “कैंपस बी”. Before asking another assistant to edit code, have it check the current project and branch through MCP. Inspect the returned context before using it.

## What I tested

The web import test builds synthetic archives, exercises duplicate imports and searches across scripts, and tries a damaged record. On one Windows laptop, 1,500 synthetic chats imported in 24 seconds. That is a single local run. Real archives vary in size and content. [Read the test](../tests/web.py) and [repeat it](../CONTRIBUTING.md).

## What stays private?

The searchable database lives on your computer. When you connect an AI service or share a team project, the selected information may leave it. Secret detection can miss sensitive material. [Review the data flow](../PRIVACY.md) before connecting a real account.

## Help improve the next version

A useful first contribution is a tiny synthetic export in a language or format Pebbles misreads. Include what you searched for and which result should come first. Please keep real conversations, access tokens and personal screenshots out of issues.
