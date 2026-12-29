# SignPath setup

After the Foundation accepts the application:

1. Install the SignPath GitHub App for this repository and link it as a trusted build source in SignPath. Use MFA for GitHub and SignPath.
2. Import `windows.xml` as the `windows` artifact configuration. Grant the submitter access to the project and `release-signing` policy. Configure the maintainer as manual approver.
3. Set repository variables `SIGNPATH_ORGANIZATION_ID` and `SIGNPATH_PROJECT_SLUG`, and the repository secret `SIGNPATH_API_TOKEN`. Do not commit the token.
4. Run **Build and test** on `main` with **sign** enabled. Approve the request in SignPath. The workflow verifies both returned signatures before creating the update manifest and ZIP.
5. After a successful trusted signature, set `SIGNPATH_ENABLED=true` to sign version-tag builds. Update the public signing policy to reflect acceptance.

The integration remains disabled until configured. No certificate or successful end-to-end signing is claimed by this setup.
