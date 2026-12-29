# Does Pebbles really help? Before, now, and without it

Measured on 29 December 2026 by the maker of Pebbles, on one Windows 11 laptop. You can repeat it, see the end.

| | Without Pebbles | Pebbles 2.33.1 | Pebbles 2.35.0 |
|---|---|---|---|
| Answer from an old chat is there on the first try | 56% | 34% | **84%** |
| Answer found after reading on | 78% | not measured | **88%** |
| Read per question, average | 51,350 tokens | not measured | **1,172 tokens** |
| Read per question, middle value | 1,475 tokens | not measured | **694 tokens** |
| "Who uses this function?": users found | not measured | 49% | **95%** |
| Read per function, average | 4,138 tokens | not measured | **166 tokens** |

A token is about four letters. AI apps count and charge by them.
These are the results for questions and projects that were **not** used while Pebbles was being improved.

## "The feature we built earlier"

New in 2.36.0. Say it as you would to a colleague, in English, Hinglish or Hindi: *"wo reminder wala feature jo pehle banaya tha"*. One call (`feature_history`) returns the whole story from old to new: every code change in Git, what was said about it, and where the code is now.

![Story of a feature: 96% of the code changes with Pebbles, 22% by Git search](feature-story.png)

- 18 questions about two made-up projects that were not used while building. No wrong code change was listed.
- An answer is about 240 tokens here. On a large real project it was about 1,250 tokens and took 5 to 7 seconds.
- Many commit titles do not name the feature ("Smaller files", "Tidy up"). Pebbles finds them because it asks Git which commits changed the lines of the feature's functions, and which chat was open at that time.
- The made-up projects are small and tidy. On a real project with long chats, some entries belong only loosely to the feature.
- "Without" is a plain word search in Git, which holds no chats. "Older search tools" are `find_evidence` and `find_feature` of the same version, asked one after the other. An AI that keeps reading files and chats can find more, with more tokens.

## Finding what you once discussed

![Of 100 questions, 56 answered on the first try without Pebbles, 84 with it](first-try.png)

The old version 2.33.1 reached only 34 and was worse than a plain word search. It named the right chat but not the right message.

![An AI reads 79 pages per answer without Pebbles, 2 with it](reading.png)

The average without Pebbles is this high because 4 of the 16 searches reached the limit of 200,000 tokens without the full answer. An easy question costs little either way, as the middle value shows.

## Understanding code

![Reading per function: 4,138 tokens without, 166 with Pebbles](code.png)

Pebbles 2.33.1 found 49% of the users of a function, now it is 95%.

## Where it is strong and where it is weak

![First try by kind of question](kinds.png)

This chart uses all 48 questions, also those used while improving.

- **Strong:** the cause of a bug, reports of helper agents, details inside long answers, where a file was saved.
- **Weak:** questions in Hinglish about English chats (58%). They improved from 8%, but four in ten answers are still not there on the first try.
- **Weak:** old decisions and values that were changed later (83% each). Pebbles sometimes shows the older value first.
- One answer is now longer than before: 557 instead of 294 tokens on average. It holds the message itself and not only the name of the chat.
- In code, 2 names too many were listed for the 8 functions. Calls made by name at run time are not seen.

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
- Measured again with 2.39.0, without a local AI or search model: every result is the same as in the table above. The pictures show this run. The answer in one call is at 90% over all 48 questions. The plain chat list (`search_chats`) went from 66% to 81%. That number includes questions seen while improving.
- The numbers of questions are small: one question more or less changes the result by about 6 points.
- An earlier test **with a real AI** (12 tasks, Pebbles 2.33.1) went **against** Pebbles: 86% correct with it, 100% without it, and 5% more tokens, but 2,254 instead of 7,106 seconds. It led to these changes and was not repeated with 2.35.0 yet.

## All numbers

[latest.csv](latest.csv) (2.39.0) · [summary.csv](summary.csv) · [chats.csv](chats.csv) · [code.csv](code.csv) · [features.csv](features.csv)

Repeat it (Python 3 and matplotlib): `tests/bench/make_world.py` makes the histories, `recall.py` and `effort.py` measure, `feature.py` does the same for the story of a feature. `charts.py` draws the pictures, `report.py` and `feature_report.py` write the CSV files.
