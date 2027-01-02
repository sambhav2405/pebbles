# What is new

## 2.43.3, 2 January 2027
- **Native Graphify architecture clusters & God Nodes:** `get_repo_map` groups files into module clusters, surfaces cross-module dependency flows and top hub symbols (**God Nodes**), `find_feature` balances code slices round-robin across top-level modules, and `trace_calls` tags wide hubs so AI agents locate exact targets in a single call.
- **Native Ponytail concise MCP discipline:** `read_chat` supports `concise=true` (structured summary + changed files + commits + `[code]`-trimmed turns under ~5k chars) and tolerates `chat_id` / `project_id` / `folder` / `file_path` parameter aliases.
- **Real-AI Benchmark (`15/15` won):** **`100.0%` accuracy (`0` errors)**, **`79.6%` fewer API tokens** (`4.67M` vs `22.95M`), and **`6.37x` faster** (`1,086s` vs `6,918s`) across Claude, Codex, Antigravity, multi-app cross-synthesis, and `.NET` / `Kotlin` / `JS` repos ([full report](docs/benchmark/README.md)).
- **Clearer App UI & Features Overview:** Split sidebar navigation into **MAIN** (`Ask`, `Chats`, `Projects`, `Map`) vs **TOOLS** (`About you`, `Team`, `Vault`), streamlined button labels across Windows + macOS + Linux, and added a visual **Features Overview** graphic & updated interactive showcase (`https://sambhav2405.github.io/pebbles/`).

## 2.42.0, 2 January 2027
- **Antigravity plans, checklists, artifacts, and tool steps indexed:** Searchable `brain/*.md` artifacts (`task.md`, `implementation_plan.md`, `walkthrough.md`), chronological section recovery with `personal` privacy locks preserved, 30-day tool-step capture, inline `.html` `<script>` + C# `=>` extraction, and Hinglish/English stemming in `feature_history`.

Full release archive: [GitHub Releases](https://github.com/sambhav2405/pebbles/releases).
