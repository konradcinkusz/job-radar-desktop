**DRAFT FOR A LAWYER — not legal advice, not approved**

# Third-party components and licences

This list is taken from the repository on the `claude/kariera-docs` branch: `Directory.Packages.props`, the `.csproj` files, `scripts/` and the fixtures. **Licences marked `TO-VERIFY` were not read from the packages' licence metadata in this review**; they are the owner's expectation and must be checked before the product is sold (plan task C-00.07 and before C-06.01). Nothing here is a licence grant.

Each row says whether the component is **shipped** in the installed app, used only for **tests**, or **declared but not referenced**.

## 1. NuGet packages (from `Directory.Packages.props`)

| Package | Version | Used in | Shipped? | Licence (expected) | Status |
|---|---|---|---|---|---|
| Microsoft.Web.WebView2 | 1.0.3179.45 | `Kariera.Shell` (window and PDF/browser driver) | Yes (SDK assemblies; the WebView2 Runtime is a separate Microsoft component, see section 3) | Microsoft terms for the WebView2 SDK — TO-VERIFY | Unverified |
| PdfPig | 0.1.16 | `Kariera.Profile` (CV import, text extraction) | Yes | Apache-2.0 expected — TO-VERIFY | Unverified |
| DocumentFormat.OpenXml | 3.3.0 | `Kariera.Profile`, `Kariera.Documents` (DOCX read and write) | Yes | MIT expected — TO-VERIFY | Unverified |
| Microsoft.Data.Sqlite | 10.0.14 | `Kariera.Storage`, `Kariera.Proxy` (SQLite access) | Yes (including the native SQLite library it brings, TO-VERIFY its package list) | MIT expected for the ADO.NET provider; SQLite itself is public domain; the bundled native packages — TO-VERIFY | Unverified |
| System.Security.Cryptography.ProtectedData | 10.0.0 | `Kariera.Storage` (DPAPI key protection) | Yes | MIT expected — TO-VERIFY | Unverified |
| NSec.Cryptography | 26.4.0 | `Kariera.Signing` (Ed25519 verification of minisign signatures) | Yes | MIT expected — TO-VERIFY; it wraps libsodium, whose licence must also be listed — TO-VERIFY | Unverified |
| NSubstitute | 6.2.0 | **Declared but not referenced** in any project | No | MIT expected — TO-VERIFY | Remove or keep when first used |
| Microsoft.NET.Test.Sdk | 18.11.0 | Tests only | No | MIT expected — TO-VERIFY | Unverified |
| xunit | 2.9.3 | Tests only | No | Apache-2.0 expected — TO-VERIFY | Unverified |
| xunit.runner.visualstudio | 4.0.1 | Tests only | No | MIT expected — TO-VERIFY | Unverified |
| Shouldly | 4.3.0 | Tests only | No | MIT expected — TO-VERIFY | Unverified |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.14 | Tests only (`Kariera.Proxy.Tests`, `Kariera.Host.Tests`) | No | MIT expected — TO-VERIFY | Unverified |

Transitive packages are not listed here. Before release, generate the full list from the restored package graph (for example with a licence scanner) and add every item to this table. `TO-VERIFY`.

## 2. Platform and tools

| Component | Where | Shipped? | Licence (expected) | Status |
|---|---|---|---|---|
| .NET 10 SDK and runtime, ASP.NET Core, Windows Forms | Build and runtime (`global.json`, `net10.0`, `net10.0-windows`) | Runtime is shipped in the self-contained build | MIT expected — TO-VERIFY (Microsoft .NET licence terms) | Unverified |
| minisign format (test vectors generated with the `minisign` CLI 0.11) | `tests/Kariera.Signing.Tests/Fixtures/minisign` | No (test data only; the secret keys were deleted) | MIT expected for the reference CLI — TO-VERIFY | Unverified |
| Inno Setup (planned installer tool) | `installer/` (not yet in the repository) | Not shipped as a component; its output is the installer | Inno Setup licence — TO-VERIFY | Planned, unverified |
| WebView2 bootstrapper (planned, installer) | Installer, if the runtime is missing | Yes, if used | Microsoft terms — TO-VERIFY | Planned, unverified |
| Playwright | Considered (plan C-00.12) and **not used** by this repository | No | Not applicable unless adopted | Not in use |

## 3. Data and content shipped with the app

| Item | Where | What it is | Source and licence | Status |
|---|---|---|---|---|
| First-name dictionary (Polish) | `src/Kariera.Pseudonymization/Resources/FirstNames.pl.json` | Lists of Polish first names by gender, used to detect names | **Origin not documented in the repository.** Licence of the source list unknown — TO-VERIFY | Must be documented before release |
| Surname and adjective list (Polish) | `src/Kariera.Pseudonymization/Resources/Surnames.pl.json` | Surnames and adjectival forms used for detection and surrogates | **Origin not documented in the repository.** TO-VERIFY | Must be documented before release |
| Occupation and skill pack | `src/Kariera.Profile/Resources/directions*` (planned) | Synthetic, source-tagged occupation pack; the real KZiS, ESCO and Barometr data would replace it | ESCO licence and Polish KZiS data licence: TO-VERIFY (plan C-00.09) | Synthetic only in this version |
| CV layouts and quality rules | Planned from `konrad-cinkusz-cv-maker` (not in this repository) | Layouts and rules, not the owner's personal content | `altacv.cls` LPPL 1.3 verified per the plan; `curve` and `modern` not verified (TO-VERIFY). Templates are not reused as LaTeX files in version 1 | Unverified for two of three |
| Job-offer adapters and injection patterns | Planned from `job-radar` (`JobRadar.Sources`, `config/criteria.yaml`), not in this repository | Adapters and pattern list | Licence of that repository: TO-VERIFY | Not yet ported |
| Pseudonymisation library | `src/Kariera.Pseudonymization` (ported from the owner's other repository, per the plan) | Detectors, surrogate generator, case forms | Licence of the source repository: TO-VERIFY | Provenance to be recorded in that repository's history |
| Signing library | `src/Kariera.Signing` (ported from the owner's other repository, per the plan) | minisign verifier and manifest checks | Licence of the source repository: TO-VERIFY | Provenance to be recorded |
| Mas interview and scope-guard logic | Planned from `InferenceNode.Mas`, not in this repository | Interview engine and crisis protocol | Licence of the source repository: TO-VERIFY | Not yet ported |
| Crisis help contacts | Planned texts for the crisis protocol (plan C-02.06) | Phone numbers and institutions | To be checked by a psychologist; numbers to be checked against official sources — TO-VERIFY | Not yet written |

## 4. External services used at run time (not components, but listed for completeness)

| Service | Used for | Terms | Status |
|---|---|---|---|
| Anthropic API (through the owner's proxy) | Text steps (ADR-0003) | Provider terms; written approval for resale-style use is open (N-K.20) | Blocking before real data |
| Fly.io | Hosting of the proxy in the EU | Fly.io terms — TO-VERIFY | To check |
| Portals (browser search) | Offer search on the user's computer | See `docs/legal/PORTAL-TERMS-REVIEW.md` | Open review |
| CBOP (oferty.praca.gov.pl) | Offers, after written consent only | See `docs/legal/PORTAL-TERMS-REVIEW.md` | Not started |

## 5. Maintenance

- Update this list on every new package, new bundled file or new external service.
- Keep the licence file of each shipped component in the installer folder before release (`TO-VERIFY`: whether the licences must be shown to the user).
