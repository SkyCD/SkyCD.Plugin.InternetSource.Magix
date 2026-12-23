[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.InternetSource.Magix?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.InternetSource.Magix?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.InternetSource.Magix/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.InternetSource.Magix/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# MAGIX Internet Source

Keep a record of the [MAGIX](https://www.magix.com/) programs you own, including the serial numbers
and download links you need when you reinstall one. That record already exists: it lives in your
[MAGIX Service Center](https://ap.magix.com/servicecenter/) account, the online area that lists the
products registered to your email address. This plugin signs in there, reads the product list, and
writes it into a catalog folder, so your programs sit next to the rest of your collection. The
folder works as an internet source, which means SkyCD reads it from the service on every refresh
instead of holding a copy of the files. The list therefore follows your account as you buy or
remove products.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "MAGIX Internet Source" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.InternetSource.Magix.0.1.7.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix/releases).
2. A `.nupkg` file is a ZIP archive: extract it and copy the plugin files into a new folder under
   your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

SkyCD also reads this repository's
[marketplace manifest](https://skycd.github.io/SkyCD.Plugin.InternetSource.Magix/plugins.json) and
[NuGet service index](https://skycd.github.io/SkyCD.Plugin.InternetSource.Magix/index.json), so a
published version reaches the marketplace without extra steps.

## Usage

1. Click **Add** on the toolbar to open the **Add To List** dialog and choose **From Internet**.
2. In the **Source** list, choose **MAGIX Internet Source**.
3. The form shows one field: a list of accounts. Pick an account you signed in before, listed by the
   email address it belongs to, or pick **Sign in to a MAGIX account** to sign in now.
4. Signing in opens a **MAGIX Sign-in** window on the service's login page. Type your credentials
   there. The window runs in a private session, so nothing from that visit is kept in your normal
   browser profile, and it closes by itself once the service recognizes the session.
5. If your catalog protects its sensitive properties, SkyCD asks for the catalog password at this
   point, because the serial numbers and the saved session are stored that way. Confirm the dialog
   and SkyCD creates the folder.
6. The folder holds one entry per registered product, named after the product with an `.exe` suffix,
   for example `Music Maker.exe` for the [Music Maker](https://www.magix.com/us/music-editing/music-maker/)
   program, plus one entry for every other download the account offers, such as a PDF manual. That
   installer entry uses the Windows Installer icon when available. PDF manuals use the desktop
   file-type association. The serial number, when the account has one, is stored on a protected
   `Serial number` property.
7. Select the folder and press **F5** (**Refresh**) to read the account again. Turn on **Keep
   updated** from the folder's context menu and SkyCD refreshes the folder about once an hour while
   it runs.
8. **Tools → Sign out of MAGIX** drops the saved session for the selected folder's account. The
   entries already imported stay in the catalog.

Each folder reads one account. To catalog a second account, repeat the steps and sign in with that
account. The plugin contributes no settings page of its own; the account list on the creation form is
the only choice it asks for.

SkyCD can also inspect the downloads, for example a PDF manual, to collect metadata and a preview
page. Before it transfers such a file it checks that the address is a download over an encrypted web
connection on a `magix.com` host, and that the file type the server reports matches the type
recorded in the catalog. When either check fails it stops instead of transferring the file.

On Windows, the plugin obtains the installer icon from the local `msiexec.exe`. On other platforms,
when online, it retrieves only bounded PE resource ranges from a fixed Windows Installer build on the
[Microsoft symbol server](https://msdl.microsoft.com/download/symbols/msiexec.exe/EC036D9E2d000/msiexec.exe).
It caches the extracted icon in memory and falls back to the ordinary file association if extraction is
unavailable. Neither the executable nor its extracted icon is included in the plugin release.

## Sign-in and connection problems

- No network: SkyCD reports "MAGIX sign-in is unavailable while offline." and does not open the
  sign-in window. Refreshing an existing folder in the same state ends with a connection error, and
  the entries already imported stay in the catalog.
- The saved session expired: SkyCD asks "Sign in to the account that supplies this folder?" and
  opens the sign-in window only after you agree. Signing in with a different email address for a
  folder that already has an account is refused with "Sign in to the MAGIX account originally used
  for this source."
- The service could not be read: "MAGIX Service Center could not be read. Check the connection and
  try again."
- The sign-in window itself failed: SkyCD reports that it could not load the sign-in page or read
  session cookies.
- A protected value could not be stored or read: "SkyCD could not protect or unlock the MAGIX
  property", which names the property, usually because the catalog password is unavailable.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: install the current .NET SDK. The plugin compiles against the published
  `SkyCD.SDK` and `SkyCD.UI.Components` packages, so no SkyCD checkout is needed; restore requires
  read access to the SkyCD GitHub Packages feed, which the repository's `NuGet.Config` already
  points at.
- Build and test: `dotnet build SkyCD.Plugin.InternetSource.Magix.slnx -c Release` and
  `dotnet test SkyCD.Plugin.InternetSource.Magix.slnx -c Release --no-build`.
- After a version bump merges, tag the commit with the package version prefixed by `v`. The NuGet
  workflow builds the package, publishes it to GitHub Packages, and attaches it to the GitHub
  Release, and the Pages workflow regenerates the marketplace manifest.

MAGIX and the MAGIX Service Center are
products of their respective owners; this plugin is not affiliated with them.
