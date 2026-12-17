# Alfred Desktop 1.0.12


With Server1.0.17, estimate an unsaved resource draft before applying it. The
button is negotiated from Server capability and keeps saved/draft/effective
configuration distinct. Editing resources or profile invalidates the estimate;
responses for changed drafts, connections or models are discarded. An idle,
unloaded Server is required; preview never unloads a model or saves preferences.
Production C# services pass the new preview contract. Visual/DPI QA remains
BLOCKED after a fresh helper42035 retry; no visual result is claimed.
See the [runtime117 continuation](../alfred-server/docs/CONTINUATION_1217_RUNTIME_UPGRADE_AND_CONSOLIDATION.md).
The sections below retain the historical1.0.11 evidence and pending scope.

The1.0.12 test installer has595 manifest-verified files and matches the tested
build, including its application DLL and resources. It has not been installed.
See [exact paths, identities and SHA-256 hashes](../alfred-server/docs/architecture/evidence/release117-delivery.json).


Alfred Desktop is a standalone WinUI client for Alfred Server. It manages your local chat history, memory, personality settings, documents, and preferences. Server receives the messages the client explicitly sends. Closing Desktop leaves the shared server running.

The 1.0.11 test installer was generated without installation. Its self-contained
payload has595 verified files, required licenses and no local QA hosts. The code
build and production-service contracts pass; visual/DPI and actual GUI restart
checks remain blocked by the Computer Use window-capture helper. See the Server
[delivery report](../alfred-server/docs/CONTINUATION_1216_HYBRID_CONFIGURATION_AND_INFERENCE.md)
for exact artifacts, hashes and pending criteria.

## What's new in 1.0.11

With Server 1.0.16, the model resource editor reads fifteen supported fields from
Server and offers independent Default, Automatic and Manual modes where available.
Individual and full resets prepare a draft; applying sends edited fields with a
revision check and affects the next load. Profile changes preserve overrides, and
revision conflicts preserve the draft without silently overwriting another edit.

Context diagnostics distinguish administrative, model-declared, advertised,
historical, estimated and effective windows. The explicit planner preview describes
the saved configuration; previewing an unsaved draft remains pending. A loaded
context does not certify full-window quality. Older Servers retain the legacy editor.

Calibration reads supported workloads and offers output budgets and optional private
resource candidates. It preserves production preferences, supports cancellation and
shows evidence scope and fallback. These controls do not activate automatic choices.
Visual QA and its limitations are tracked in the Server continuation report; builds
and HTTP contracts alone do not certify DPI, layout or accessibility.

## Changes introduced in 1.0.10

The Server page reads calibration APIs 1–3 and recognizes isolated calibration
as a busy state. Starting a 96-token short-chat measurement requires API 3 (Server 1.0.15),
the existing permissions and an idle scheduler; cancel and read remain separate.
Calibration never activates automatic resource choices from Desktop.

Diagnostics distinguish five measured samples from independent validation,
show task, budget, measured occupancy, resource inputs and fallback, and explain
that an allocated context is not full-window quality evidence. Allocation details
show both thread counts, unknown Flash Attention and observed checkpoint costs.
Advanced automatic-resource controls and task selection remain pending. Existing
profiles and credentials are preserved; no automatic installation is performed.

## Changes introduced in 1.0.9

With Server 1.0.8, open **Models → Advanced settings** for the selected model. The resource summary separates configured, recommended and allocated context. Select **Auto** and **Aplicar recursos en Server** to clear fixed context and layer overrides on the next load. Performance prioritizes GPU placement. Long Context prioritizes the window. Manual lets you set both numbers. Keeping the current profile preserves those settings while you change other resources.

The generation budget remains separate. A model that has yet to load can advertise a conservative discovery window. Its actual allocation depends on available memory.

## Previous changes in 1.0.8

Open **API Keys** to manage credentials on the selected Server. Search by client, filter by status, review grants and quotas, inspect usage and audit events, or rotate a key. Turn off model access or select specific models. Track remaining minute, daily and monthly allowances across key rotations. New secrets appear once. **Settings → Connection** still holds your own connection profile.

Use Server 1.0.7 for editing and suspension. A limited key manager can read the catalog. Changes require a full administrator and a different target key. See the [setup guide and client examples](docs/API_KEYS.md).

## Previous changes in 1.0.7

The **Server** panel shows details about the active HTTPS certificate when Server provides them. You can also inspect the server executable, engine revision, effective resource allocation, activity, queue, and MTP counters. Refresh manually or every 5, 10, or 30 seconds.

## Connect to a server

Open **Settings → Connection** and create a profile with the server URL, your own API key, and a model from the catalog. Updating Desktop leaves the Server installation unchanged.

[Connection guide](docs/CONNECTION.md) · [Migration and rollback](docs/MIGRATION.md) · [API contract](docs/contracts/openapi-v1.json)

### Private network access

Under **Server → Private network access**, users with `system:read` can check HTTPS status and see which changes require a restart. This feature requires Alfred Server 1.0.5 or later built with native TLS support.

When connected directly over loopback with `system:manage`, you can save the server's IPv4 address, port, and allowed clients. Prepare a certificate valid for that IP address first. Restart Server to apply the changes.

## Model catalog and calibration

The catalog displays readable model names, aliases, and the combined size of all GGUF shards. It selects the display unit based on file size.

The [Server panel](docs/SERVER_ADMIN.md) shows which model is currently loaded across all clients. You can load or unload models and manage the idle policy without changing the model selected for your chat. The panel uses the existing Server API and respects the active key's permissions.

- To inspect server resources and the model catalog, grant `system:read` and `models:read`.
- With the appropriate permissions, you can review, start, and cancel calibrations. Running a calibration also requires `calibration:manage`, `models:manage`, and `inference:execute`.

## Build on Windows

Desktop targets .NET 11. The managed source and assets are in `ui/Alfred.UI`. The client has no embedded inference engine or service and builds independently of the Server repository.

Use Visual Studio 2026 and SDK 11.0.100 or a compatible version as specified in `global.json`. Adjust the Visual Studio path to match your installation. The reference `H:` drive is optional.

```powershell
./scripts/build-desktop.ps1 -VisualStudioRoot 'C:/Program Files/Microsoft Visual Studio/18/Community'
```

The project pins NuGet package versions. The resulting executable is `ui/Alfred.UI/bin/x64/Release/net11.0-windows10.0.19041.0/win-x64/Alfred.Desktop.exe`.

The build script downloads the pinned PDFium release, verifies its SHA-256 hash, and preserves its licenses. A populated `out/pdfium` cache allows offline builds. Use `-WithoutPdf` to build without PDF extraction, which requires the native DLL.

### Run client tests

```powershell
dotnet run --project tests/ClientContract/ClientContract.csproj -c Release -- unit
python tests/test_migration.py
```

## Windows x64 installer

Run `./installer.ps1 -NoRestore` to create a self-contained Release build and generate `out/installers/<run>/Alfred-Desktop-v1.0.11-win-x64-setup.exe`. Omit `-NoRestore` if packages still need to be restored.

Install Inno Setup 6 or 7, or specify `-InnoCompiler <ISCC.exe>`. Use `-SkipBuild` to package an existing Release build. The installer bundles .NET, the Windows App SDK, PDFium, and app-local Visual C++ runtime libraries. It installs per user and adds a separate Windows Apps entry and uninstaller.

[Installation and connection](docs/INSTALLATION.md) · [Release notes](docs/RELEASE_NOTES.md)

## License and history

The original Apache 2.0 license is preserved in LICENSE.txt. Windows App SDK and Windows SDK BuildTools retain their package licenses. Existing assets and their history are preserved. The UI history was filtered from the original repository at commit `df8137a3ac9d85e9c1ed4e543896b829eef14c82`.
