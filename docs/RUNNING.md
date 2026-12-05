# Running Kariera

Three ways to run it: locally on Linux or macOS (development), on Fly.io (the proxy), and on Windows (the desktop app).

## Local run (proxy and host)

```bash
export PATH=$HOME/.dotnet:$PATH            # .NET SDK 10
ANTHROPIC_API_KEY=sk-... scripts/run-demo.sh
```

The script builds and starts the proxy (`LICENSE_MODE=mock`, credits in a temporary file) and the host in Real mode, then prints
`http://127.0.0.1:5199/?token=…`. Open it in a browser: the first visit sets the access cookie. Activate with any key `KARIERA-DEMO-<letters or digits>`; the proxy validates it and the balance shown in the app comes from the proxy.

- Without `ANTHROPIC_API_KEY` a placeholder is used: everything that needs no model works, every AI step answers `upstream_error`.
- `DEMO_MODE=1 scripts/run-demo.sh` runs the host on the in-memory stubs (synthetic data, no proxy), for working on the UI.
- `PROXY_PORT`, `HOST_PORT` and `DATA_DIR` change the ports and the folder of the encrypted store (default: a fresh temporary folder, deleted on exit).
- On Linux the PDF renderer is a fake (a marker file instead of a PDF) and local portal search has no browser engine; both come from the Windows shell.

Tests: `scripts/verify.sh` (build with warnings as errors, then all tests). `tests/Kariera.EndToEnd.Tests` runs the real proxy (fake model provider) and the real host against each other in memory, over HTTP with the host token.

## Host configuration

Set on the command line (`--Kariera:Mode=Demo`), in an environment variable (`Kariera__Mode=Demo`) or in `appsettings`. Nothing here is a secret.

| Key | Default | Meaning |
|---|---|---|
| `Kariera:Mode` | `Real` | `Real` uses the real modules; `Demo` the stubs |
| `Kariera:AccessToken` | generated | per-run token (at least 16 characters); the shell generates it |
| `Kariera:Gateway:BaseUrl` | `https://kariera-proxy-prod.fly.dev` | the proxy |
| `Kariera:DataDir` | `%LOCALAPPDATA%\Kariera\data` | folder of the encrypted store |
| `Kariera:KeyProtector` | `auto` | `auto`: DPAPI on Windows, a development-only file protector elsewhere; `file`: always the file protector |
| `Kariera:PortalConfig:PublicKey` | empty | vendor minisign public key. Empty: the embedded portal list only, a remote list is never fetched or accepted |
| `Kariera:Ats:Boards` | none | list of `greenhouse:board`, `lever:board`, `ashby:board` to include in a search |
| `Kariera:LogDir` | `%LOCALAPPDATA%\Kariera\Logs` (the `Logs` folder next to `DataDir`; none in Demo mode) | folder of the whitelisted rolling log (see [SUPPORT.md](SUPPORT.md)) |
| `Kariera:ScheduledSearch:Enabled` | `false` | search on a schedule while the app is open (`MinSpacingHours` 6, `DailyCap` 4) |

## Proxy on Fly.io

Summary (full steps, variables and the cost model are in [PROXY.md](PROXY.md); human-only steps are in [HUMAN-TODO.md](HUMAN-TODO.md)):

```bash
fly apps create kariera-proxy-prod
fly volumes create kariera_proxy_data --region fra --size 1 -a kariera-proxy-prod
fly secrets set ANTHROPIC_API_KEY=... -a kariera-proxy-prod       # typed by hand, never stored anywhere else
fly deploy -c flyio/kariera-proxy.fly.toml --ha=false
```

The licence stage is a mock (`KARIERA-DEMO-*`), so do not sell against this deployment.

## Windows (desktop app)

`Kariera.Shell` is the only Windows-only project (WinForms and WebView2). It starts the host in its own process through `KarieraHost.StartAsync` on a free loopback port with a fresh token, shows the UI in a window, gives the host its WebView2 PDF renderer and browser driver, and keeps a tray icon.

```powershell
dotnet run --project src/Kariera.Shell        # needs the WebView2 runtime (Windows 10/11 have it)
```

Data lives in `%LOCALAPPDATA%\Kariera\data`, encrypted with a key that only Windows DPAPI of the same user can unwrap ("Usuń wszystko" destroys the key). To build the installer see [INSTALLER.md](INSTALLER.md); what has to be tried by hand on Windows is in [MANUAL-TESTS.md](MANUAL-TESTS.md).

## Aspire dev (developer-only)

`dev/Kariera.AppHost` (Aspire 13.6.5) shows the server-side services in the Aspire dashboard. It is a developer tool: nothing in it ships, and the desktop shell (Windows only) is not a resource.

```bash
dotnet user-secrets --project dev/Kariera.AppHost set Parameters:anthropic-api-key "sk-..."
dotnet user-secrets --project dev/Kariera.AppHost set Parameters:host-access-token "<at least 16 random characters>"
dotnet run --project dev/Kariera.AppHost      # opens the dashboard; nothing is started yet
```

- Resources: `kariera-proxy` (`LICENSE_MODE=mock`, `MODEL_CHEAP`/`MODEL_STRONG`, credits DB in a temporary folder) and `kariera-host` (Real mode, `Kariera:Gateway:BaseUrl` taken from the proxy endpoint). Both carry **explicit start**: press Start in the dashboard. Starting the host also waits for the proxy to be healthy.
- `kariera-orders` is not there yet: `src/Kariera.Orders` was not on `main` when this was written (see the TODO in `dev/Kariera.AppHost`).
- `dev/Kariera.AppHost.Tests` checks the model (resource names, explicit-start annotation on each, no shell resource) without starting anything. It does not prove that the projects start under the orchestrator; try that by hand.
- Excluded from shipping: `scripts/publish-win.*` and `scripts/build-installer.ps1` publish `src/Kariera.Shell` only, so the AppHost and its tests never reach the installer.
