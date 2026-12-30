# Windows runnable builds

`x64/dist-vY.MM.DD.NN-dev[-feature...]/` contains the complete runnable application.
Run `RemoteLink.exe` from its folder or use the root development launcher.
The entire folder, including adjacent Hub, certificate helpers, WebView2
assemblies and media, is required. `build-manifest.json` records public build
metadata and hashes of the 13 intended runtime files. Runtime data is never
copied into a new build.

Historical `clients/desktop/dist-*` folders may be relocated intact using
`clients/desktop/archive-legacy-builds.ps1 -Apply` to `x64/archive/dist-*` with
their original names. No history is deleted. The old root Hub is archived
under `x64/archive/legacy-hub`. They are not new build outputs.
