# Verification

**English** · [Русский](TESTING.ru.md)

```sh
dotnet test tests/Exchange.Tests -c Release
```

Windows CI builds the app and OCR worker, then checks the native interface, order-book recognition, the fallback OCR engine, and updates with data preservation.

Every release is also checked against all 31 original user captures and 19 scale/layout cases. Full screenshots containing in-game chat are kept private; their expected values and the test runner are public. See [OCR fixtures](../tests/Fixtures/README.md).

Localization checks cover both languages, saved preferences, unchanged trade queries and calculations, and switching with edited filters, open listings and an unfinished order book.
