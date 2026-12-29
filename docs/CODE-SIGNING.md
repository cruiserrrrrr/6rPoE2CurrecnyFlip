# Code signing policy

SignPath Foundation integration is being prepared. Existing releases are unsigned; a certificate has not been issued.

After acceptance, signing is intended to be provided as follows: Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

Author, reviewer and signing approver: [cruiserrrrrr](https://github.com/cruiserrrrrr). External changes require maintainer review. Signed builds must come from this public repository through GitHub Actions. Each release requires manual signing approval. Only `6rFlip.exe` and `6rFlip.Ocr.exe` are submitted for signing; bundled third-party binaries keep their original signatures.

## Privacy

Screenshots, OCR results and saved pairs stay on the user's computer. There is no telemetry or screenshot upload. User-requested update checks and downloads connect to GitHub; user-requested market history connects to Grinding Gear Games. These services receive ordinary network request information, such as the IP address.

[GitHub privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) · [GGG privacy notice](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy)

## Removal

Close 6rFlip and delete its extracted application folder. Saved pairs and captures are in `%LOCALAPPDATA%\6rFlip`; delete that folder only if you also want to remove your data.
