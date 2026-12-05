# Support process and the diagnostics pack

Owner: module `diagnostics` (`src/Kariera.Diagnostics`, `tests/Kariera.Diagnostics.Tests`, host adapters in `src/Kariera.Host/Diagnostics`). This page is for the person who answers support requests and for the user's own documentation.

## Principle

Support must be able to diagnose a problem **without ever receiving the user's content**. The app can make a small ZIP file; the user looks at its list of files, saves it to their own computer and, if they wish, sends it to support themselves. **The app never uploads it.** Nothing in the pack comes from a free-text field, and the code refuses to build a pack that contains something that looks like personal data.

## What the pack contains (and only this)

| File | Content |
|---|---|
| `manifest.json` | pack schema version, creation time, the list of files, number of log events |
| `environment.json` | app version, OS description and architecture, .NET version, WebView2 runtime version (Windows) |
| `config.json` | flags only: mode (`real`/`demo`), key protector (`dpapi`/`file`), proxy **host name** (no path, no token), whether it is the default proxy, whether a portal public key is configured, scheduled search on/off, AI consent on/off, licence activated yes/no, **first 8 hex characters of a SHA-256 of the licence key** (never the key or the token), whether file logging is on |
| `health.json` | store opens (ok/failed with an exception type), proxy `GET /health` result (state, HTTP status, duration, stable code) when the user ticked the box, `gatewayReachable` |
| `credits.json` | credit balance numbers in grosze: remaining, included, charged |
| `counts.json` | numbers of facts, offers, applications |
| `portal-config.json` | version and issue time of the portal configuration, number of portals, the vendor kill switch (ids of portals the vendor switched off) |
| `log-events.jsonl` | the most recent structured log events (up to 500), one JSON object per line |

A log event has exactly these fields: time, **event id**, **level** (`info`, `warning`, `error`), **module**, optional **error code**, optional **duration in ms**. Event id, module and error code are short lower-case tokens (`api.refused`, `offers`, `consent_required`, `exc.invalidoperationexception`); a space, a capital letter, an at sign or more than 48 characters is rejected by the schema and the event is dropped. An exception is logged by its **type name only**; its message and stack trace are never read, because they can embed content. The request log records the *area* of the API (a fixed list), the status class or the stable `code` of the error body, and the duration; never a path, query, header or body.

### What is never in the pack

CV text, facts and their quotes, offers (text, title, company, link), applications and notes, documents, names, e-mail addresses, phone numbers, PESEL, NIP, REGON, addresses, the licence key or token, URLs with tokens, file paths (they contain the Windows user name), the machine name, the passphrase of a data export, anything the model returned.

### How this is enforced

1. The pack is built from typed values (`DiagnosticsSnapshot`, `LogEvent`); no field can hold free text.
2. `PackLeakGuard` scans every string and property name of every file before the pack is returned, with the identifier detectors of `Kariera.Pseudonymization` (PESEL and NIP with checksums, REGON, IBAN, phone, e-mail, ID card, plate, case numbers); it also refuses strings longer than 128 characters or with an at sign. A hit stops the export (`500 diagnostics_blocked`) and names no value. If a user ever reports `diagnostics_blocked`, treat it as a bug and ask for no pack.
3. Tests: a synthetic person (name, PESEL, NIP, e-mail, phone, address, employer, licence key, CV text, facts, an offer, an application with a note, a contact profile) is loaded into the real host; the exported pack and the preview are scanned with the detectors and with literal checks of every value. Requests that fail with the person's data in the path leave only codes in the log.

## What the user does

In **Ustawienia → Pomoc techniczna**:

1. **Pokaż, co zawiera pakiet** lists every file; each can be opened to see its exact content. The preview is the same builder as the export, so what is shown is what is saved. The preview makes **no** network call.
2. Optionally tick **Sprawdź połączenie z serwerem** (ticked by default). When the pack is saved the app then sends `GET /health` to the proxy (no body, no licence token, no data) to record whether the proxy answers. Untick it to keep the app fully offline.
3. **Zapisz pakiet do pliku** saves `kariera-diagnostics-<date>.zip` through the browser download. The user sends it themselves (for example as an attachment to a reply).

## What support asks for

1. The pack (never a screenshot of the CV, an offer or a document).
2. What the user was doing in one sentence and the approximate time (the log has UTC times).
3. The text of the on-screen message, if any (the app shows a stable message; the code behind it is in the pack).

Support does **not** ask for the data export (`.kariera`), the passphrase, the licence key, the CV, offers or documents. If a fix seems to need content, reproduce it with a synthetic CV and offer instead.

Reading a pack: `health.json` says whether the store opened and whether the proxy answered; `config.json` the mode and the licence hash prefix (compare it with the key support issued: hash the issued key with SHA-256 and compare the first 8 hex characters); `log-events.jsonl` the last errors by module and code (`http_5xx`, `credits_exhausted`, `gateway_offline`, `exc.<type>` and so on); `portal-config.json` whether a portal is switched off by the vendor kill switch.

## Logs on the computer

The log is written to `%LOCALAPPDATA%\Kariera\Logs` (the `Logs` folder next to the data folder; `Kariera:LogDir` overrides it). It is a rolling file: `kariera.log`, rolled to `kariera.1.log` and `kariera.2.log` at 256 KB, so it never exceeds about 768 KB. In memory the last 500 events are kept. Demo mode logs in memory only.

How to delete the logs:

- In the app: **Ustawienia → Pomoc techniczna → Usuń dzienniki**, or **Usuń wszystko** (which deletes the data **and** the logs; no log entry is written about the wipe).
- By hand: close the app and delete the `Logs` folder (`kariera*.log`).
- Uninstalling with "delete my data" removes it with the rest (installer docs).

## Not verified / open points for a human

- The WebView2 version is read from the Windows registry (`EdgeUpdate\Clients`); check it on a Windows machine with the runtime installed (Evergreen, per-machine and per-user).
- The default of the "check the connection" box (on) is a product decision: it sends one `GET /health` without data. Decide with the privacy text (docs for the lawyer) whether it should be off by default.
- The support address and the intake process (who reads packs, retention of received files) are an owner decision: see [HUMAN-TODO.md](HUMAN-TODO.md), section H.
