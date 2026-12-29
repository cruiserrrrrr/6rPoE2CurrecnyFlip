# OCR fixtures

`alt-order-book.png` — supplied Alt-tooltip, without account or chat information. It is historical test input, not a live quote.

Public CI runs unit tests, native WPF and updater checks, synthetic OCR, the supplied Alt-tooltip, and the missing-worker fallback.

The 31 original full-screen captures contain player names and chat. They remain outside this public repository. Every release is additionally checked against all 31 captures (331 rows) and 19 layout scenarios. `exchange-captures.json` contains their expected results. The native runner supports a local copy of that corpus:

```powershell
./artifacts/win-x64/6rFlip.exe --ocr-fixtures-self-test artifacts/ocr-captures tests/Fixtures/exchange-captures.json
```
