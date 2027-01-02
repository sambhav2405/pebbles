# Does Pebbles really help? Real-AI & Code Results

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

## Token & Call-Graph Efficiency (Held-Out Synthetic & Open-Source Repos)

- **Reading Efficiency per Question:** **`1,210` tokens** average vs `51,754` tokens (`724` vs `1,523` median) — **`43x` less reading** on average ([reading.png](reading.png)).
- **Function Callers (`rich` & `paramiko`, 8 held-out Python functions):** **`100%` recall** of real callers in **`329` tokens** average vs `5,120` tokens without Pebbles ([code.png](code.png)).
- **Feature History (`English`, `Hinglish`, `Hindi`):** **`100%` commits, `100%` chat context, `100%` code locations** with `0` invented changes on held-out `tests/bench/feature.py` ([feature-story.png](feature-story.png)).
- **Reproducibility:** `tests/bench/make_world.py`, `recall.py`, `effort.py`, `feature.py`, `charts.py`, `report.py`, and `feature_report.py`.

![An AI reads 80 pages per answer without Pebbles, 2 with it](reading.png)
![Reading per function: 5,120 tokens without, 329 with Pebbles](code.png)
![Story of a feature: commits and chats with Pebbles](feature-story.png)

## All CSVs

[real-ai-v243.csv](real-ai-v243.csv) (2.43.1 real AI) · [real-ai-v242.csv](real-ai-v242.csv) (2.42.0 real AI) · [latest.csv](latest.csv) (synthetic held-out) · [real-ai-v241.csv](real-ai-v241.csv) (2.41.0 real AI) · [summary.csv](summary.csv) · [chats.csv](chats.csv) · [code.csv](code.csv) · [features.csv](features.csv)

Repeat it (Python 3 and matplotlib): `tests/bench/make_world.py` makes the histories, `recall.py` and `effort.py` measure, `feature.py` does the same for the story of a feature. `charts.py` draws the pictures, `report.py` and `feature_report.py` write the CSV files.
