# Build Pebbles on Windows

Use Windows 10 or 11 x64 with the .NET 8 SDK, Git and Python 3.12 or newer. Build in a fresh clone. Keep any real chat exports outside the repository.

```powershell
dotnet build -c Release
python tests/run_checks.py bin/Release/net8.0-windows10.0.19041.0/Pebbles.exe
```

The default six suites use synthetic content. Pass suite names after the executable to select others. The Windows workflow groups 18 suites. Browser integration requires Playwright and Edge and temporarily registers a native messaging host. Use a disposable Windows profile for that test. The live suite needs Node and downloads Wrangler. Model tests may download model weights. The installed-app check is separate and reads the installed user's configuration.

## Before a pull request

- Reproduce with fictitious conversations. Include the smallest failing example and the suite that now passes.
- Do not commit an export, a live database, API keys, tokens or full desktop screenshots.
- Use a fresh test directory for each run. Avoid changing a real user's configuration.
- Changes to imports should cover duplicate imports, language variants and malformed input.
- For disclosure of a sensitive issue, use a private channel with the maintainer. Keep evidence out of public issues.

- Mac and Linux: `dotnet run --project cross`, test with `python tests/cross.py <path to pebbles>`.

Your contribution comes under the [AGPL-3.0](LICENSE) like the rest. With a pull request you confirm that you wrote it yourself, and you allow Sambhav Jain to offer Pebbles under other licences too. You keep your copyright.
