# Redistribution and third-party notices

## Repository source

The repository has no source license. Automatic release publication adds no source/binary license grant. Repository redistribution terms remain an owner decision. The runtime licenses below do not license Game Shelf itself.

## Bundled Microsoft components

The self-contained x64 package includes Microsoft.NETCore.App and Microsoft.WindowsDesktop.App. The package manifest records the exact versions. Both runtime packs' **actual licenses** and the Core runtime's notices are copied without alteration. The Desktop pack omits third-party notices, so the builder retrieves both WPF and Windows Forms notices from their matching official `v<runtime-version>` GitHub tags, recording the source URLs in the manifest. Files are retained under:

- `licenses/Microsoft.NETCore.App/`
- `licenses/Microsoft.WindowsDesktop.App/`

The package builder fails if either runtime's license or required notices cannot be located. Packaging may contact NuGet and the official notice URLs; launching the app makes no such requests. Retain those directories when distributing the complete folder. Notices cover applicable upstream dependencies under their respective terms. Microsoft documents [self-contained publishing](https://learn.microsoft.com/en-us/dotnet/core/deploying/); repositories include [dotnet/runtime](https://github.com/dotnet/runtime), [dotnet/wpf](https://github.com/dotnet/wpf) and [dotnet/winforms](https://github.com/dotnet/winforms).

The application uses the framework without additional NuGet libraries. Windows system DLLs are referenced through OS APIs and are not copied into this package. CI/test helpers and their tools are not shipped as application components.

## Artwork and services

`GameShelf-icon.ico` is derived from the Gemini-generated disc-rack image supplied by the repository owner on 2026-12-19 with instructions to use it as the application icon. Conversion preserves the supplied composition and transparency in seven Windows icon sizes (16, 24, 32, 48, 64, 128 and 256 pixels).

No third-party covers, reference video, wallpaper, API credential or user library/settings data ships in the archive. Demo graphics are labelled synthetic placeholders. Local artwork requires permission to use the image; a community upload does not confer a right to redistribute its underlying game artwork.

Optional SteamGridDB use is subject to its [API documentation](https://www.steamgriddb.com/api/v2), [terms](https://www.steamgriddb.com/terms) and [privacy policy](https://www.steamgriddb.com/privacy). The user supplies their own credential in Settings; artwork supports automatic matching and manual selection. Steam/Epic/Xbox/Windows names identify integrations; no affiliation or endorsement is asserted. The [Reddit reference](https://www.reddit.com/r/desktops/s/z3bRaxvbXV) is linked for comparison and not redistributed.
