**DRAFT FOR A LAWYER — not legal advice, not approved**

# Portal terms and database rights — review request

**This document does not state what any portal's terms of use say.** The terms were not read and checked for this draft. Each portal below is a question for the lawyer. Plan task C-00.03 is the review; its result is a gate before sale (plan task C-07.04, ADR-0005).

## 1. Why this review is needed

- Version 1 includes local browser search on the user's computer across job portals (owner's decision, ADR-0005). The app opens pages that the user's own browser would open, with the user's connection, and reads the offers on them.
- Many portals' terms restrict automatic access, scraping or reuse of content, whatever the database-law position is. The owner's own reading (in the plan) is that this is a real risk and cannot be assumed away. The plan cites two web articles; those were not verified for this draft.
- Some portal content may be a database protected under Polish and EU database rights (ustawa o prawie autorskim, art. 2 ust. 2 pkt 9; dyrektywa 96/9/WE). `TO-VERIFY`.
- Offers are third-party content. The product shows them to the user and scores them; it must not redistribute them (ADR-0005).

## 2. Candidate portals (not a list of approved portals)

The candidate list below comes from the plan. The first six for version 1 are to be chosen after plan task C-00.04. Nothing here means the portal has been contacted or agreed.

| Portal | Type | Used for | Terms link checked | Questions for the lawyer |
|---|---|---|---|---|
| pracuj.pl | General job board | Local browser search | [not checked] | See section 3 |
| OLX Praca | General classifieds | Local browser search | [not checked] | See section 3 |
| Indeed Polska | Aggregator | Local browser search | [not checked] | See section 3 |
| NoFluffJobs | IT job board | Local browser search | [not checked] | See section 3 |
| JustJoin.it | IT job board | Local browser search | [not checked] | See section 3 |
| GoWork | Job board | Local browser search | [not checked] | See section 3 |
| Centralna Baza Ofert Pracy (oferty.praca.gov.pl) | Public sector | CBOP adapter, only after the ministry's written answer (plan C-00.08) | [not checked] | Official route, licence and data use (section 4) |
| Greenhouse, Ashby, Lever | Company job-board APIs | Layer 1 (public API for company boards) | [not checked] | Are the public endpoints allowed for this use? |
| Polish ATS (SmartRecruiters, Teamtailor, Recruitee, Traffit, Workable) | Company job-board platforms | Layer 1 only if they publish a public API | [not checked] | Which have public APIs and what terms apply? |
| Remotive, WeWorkRemotely, Adzuna | Aggregators (from the owner's job-radar project) | Not in scope for Polish offers unless the owner decides | [not checked] | Terms and attribution rules |

## 3. Questions for each browser-search portal

1. Do the terms or the robots rules of the portal restrict automatic access, scraping or the use of a tool that reads pages on the user's behalf? Quote the clause.
2. Does the portal restrict use of its content for commercial products, or for any purpose beyond personal browsing?
3. Is there an API, feed or partnership route that the owner should use instead? Is there a fee?
4. Is storing the offer text (even for a short time, for scoring) allowed? For how long?
5. Is a user-initiated search, performed by the user's own app on the user's computer with rate limits, treated differently from a crawler? Does that depend on how the portal sees the product?
6. What is the portal's position on captcha, 403 and 429 responses, and on the app stopping when they appear? (The app stops; it does not bypass.)
7. Does the portal's contract with employers allow its offers to be shown to job seekers through a third-party product?
8. Is there a notice-and-takedown or cease-and-desist practice the owner should expect? What is the response plan?
9. Could the owner be liable for the user's use of the portal, and under which provisions (civil, unfair competition, database law, personal-data law)? `TO-VERIFY`.
10. Does the portal's privacy policy allow the user's data (from the portal account, if any) to be used this way? The app does not use portal accounts in version 1.

## 4. Questions for CBOP and public-sector data

1. Is there an official route to download offers from CBOP, and does it cover all occupations? The owner's reference (an instruction for a SOAP service about events) is not confirmed as an offers feed.
2. What are the terms for reuse of public-sector information (ustawa o ponownym wykorzystywaniu informacji sektora publicznego) for this product? `TO-VERIFY`.
3. Does the ministry allow the product to show offers and use them for scoring, and under what conditions? Is a written consent needed? (The owner's enquiry is plan task C-00.08.)

## 5. Questions on job intermediation and consumer law (related)

1. Does matching and presenting offers to a job seeker fall under rules for employment intermediation (ustawa o promocji zatrudnienia i instytucjach rynku pracy, or others)? `TO-VERIFY`.
2. Are fees charged to job seekers (the yearly licence) a problem under those rules? `TO-VERIFY`.
3. Are fake or suspicious offers the product flags covered by any obligations on the owner? `TO-VERIFY`.

## 6. Answers required before sale

For each portal in the first six, the lawyer's answer must be one of:

- **Allowed in version 1** (with which conditions),
- **Allowed only with a contract or written consent** (which contact),
- **Not allowed** (portal is removed from the list; the kill switch is set).

The result also decides the default on/off state per portal in the signed portal configuration (ADR-0005).

## 7. Sign-off

[Lawyer, date, portal-by-portal answers — to be completed. Not signed.]
