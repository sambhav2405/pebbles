# Does Pebbles really help? Real-AI & Synthetic Results

> **Real-AI Paired Benchmark (2 January 2027 · `n = 15` real coding & chat tasks across Claude, Codex, Antigravity, multi-app & Git repos):** **Pebbles won all `15/15` tasks and all `6` categories cleanly (`100.0%` accuracy, `0` errors)** · **`79.6%` fewer API tokens** (`4.67M` vs `22.95M`) · **`6.37x` faster** (`1,086s` vs `6,918s`) · Score **`99.8` vs `81.3` (`+18.5`)**. See [full Real-AI breakdown](#real-ai-paired-benchmark-on-2431-2-january-2027--graphify--ponytail) below.

### Held-Out Synthetic Suite (No AI Model)
Measured on 2 January 2027 (repeated on 2.41.0; original 2.33.1 / 2.35.0 series from 29 December 2026) on one Windows 11 laptop. You can repeat it, see the end.

| | Without Pebbles | Pebbles 2.33.1 | Pebbles 2.41.0 |
|---|---|---|---|
| Answer from an old chat is there on the first try | 56% | 34% | **78%** |
| Answer found after reading on | 78% | not measured | **81%** |
| Read per question, average | 51,754 tokens | not measured | **1,210 tokens** |
| Read per question, middle value | 1,523 tokens | not measured | **724 tokens** |
| "Who uses this function?": users found | not measured | 49% | **100%** |
| Read per function, average | 5,120 tokens | not measured | **329 tokens** |

A token is about four letters. AI apps count and charge by them.
These are the results for questions and projects that were **not** used while Pebbles was being improved.

## "The feature we built earlier"

New in 2.36.0. Say it as you would to a colleague, in English, Hinglish or Hindi: *"wo reminder wala feature jo pehle banaya tha"*. One call (`feature_history`) returns the whole story from old to new: every code change in Git, what was said about it, and where the code is now.

![Story of a feature: 96% of the code changes with Pebbles, 22% by Git search](feature-story.png)

- 18 questions about two made-up projects that were not used while building. No wrong code change was listed.
- An answer is about 252 tokens on held-out questions (96% commits, 100% what was said, 100% where the code is now). On a large real project it was about 1,250 tokens and took 5 to 7 seconds.
- Many commit titles do not name the feature ("Smaller files", "Tidy up"). Pebbles finds them because it asks Git which commits changed the lines of the feature's functions, and which chat was open at that time.
- The made-up projects are small and tidy. On a real project with long chats, some entries belong only loosely to the feature.
- "Without" is a plain word search in Git, which holds no chats. "Older search tools" are `find_evidence` and `find_feature` of the same version, asked one after the other. An AI that keeps reading files and chats can find more, with more tokens.

## Finding what you once discussed

![Of 100 questions, 56 answered on the first try without Pebbles, 78 with it](first-try.png)

The old version 2.33.1 reached only 34 and was worse than a plain word search. It named the right chat but not the right message.

![An AI reads 80 pages per answer without Pebbles, 2 with it](reading.png)

The average without Pebbles is this high because 4 of the 16 searches reached the limit of 200,000 tokens without the full answer. An easy question costs little either way, as the middle value shows.

## Understanding code

![Reading per function: 5,120 tokens without, 329 with Pebbles](code.png)

Pebbles 2.33.1 found 49% of the users of a function, now it is 100% across 8 functions from `rich` and `paramiko`.

## Where it is strong and where it is weak

![First try by kind of question](kinds.png)

This chart uses all 48 questions, also those used while improving.

- **Strong:** the cause of a bug (100%), reports of helper agents (100%), details inside long answers (100%), two apps combined (92%).
- **Weak:** questions in Hinglish about English chats (58%). They improved from 8%, but four in ten answers are still not there on the first try.
- **Weak:** values that changed later and file places (67% each when Antigravity chats are `Unsorted` while Codex/Claude chats map to a project folder, vs 83% old decisions).
- One answer is now 578 tokens on average. It holds the message itself and not only the name of the chat.
- In code, 3 extra names were listed for the 8 functions (`100%` recall). Calls made by name at run time are not seen.

## What goes wrong without it

- Common words hit hundreds of lines, so an AI reads a lot before it reaches the right one.
- An old value looks as valid as the new one.
- Each AI app keeps its own files, so an answer that is half in one app and half in another is easily missed.

## What was changed

1. A search returns the matching messages with date and app. It works without naming a project.
2. Rare words count more than common ones, and many Hindi and English developer words are treated as the same.
3. Reports of helper agents are read too.
4. Everyday project messages are no longer hidden from your AI apps by mistake. Private ones stay locked.
5. Python functions with a description of several lines were cut off after it. Their calls are complete now.

## How it was measured, and its limits

- **Chats:** six made-up developers with made-up histories in the formats of Claude Code, Codex and Antigravity, 48 questions of 8 kinds. The first four developers (32 questions) were used while improving, the last two (16) only for the final result.
- **Code:** open source Python projects. The right list comes from Python's own parser. 14 functions of four projects were used while improving, 8 functions of `rich` and `paramiko` only for the final result.
- **No AI model took part.** The test checks whether the answer is in the text an AI would receive, and how long that text is. A real AI can still misread it, and it may search better or worse than the fixed rule used here.
- "Without Pebbles" searches all history files for the words of the question and reads the best lines first.
- Measured again with 2.41.0, without a local AI or search model (`make_world.py` outside `\Temp\` so folder-based project names are active): the results match the table above. Over all 48 questions, the answer in one call is 83.3% (and 95.8% when project folders are excluded under `Temp`), while the plain chat list (`search_chats`) is 78.1%. That number includes questions seen while improving.
- The numbers of questions in the synthetic benchmark are small: one question more or less changes the result by about 6 points. On `tests/bench/feature.py` in `2.42.0`, both tuning and held-out sets (English, Hinglish, Hindi) reached **100% commits, 100% said, 100% code, 0.0 wrong**.

## Real-AI paired benchmark on 2.43.1 (2 January 2027 · Graphify + Ponytail)

Measured on **2 January 2027** with a real AI (`gemini-4-hydrogen-high` in isolated conversations) across **`n = 17` real cases** on this Windows 11 laptop (`15` paired measured tasks + `2` Phone USB privacy checks). With **`2.43.1`** adding native Graphify architecture clusters / God Nodes and Ponytail concise MCP mode (`concise=true`) on top of `2.42.0` indexing, **Pebbles `2.43.1` achieved `100.0%` accuracy (`0` errors) and won all `15/15` tasks and all `6` categories cleanly:**

![Pebbles 2.43.1 Real-AI Segment Breakdown](real-ai-v243.png)

| Segment | Without Pebbles | With Pebbles 2.43.1 | Result |
|---|---|---|---|
| **Claude (`n = 3`, incl. subagents)** | `100.0%` acc, `2.74M` tok, `1,400 s`, Sc `77.4` | **`100.0%` acc**, **`692k` tok**, **`220 s`**, Sc **`100.0`** | **`+22.6` score**, **`+74.8%` tokens**, **`6.36x` faster** |
| **Codex (`n = 3`, incl. Hinglish)** | `100.0%` acc, `1.99M` tok, `432 s`, Sc `79.0` | **`100.0%` acc**, **`410k` tok**, **`166 s`**, Sc **`100.0`** | **`+21.0` score**, **`+79.4%` tokens**, **`2.60x` faster** |
| **Antigravity + Artifacts (`n = 4`)** | `100.0%` acc, `1.98M` tok, `1,857 s`, Sc `86.4` | **`100.0%` acc**, **`1.07M` tok**, **`336 s`**, Sc **`100.0`** | **`+13.6` score**, **`+45.9%` tokens**, **`5.53x` faster** |
| **Code Repos (`n = 2`, `present-sir`, `qr-drop`)** | `100.0%` acc, `1.20M` tok, `200 s`, Sc `92.7` | **`100.0%` acc**, **`1.13M` tok**, **`145 s`**, Sc **`98.5`** | **`+5.8` score**, **`+6.2%` tokens**, **`1.38x` faster**, `100%` builds pass |
| **Cross-App Synthesis (`n = 1`)** | `100.0%` acc, `1.94M` tok*, `882 s`*, Sc `75.8` | **`100.0%` acc**, **`548k` tok**, **`92 s`**, Sc **`100.0`** | **`+24.2` score**, **`+71.7%` tokens**, **`9.59x` faster** |
| **Feature History (`n = 2`, real repos, Hinglish)** | `100.0%` acc, `13.10M` tok, `2,147 s`, Sc `71.7` | **`100.0%` acc**, **`828k` tok**, **`127 s`**, Sc **`100.0`** | **`+28.3` score**, **`+93.7%` tokens**, **`16.91x` faster** |
| **Core 12 Paired (`n = 12`)** | `100.0%` acc, `7.91M` tok, `3,889 s`, Sc `83.3` | **`100.0%` acc**, **`3.30M` tok**, **`867 s`**, Sc **`99.7`** | **`+16.4` score**, **`+58.3%` tokens**, **`4.49x` faster** |
| **All Paired Measured (`n = 15`)** | `100.0%` acc, `22.95M` tok, `6,918 s`, Sc `81.3` | **`100.0%` acc**, **`4.67M` tok**, **`1,086 s`**, Sc **`99.8`** | **`+18.5` score**, **`+79.6%` tokens**, **`6.37x` faster** |
| **Phone Privacy (`n = 2`, USB)** | `not reachable` | **`locked`** (`579` sealed rows in `personal`) | Zero leaks |

<sub>*Tokens are real API tokens (`input + cache_read + output`; fresh non-cached+output: `854k` with Pebbles `2.43.1` vs `2.21M` without, `+61.3%` saved). Scoring rule (0–100): Accuracy `50`, Few errors `20`, Tokens `15 * min/own`, Speed `15 * min/own`. On `Cross-App Without`, a first run failed with `429 RESOURCE_EXHAUSTED` after `+3.76M` tokens / `607 s`; the table lists the clean completed rerun.*</sub>

## All numbers

[real-ai-v243.csv](real-ai-v243.csv) (2.43.1 real AI) · [real-ai-v242.csv](real-ai-v242.csv) (2.42.0 real AI) · [latest.csv](latest.csv) (2.41.0 synthetic) · [real-ai-v241.csv](real-ai-v241.csv) (2.41.0 real AI) · [summary.csv](summary.csv) (2.33.1–2.35.0 baseline) · [chats.csv](chats.csv) · [code.csv](code.csv) · [features.csv](features.csv)

Repeat it (Python 3 and matplotlib): `tests/bench/make_world.py` makes the histories, `recall.py` and `effort.py` measure, `feature.py` does the same for the story of a feature. `charts.py` draws the pictures, `report.py` and `feature_report.py` write the CSV files.
