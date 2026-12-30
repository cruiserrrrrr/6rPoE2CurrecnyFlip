# Contributing to 6rFlip

**English** · [Русский](CONTRIBUTING.ru.md)

## Run locally

Install the .NET SDK specified in `global.json`.

```sh
dotnet test tests/Exchange.Tests -c Release
dotnet run --project src/Exchange.Desktop
```

The desktop interface runs on Windows. To build on another OS, add `-p:EnableWindowsTargeting=true`.

```powershell
./scripts/build-ocr-worker.ps1
./scripts/publish.ps1
```

## Changes

- Add regression coverage for calculation and recognition bugs.
- Run the full [verification checklist](docs/TESTING.md), including every saved capture, after app changes.
- Never treat historical API data as an executable order book. Keep unknown fees and volumes unknown, and keep demonstration data separate from real data.
- Do not automate actions in the game.
- Do not commit local saves, credentials or user screenshots outside the test fixtures.
- Keep commit messages short and descriptive, without co-author or generator signatures.

For the website: `cd site`, `npm ci`, `npm run dev`. Validate with `npm run lint` and `npm run build`.
