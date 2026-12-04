# ADR-0002: Architecture — in-process loopback host with WebView2, encrypted SQLite, no local model

- **Status:** Proposed — owner approval pending (plan tasks C-00.11, C-02.01, C-02.02)
- **Date:** 2026-12-04

## Context

The app must install as one file on a Windows PC, show a Polish interface in a window, store personal documents safely, reach AI only through the owner's proxy, and automate a browser for local offer search. The core logic (interview, facts, documents, offers, tracking) must be testable without Windows, because the build runs on Linux in this repository.

## Decision

1. **Process model.** `Kariera.Shell` is a WinForms window with a WebView2 control, a tray icon and the PDF and browser-driver adapters. It starts `Kariera.Host` **in the same process**: an ASP.NET Core application listening on **loopback only**, with a **per-run token** for the local API. The Polish UI is static files served by the host. No second server process is installed or started by the user.
2. **Only the shell is Windows-specific.** Every other project is plain `net10.0` and is built and tested on Linux. Windows-only code sits behind interfaces (`IKeyProtector`, `IPdfRenderer`, `IBrowserDriver`) with fakes in tests.
3. **Storage.** `Kariera.Storage` is an encrypted store over SQLite. Each document is encrypted with AES-GCM. The data key is protected by Windows DPAPI (`IKeyProtector`); a file-key implementation exists for tests only. "Delete everything" destroys the key, which makes the data unreadable even if a copy of the file remains.
4. **No local model.** The app does not run an LLM. Text generation and summarising are steps sent to the proxy (ADR-0003). Facts, dates, sums, matching and document rules are code (`AGENTS.md`).
5. **Documents.** HTML templates printed to PDF through WebView2 (`PrintToPdfAsync`), DOCX written with OpenXML. No LaTeX engine in version 1 (plan task C-00.07 confirms or changes this).
6. **Dependencies are declared centrally** in `Directory.Packages.props`; the list of licences is in `docs/legal/THIRD-PARTY.md`.

## Consequences

- One process means one place to fail and one place to protect: the loopback port must be bound to `127.0.0.1` and every request must carry the per-run token. This is a security requirement and is tested in `Kariera.Host.Tests`.
- A loss of the Windows user profile or of the DPAPI key makes the data unreadable. The export with a passphrase (`storage` module) is the only backup path; the user must be told this on first start.
- Keeping the core free of Windows APIs makes most tests run on Linux, but the manual tests on Windows (`docs/MANUAL-TESTS.md`) are still required before release.
- WebView2 is the renderer and also the browser for local search. Its availability is checked at install time (`docs/INSTALLER.md`, plan task C-00.12).
- Shared libraries ported from the owner's other repositories (pseudonymisation, minisign signing) are recorded in `docs/legal/THIRD-PARTY.md` with their origin.
