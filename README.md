# MAGIX Internet Source

Import your registered MAGIX products, serial numbers, installers, and manuals from the MAGIX Service Center into a SkyCD catalog.

Install and enable MAGIX Internet Source from the SkyCD marketplace. In **Add to List → From Internet → MAGIX**, select a saved account or sign in with another one. The plugin protects the saved browser session with the catalog password. The catalog folder stores the account identifier and imports the products for that account.

To manage an existing folder, open it in the catalog and use **Refresh** (F5). Use **Tools → Sign out of MAGIX** to disconnect the account. Signing out clears that account's saved session. Previously imported entries remain in the catalog.

SkyCD can inspect supported downloads, such as PDF manuals, to gather metadata and previews. The plugin checks the download address and content type before transferring the file for inspection.

## Development

Build and test with the .NET 10 SDK:

```sh
dotnet restore --locked-mode
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

The SDK is restored from SkyCD's GitHub Packages feed. Configure NuGet credentials with package read access if the feed requires authentication.
