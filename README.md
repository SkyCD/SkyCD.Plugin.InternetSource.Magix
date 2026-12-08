# MAGIX Internet Source

Import your registered MAGIX products, serial numbers, installers, and manuals from the MAGIX Service Center into a SkyCD catalog.

Install MAGIX Internet Source from the SkyCD marketplace. Enable the plugin, then open Add to list → From Internet → MAGIX and sign in. The plugin opens an isolated sign-in window and protects the saved session with the catalog password. Add the account to a catalog as an internet source to import its products. Existing catalog folders and locally saved sessions remain usable on the same SkyCD installation.

## Development

Build and test with the .NET 10 SDK:

```sh
dotnet restore --locked-mode
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

The SDK is restored from SkyCD's GitHub Packages feed. Configure NuGet credentials with package read access if the feed requires authentication.
