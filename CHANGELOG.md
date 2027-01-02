# What is new

## 2.43.3, 2 January 2027
- **Cross-module `find_feature` slicing + cleaner README showcase:** Round-robin code slicing across top-level repo modules (`laptop/`, `android/`, etc.) so cross-platform projects get full context in a single MCP call; top-of-page Real-AI `15/15` win showcase.

## 2.43.1 – 2.43.2, 2 January 2027
- **Native Graphify architecture clusters & God Nodes:** `get_repo_map` now groups files into architecture module clusters, surfaces cross-module flow counts and top hub symbols (**God Nodes**), and `trace_calls` tags wide hubs so AI agents locate exact targets in one call.
- **Native Ponytail concise MCP discipline:** `read_chat` supports `concise=true` (structured summary + files changed + commits + `[code]`-stripped turns under ~5k chars) and tolerates `chat_id` / `project_id` / `folder` / `file_path` aliases; real-AI tokens dropped **79.6%** (`4.67M` vs `22.95M` without Pebbles, winning **15/15** paired tasks with `100%` accuracy and **6.37x** speed).
- **Clearer App UI & Features Overview:** Split sidebar navigation into **MAIN** (`Ask`, `Chats`, `Projects`, `Map`) vs **TOOLS** (`About you`, `Team`, `Vault`), shortened noisy button labels/descriptions, added visual **Features Overview** graphic & updated interactive showcase.

## 2.42.0, 2 January 2027
- **Antigravity plans, checklists, artifacts, and tool steps are now searchable:** Pebbles indexes all top-level `brain/*.md` artifacts (`task.md`, `implementation_plan.md`, `walkthrough.md`, custom plans), recovers out-of-order timestamp sections safely while keeping `personal` chats locked, captures file read/search steps for the past 30 days, and includes media in `scratch/` and artifact subdirs.
- **Better code navigation with fewer tokens:** `CodeGraph` and `CodeMap` now extract inline `<script>` JS functions inside `.html`/`.htm` files and single-line C# `=>` methods; `search_code` prioritizes source files and shows the enclosing `[FunctionName]`; `trace_calls` supports `include_code=true`.
- **Stronger `feature_history`:** improved English stem matching (`polling`↔`poll`, `notifications`↔`notif`) and automatic cross-project linking via `cwd` / Git repo roots.

## 2.41.0, 30 December 2026
- **Moved your chats? Add the folder yourself.** Settings, AI apps, Add a chat folder. It works for Claude Code, Codex and Antigravity on Windows, Mac and Linux. Pebbles only reads there, and new chats in it are saved like the others.

## 2.40.0, 29 December 2026
- **One chat about two apps:** Pebbles now knows which part belongs to which app. An AI that asks about one gets only that part, also when the chat belongs to the other project. Name the app when you switch, so it can tell.
- **Mac and Linux catch up with Windows:** a keyboard shortcut that works in every program, setting up a live team server, installing updates by itself, and chats from an Android phone (tested on Linux).
- **Personal chats are encrypted on Mac and Linux too.** Before, only file permissions protected them there.
- Opening Pebbles a second time on Mac and Linux brings the open window to the front.
- Backups: a copy that would be the same as the last one is not kept twice, and never more than three are kept.
- Ask: the microphone button is a symbol now.

## 2.39.0, 29 December 2026
- **Your phone on somebody else's PC:** their Pebbles still cannot read your chats, and now it is also hard to pair by mistake. Pairing needs the phone's screen lock, and phone and PC show the same eight digits to compare.
- The phone app warns when a different PC wants your chats, and **Remove this PC** stops collecting.
- New pictures for the test results, measured again without any AI model.

## 2.38.0, 29 December 2026
- **Mac and Linux look and work like Windows:** Ask, Chats, Projects, Map, Code map, About you, Team, Vault, User guide and Settings are all there. The vault opens with your own password.
- **Written answers on Mac and Linux:** the free local AI can be set up in the app (Mac with Apple chip, and Linux). Macs with an Intel chip can use Ollama.
- **Less to read:** shorter texts on almost every page.
- Vault: opening the list no longer saves keys again that did not change.

## 2.37.1, 29 December 2026
- **"The feature we built earlier":** ask your AI like that, in English, Hinglish or Hindi. It gets every code change, what was said about it and where the code is now.
- **macOS and Linux:** a first version with chats, search, projects and the connection to AI apps.
- **Calmer app:** fewer buttons at once, plain words, a short user guide, and setup steps on the first start.
- Answers about earlier chats come back in one call and hold the message itself.
- Better chat list when you type a whole question.
- Gemini CLI, Windsurf and VS Code can be connected with one click.
- AI answers that arrive alone are kept, and so are Antigravity chats that start with only a picture. Everyday project messages are no longer locked by mistake.
- The licence is now AGPL-3.0. Earlier versions stay under Apache-2.0.

## 2.32 to 2.35
Only on GitHub as code: the code map, `find_feature`, `trace_calls`, reports of helper agents, long messages in parts.

## 2.30.0, 28 December 2026
Android app over USB, setup file for Windows without administrator rights. All older versions: [Releases](https://github.com/sambhav2405/pebbles/releases).
