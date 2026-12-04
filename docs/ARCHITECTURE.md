# Architecture

```
Windows PC                                                              Fly.io (EU)
 Kariera.Shell (WinForms + WebView2: window, tray, PDF, browser driver)
   └─ Kariera.Host (ASP.NET Core on loopback, in-process): JSON API + static Polish UI + composition root
        ├─ Kariera.Storage        encrypted local store (AES-GCM, key protected by Windows DPAPI)
        ├─ Kariera.Profile        interview, scope guard, crisis protocol, criteria
        ├─ Kariera.Facts*         CV import, fact extraction with quote check   (inside Kariera.Profile)
        ├─ Kariera.Documents      CV and letter templates, PDF/DOCX, quality rules, versions
        ├─ Kariera.Offers         offers, dedupe, import, scoring, injection defence, search kit, browser search
        ├─ Kariera.Tracking       applications, interview prep, reminders, scheduler logic
        ├─ Kariera.Gateway.Client pseudonymise → step → restore, consent, credits   ───────►  Kariera.Proxy
        ├─ Kariera.Pseudonymization / Kariera.Signing (ported libraries)                       licence (mock), credits,
        └─ Kariera.Core / Kariera.Contracts  shared domain, abstractions, step catalogue         step allow-list, Anthropic
```

- **Data stays local.** Documents, facts, profile, offers and applications live only in the encrypted store on the user's computer. "Delete everything" destroys the key.
- **AI only through the proxy.** The app never holds a provider key. It sends one catalogue step (`Contracts/Steps.cs`) with pseudonymised text; the proxy checks the licence token, the step, the size and the credits, calls the provider and returns text plus usage. The proxy stores no content.
- **Code does facts, the model writes.** See `AGENTS.md`.
- **Offers**: layer 4 (the user's own offers: paste, link, e-mail alerts) and layer 3 (local browser search through `IBrowserDriver`, every portal switchable, a vendor kill switch in a signed portal configuration). The portal list is configuration, not code.
- **Licensing is mocked**: the proxy accepts tokens `KARIERA-DEMO-<id>` when `LICENSE_MODE=mock`; the app activates by entering such a key. The `ILicenseValidator` seam is where the real validation (signed licence file, `Kariera.Signing`) will go.
- **Credits** are counted in grosze of provider cost. The included balance is configured on the proxy.
- **Modes:** the host runs the real modules (`Kariera:Mode=Real`, default) or in-memory stubs (`Demo`). See [RUNNING.md](RUNNING.md).
- **Platform:** Windows first. `Kariera.Shell` is the only Windows-only project; everything else is plain `net10.0` and tested on Linux.
