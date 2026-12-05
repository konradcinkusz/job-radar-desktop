# Installer, publish, signing and update manifest

This document covers how the Windows installer `Kariera-Setup-<version>.exe` is built, what it installs,
how the WebView2 runtime is handled, how updates are described and verified, and what must be tested on a
clean Windows machine. It is the reference for the `installer` module.

Files owned by this module: `installer/`, `scripts/publish-win.*`, `scripts/build-installer.ps1`,
`scripts/sign-win.ps1`, `scripts/make-update-manifest.sh`, and this document.

## 1. Build steps (Windows)

Prerequisites on the build machine:

1. .NET 10 SDK (`global.json` pins the SDK).
2. Inno Setup 6. Set `ISCC` to `ISCC.exe` if it is not in a default location.
3. The WebView2 Evergreen bootstrapper, placed at `installer\redist\MicrosoftEdgeWebview2Setup.exe`.
   - Download it from Microsoft's WebView2 page: <https://developer.microsoft.com/microsoft-edge/webview2/>
     (section "Evergreen Bootstrapper").
   - The file is **not committed**. `installer/.gitignore` excludes `redist/`.
   - The direct download link was not verified for this document, so use the Microsoft page above.
4. (Optional, for signing) a code-signing certificate and a timestamp server. See section 4.

Steps:

```powershell
# 1. Publish the self-contained single-file app and check the size budget.
powershell -ExecutionPolicy Bypass -File scripts\publish-win.ps1

# 2. Build the installer (add -Publish to run step 1 first).
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.1.0

# 3. Optional: sign both the app and the installer (section 4).
$env:KARIERA_SIGN_THUMBPRINT = '<thumbprint>'          # or KARIERA_SIGN_PFX_BASE64 + KARIERA_SIGN_PFX_PASSWORD
$env:KARIERA_SIGN_TIMESTAMP_URL = '<RFC 3161 timestamp URL>'
powershell -ExecutionPolicy Bypass -File scripts\sign-win.ps1 -Path artifacts\installer\Kariera-Setup-0.1.0.exe
```

Output: `artifacts\installer\Kariera-Setup-<version>.exe`.

Linux or macOS can run `scripts/publish-win.sh` to produce the same publish output (cross-publish). Building the
installer itself needs Inno Setup, which runs on Windows only.

### What the installer does

- Installs `Kariera.exe` to `%LOCALAPPDATA%\Programs\Kariera`. No administrator rights are needed
  (`PrivilegesRequired=lowest`), and nothing is written to HKLM.
- Creates a Start menu entry. The desktop shortcut is optional and unchecked by default.
- Offers Polish and English UI (Inno's `Polish.isl` and `Default.isl`). Custom strings are in `[CustomMessages]`.
- Checks for the WebView2 runtime (section 2).
- Closes a running `Kariera.exe` before replacing it (Restart Manager), and does not restart it afterwards.
- Does **not** download anything itself. The only network access during installation is the WebView2
  bootstrapper, and only when the runtime is missing.

### Version

The version comes from the `/DMyAppVersion=` define (set by `build-installer.ps1 -Version`). The `AppId` GUID is
fixed in `installer/kariera.iss`. **Never change it between releases**, or upgrades stop replacing the old install.

## 2. WebView2 runtime

Kariera's window is WebView2, so the Microsoft Edge WebView2 **Evergreen** runtime must be present.

Check (in `kariera.iss`, `WebView2Installed`): the `pv` value under
`EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}` is read from these places, in order:

1. `HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-...}` (machine-wide, 32-bit view)
2. `HKLM\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-...}`
3. `HKCU\Software\Microsoft\EdgeUpdate\Clients\{F3017226-...}` (per-user install)

The runtime counts as present when `pv` exists and is neither empty nor `0.0.0.0`.

When it is missing, the installer runs the bundled bootstrapper with `/silent /install`, without elevation, after
the files are copied. Microsoft documents that the bootstrapper fetches the runtime online, and that running it
unelevated gives a per-user install. If it fails, the installer shows a message with the manual download page and
the app files stay installed. Kariera will not start until the runtime is installed.

**Network access at install time:** the bootstrapper contacts Microsoft's servers to download the runtime. This is
the only network access at install time. It happens only when the runtime is missing.

## 3. Uninstall and user data

Uninstall removes the program files and the Start menu and desktop shortcuts. Then it asks, in the user's language:

> Delete all Kariera user data (documents, profile, applications) in `%LOCALAPPDATA%\Kariera\Data`?
> This cannot be undone. The in-app "Delete everything" option does the same and also destroys the encryption key.

The default button is **No**, so an accidental Enter keeps the data. On **Yes**, the `Data` folder is deleted, and
`%LOCALAPPDATA%\Kariera` is removed if it is then empty.

Notes:

- The in-app **"Usuń wszystko" (Delete everything)** is the cryptographic wipe: it destroys the key, so the data is
  unreadable even if a copy remains. The uninstaller only deletes files. Whether it also covers a key blob stored
  outside `Data` depends on `Kariera.Storage` (DPAPI key placement). **Open question for the storage module:** if
  the key blob is stored outside `%LOCALAPPDATA%\Kariera\Data`, the uninstaller must delete it too.
- The uninstaller does not touch the WebView2 runtime, which is shared with other apps.

## 4. Code signing and SmartScreen

An **unsigned** installer makes Windows SmartScreen show "Windows protected your PC" ("unknown publisher") on
first run. Users can still continue, but many will not.

- A signed installer needs a code-signing certificate. OV certificates build reputation over time. **EV
  certificates** (hardware token or cloud HSM) give immediate reputation with SmartScreen but cost more.
- `scripts/sign-win.ps1` is a template. It calls `signtool sign` with SHA-256 digests and an RFC 3161 timestamp,
  then `signtool verify /pa`. It signs both `Kariera.exe` (before the installer is built, so the installed copy is
  signed) and the setup `.exe` (after it is built).
- **No secrets in the repository.** The certificate comes from the environment:
  - `KARIERA_SIGN_THUMBPRINT`: certificate in the Windows store or on a token. This is the typical EV path.
  - `KARIERA_SIGN_PFX_BASE64` and `KARIERA_SIGN_PFX_PASSWORD`: a PFX from a secret store. The temporary file is
    deleted afterwards.
  - `KARIERA_SIGN_TIMESTAMP_URL`: the timestamp server. It is chosen by you and not hardcoded.
- Sign the release installer before generating the update manifest, because the manifest's `sha256` covers the
  signed file.

## 5. Size budget

`installer/size-budget.txt` holds the budget in MiB (**150** to start). The first non-comment line is the value.

- `publish-win.sh` and `publish-win.ps1` sum all files in `artifacts/publish/win-x64` after publishing. They print the
  size of `Kariera.exe` and of the total, then **fail** if the total exceeds the budget.
- Raise the budget only with a reason written in the commit message (for example a new native dependency).

Publish flags used: `-c Release -r win-x64 --self-contained -p:PublishSingleFile=true
-p:IncludeNativeLibrariesForSelfExtract=true`. The `SatelliteResourceLanguages=en` setting in the shell project
already trims resource satellites.

## 6. Update manifest

Updates are described by a JSON manifest, signed with minisign. The format is in
`installer/update-manifest.schema.json`.

### Format

```json
{
  "schemaVersion": 1,
  "version": "0.2.0",
  "url": "https://<download host>/kariera/Kariera-Setup-0.2.0.exe",
  "sha256": "<64 lowercase hex characters>",
  "size": 47185920,
  "notes": "Short release notes.",
  "minimumVersion": "0.1.0",
  "publishedAt": "2026-12-04T10:00:00Z",
  "signature": { "format": "minisign", "file": "update.json.minisig" }
}
```

| Field | Meaning |
|---|---|
| `schemaVersion` | Must be `1`. |
| `version` | Released version, `MAJOR.MINOR.PATCH`. Compared as numbers in code. |
| `url` | HTTPS address of the installer. Other schemes are rejected. |
| `sha256` | SHA-256 of the installer file, lowercase hex. |
| `size` | Installer size in bytes. Checked before the hash. |
| `notes` | Plain-text release notes for the user. |
| `minimumVersion` | Oldest installed version that may update directly. Older installs install an intermediate release first. |
| `publishedAt` | UTC publication time, ISO 8601. |
| `signature.file` | Name of the detached `.minisig` next to the manifest, with no path. |

### Generating and signing

```bash
scripts/make-update-manifest.sh \
  --installer artifacts/installer/Kariera-Setup-0.2.0.exe \
  --version 0.2.0 \
  --url https://<download host>/kariera/Kariera-Setup-0.2.0.exe \
  --min-version 0.1.0 \
  --notes-file release-notes.txt \
  --out-dir artifacts/update
```

The script writes `artifacts/update/update.json` with `sha256`, `size` and `publishedAt` computed from the file. It
**does not sign**. The minisign secret key never enters the repository or the script. The script prints the signing
command for the release machine:

```bash
minisign -S -s "$MINISIGN_SECRET_KEY_FILE" -m artifacts/update/update.json \
  -x artifacts/update/update.json.minisig -t "kariera 0.2.0 <sha256>"
```

The trusted comment (`-t`) carries the version and hash, so the signature binds them. Check before publishing:

```bash
minisign -V -p kariera-update.pub -m artifacts/update/update.json -x artifacts/update/update.json.minisig
```

The public key file (`kariera-update.pub`) is not secret. Its contents are embedded in the app at build time.
Generate the key pair once with `minisign -G` and keep the secret key outside the repository.

### How the app verifies an update (`Kariera.Signing`)

`src/Kariera.Signing` is the ported verifier. It is **not** changed by this module. The public API the app will use:

```csharp
// namespace Kariera.Signing
public static class ManifestVerifier
{
    // manifestPath: the downloaded update.json
    // sigPath:      the downloaded update.json.minisig
    // publicKey:    the TEXT of kariera-update.pub (untrusted comment line + base64 line)
    public static ManifestVerificationResult Verify(string manifestPath, string sigPath, string publicKey);
}

public sealed record ManifestVerificationResult(bool IsValid, IReadOnlyList<string> Reasons, string? TrustedComment);

public static class FileHasher
{
    public static string Sha256Hex(string path);          // lowercase hex
    public static string Sha256Hex(Stream stream);
}
```

`Verify` parses the public key, parses the `.sig` (accepts both `Ed` and prehashed `ED` signatures), checks the key ID,
verifies the signature over the manifest bytes, and verifies the global signature over the trusted comment. It returns
`IsValid = false` with `Reasons` for a malformed key or signature, a different key ID, a bad signature, or an
unreadable file. It does not check the installer. The steps the app must follow, in order:

1. Download `update.json` and `update.json.minisig` over HTTPS.
2. Call `ManifestVerifier.Verify(manifestPath, sigPath, publicKeyText)`. Stop unless `IsValid`.
3. Optionally check that `TrustedComment` equals `kariera <version> <sha256>` from the manifest. This binds the
   signature to the exact release.
4. Parse the manifest against the schema. Reject unknown `schemaVersion`, a non-`https` URL, and a `sha256` that is not 64
   lowercase hex characters.
5. Compare the installed version with `version` and `minimumVersion` as numbers. Skip if not newer, and refuse a
   direct jump when the installed version is below `minimumVersion`.
6. Download the installer to a new temporary folder. Check its length against `size`, then compare
   `FileHasher.Sha256Hex(path)` with `sha256` (case-insensitive). Delete the file on any mismatch.
7. Only then run the installer. Never run an installer that failed steps 2 to 6.

The app code for steps 1 to 7 belongs to the host and shell modules, not to this one.

## 7. Clean Windows test checklist

Run on a **clean** Windows 10 (22H2) and Windows 11 virtual machine, with no Kariera, no WebView2 runtime and no
Edge update remnants, unless a case says otherwise. Record results in `docs/MANUAL-TESTS.md`.

1. **Fresh install, runtime missing.** The WebView2 bootstrapper runs, the runtime is installed, Kariera starts from
   the Start menu.
2. **Fresh install, runtime present.** No bootstrapper runs (watch for an extra process or network connection).
3. **Bootstrapper fails** (block the network). The message with the download page appears, and the app files remain.
4. **Polish and English** UI both render; the custom messages are not raw `{cm:...}` text.
5. **Desktop shortcut** unchecked by default, and works when checked.
6. **No UAC prompt.** The install goes to `%LOCALAPPDATA%\Programs\Kariera`. Nothing appears in Program Files or HKLM.
7. **Upgrade** from the previous installer keeps the same AppId, replaces `Kariera.exe`, and keeps user data.
8. **Running app is closed** by the installer, with no restart afterwards.
9. **Uninstall, answer No.** Program files are removed, `%LOCALAPPDATA%\Kariera\Data` remains.
10. **Uninstall, answer Yes.** `Data` is deleted; the empty `%LOCALAPPDATA%\Kariera` is removed.
11. **Reinstall after uninstall** starts with a clean first-run wizard.
12. **SmartScreen**: record the warning for the unsigned build, and the result for the signed build.
13. **Size**: the installer size and the publish budget check match the numbers printed by the scripts.
14. **Manifest verification** with a tampered `update.json` and a tampered installer. Both must be refused.
