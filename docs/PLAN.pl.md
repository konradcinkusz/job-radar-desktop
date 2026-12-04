# Plan: "Kariera" — aplikacja na komputer dla szukających pracy w Polsce (dane lokalnie, AI przez API)

Stan na 2026-12-04. Zakres: wyłącznie osoby szukające pracy w Polsce (każdy zawód, także bezrobotni). Ten plan zastępuje wcześniejsze wersje (edycja Noda w kontenerze, własny model lokalny, WSL2).

## Decyzje właściciela

1. **Osobny produkt na sprzedaż w Polsce**, nie edycja Inference Node.
2. **Instalator na komputer użytkownika** (Windows). Dane (CV, profil, aplikacje) zostają na jego komputerze. **Brak modelu lokalnego**: AI działa wyłącznie przez zapytania API do chmury.
3. **Cena: 50 zł rocznie, kredyty API w środku** (wartość kosztowa kredytów w cenie do ustalenia, rząd 20–25 zł).
4. **Oferty:** wyszukiwanie przeglądarką na komputerze użytkownika we wszystkich portalach już w wersji 1, plus oferty dostarczone przez użytkownika, plus Centralna Baza Ofert Pracy po zgodzie ministerstwa. Przegląd prawny jest bramką przed startem sprzedaży.
5. **Aspire:** w AppHost (do pracy deweloperskiej) usługi serwerowe produktu są widoczne, ale zatrzymane (`.WithExplicitStart()`, Aspire 13.6.5 w repozytorium).
6. **Osobna aplikacja desktopowa w osobnym repozytorium.** Instalator to jeden plik `.exe`: aplikacja .NET jako samodzielny plik, bez pobierania stosu (bez Dockera, WSL2, modeli, obrazów). Po instalacji sieć służy tylko do zapytań AI przez bramkę, wyszukiwania ofert i podpisanych aktualizacji. Usługi serwerowe (bramka, zamówienia) są osobnym projektem po stronie sprzedawcy.

Odrzucone w tej wersji: kontener Kariery obok Noda, współdzielenie backendu Noda, WSL2 i Docker u użytkownika, wersja lokalna z własnym modelem (może wrócić później jako wariant premium).

## Dla kogo i jak wygląda

Każdy szukający pracy w Polsce, w każdym zawodzie; interfejs dla osób o niskich umiejętnościach cyfrowych (jeden duży krok na ekran, prosty język, pomoc przy polach). Produkt podpowiada i przygotowuje dokumenty, **nie obiecuje znalezienia pracy** i nie zastępuje doradcy zawodowego.

```
┌ Kariera ───────────────────────────────────────────────────────────┐
│  Dzisiaj │ Oferty │ Moje CV │ Ścieżki │ Aplikacje │ Rozmowa │ Ustawienia│
├────────────────────────────────────────────────────────────────────┤
│ Dzień dobry. Dziś 7 nowych ofert pasuje do Twoich kryteriów.        │
│  ▸ Magazynier-kompletator, Łódź, 5 200 zł brutto      pasuje: 82%   │
│     wymaganie: uprawnienia na wózki  → masz (CV, poz. 3)            │
│     wymaganie: praca zmianowa        → brak informacji w CV         │
│     [Dopasuj CV]  [Napisz list]  [Odrzuć]  [Dodaj do aplikacji]      │
│  ⚠ Oferta z żądaniem opłaty wstępnej: oznaczona jako podejrzana     │
├────────────────────────────────────────────────────────────────────┤
│ Asystent AI (nie człowiek, nie doradca zawodowy)  Kredyty: 38 z 50  │
└────────────────────────────────────────────────────────────────────┘
```

Zakładki: **Dzisiaj** (nowe oferty z uzasadnieniem), **Oferty**, **Moje CV** (fakty z cytatem, szablony, wersje), **Ścieżki** (kierunki zawodowe i szkolenia), **Aplikacje** (rejestr i przypomnienia), **Rozmowa** (przygotowanie), **Ustawienia** (kryteria, portale, kredyty, "Usuń wszystko").

### Przebieg dla osoby bez pracy
1. **Rozmowa o sobie** (także praca dorywcza, opieka, wolontariat, uprawnienia, ograniczenia jako wybór z listy). Jeśli nie ma CV, CV powstaje z rozmowy.
2. **Profil kompetencji:** kod mapuje opisy na klasyfikację zawodów i umiejętności (Klasyfikacja zawodów i specjalności; ESCO jest otwarte i ma wersję polską; `TO-VERIFY`: licencje, aktualność).
3. **Ścieżki rozwoju:** 3–5 kierunków z dopasowaniem do profilu, **lukami**, przybliżonym popytem (źródło do weryfikacji: Barometr zawodów), krótkimi szkoleniami i uprawnieniami (Baza Usług Rozwojowych, finansowanie szkoleń przez urząd pracy np. Krajowy Fundusz Szkoleniowy: `TO-VERIFY`), informacją o rejestracji i świadczeniach z przepisem. Kod zestawia dane, model opisuje. Wybór należy do użytkownika.
4. **CV profilowane** pod kierunek i pod ofertę, ze zbioru zatwierdzonych faktów; nic spoza źródła, każda zmiana zatwierdzana.
5. **Szukanie ofert** (niżej), ocena: wymaganie → dowód w profilu → luka; ostrzeżenia o ofertach podejrzanych.
6. **Aplikacja:** CV i list pod ofertę, przygotowanie do rozmowy (pytania z oferty, odpowiedzi z własnych faktów), rejestr aplikacji; po odmowie wniosek "czego brakowało" wraca do kroku 3.

## Architektura

```
Komputer użytkownika (Windows, bez WSL2 i Dockera)               Chmura sprzedawcy (Fly.io, UE)
 Kariera.exe  (powłoka okna + WebView2, UI w procesie)  ──────►  Gateway (konta, licencje, kredyty,
   ├ lokalna baza SQLite, szyfrowana (klucz chroniony Windows)     routing do dostawców modeli,
   ├ wywiad, profil, ocena ofert, dokumenty (kod lokalnie)         tylko znane kroki aplikacji,
   ├ pseudonimizacja przed wysłaniem (lokalnie)                    treści nie zapisuje)
   ├ wyszukiwanie ofert: przeglądarka użytkownika (Edge/Chrome)  Usługa zamówień i płatności (licencja,
   └ aktualizacje: podpisane paczki (minisign)                     faktury VAT/KSeF)
```

- **Dane lokalnie, AI przez API.** Do chmury wychodzą tylko fragmenty potrzebne do kroku (np. akapit CV), z zamaskowanymi danymi osobowymi (pseudonimizacja z przywróceniem lokalnie). To nie jest "AI całkowicie lokalna": komunikacja i polityka prywatności muszą to mówić wprost (dane w UE, szyfrowane, nieużywane do trenowania, usuwalne).
- **Kod robi to, co kodowe** (daty, sumy, porównania, zestawienia, reguły jakości dokumentów), **model tylko pisze i streszcza** po zweryfikowaniu cytatem: to pozwala używać taniego modelu w większości kroków i utrzymać koszt kredytów.
- **Routing modeli per krok:** tani model do oceny ofert i ekstrakcji, mocniejszy do CV i listu (do zmierzenia w spike'u C-00.05).
- **Generowanie dokumentów:** silnik LaTeX z cv-maker jest za ciężki dla lekkiego instalatora (pełna dystrybucja TeX to setki MB). Rekomendacja: szablony odtworzone w HTML/CSS, PDF drukowany przez WebView2, plus eksport DOCX (wymagany przez wielu rekruterów i systemy ATS). Alternatywa: mały silnik TeX pobierający pakiety na żądanie. Do rozstrzygnięcia w spike'u C-00.07. Z cv-maker zostaje projekt układów, podział na rubryki i reguły jakości (jedna strona, jedno krótkie zdanie na punkt, język ogłoszenia, nic spoza źródła), nie pliki `.cls`.
- **Wyszukiwanie ofert przeglądarką** działa lokalnie, **bez pobierania Chromium**. Dwie opcje do zmierzenia w spike'u C-00.12: (a) silnik WebView2, który aplikacja i tak ma w oknie, sterowany przez protokół DevTools (`TO-VERIFY`), bez dodatkowego rozmiaru; (b) systemowy Edge/Chrome przez Playwright, ale pakiet Playwright niesie własny sterownik (rząd dziesiątek MB, niezmierzony), co powiększa instalator.
- **Instalator i rozmiar:** publikacja .NET jako samodzielny plik (self-contained) i instalator na użytkownika (np. Inno Setup lub MSIX; `TO-VERIFY`), bez pobierania stosu. Środowisko WebView2 jest na Windows 11 i większości Windows 10; instalator sprawdza je i dołącza mały bootstrapper, jeśli brakuje. Rozmiar instalatora (rząd kilkudziesięciu do ponad stu MB) nie został zmierzony; budżet rozmiaru ustala C-00.12.
- **Zabezpieczenie przed nadużyciem licencji:** licencja podpisana (weryfikacja offline), kredyty liczone po stronie bramki.

### Co się reużywa (na poziomie bibliotek)

| Potrzeba | Źródło w repozytoriach |
|---|---|
| Podpisy, licencje, weryfikacja paczek | `inference-polska-core`: `src/InferenceNode.Signing` (minisign, `LicenseFile`, `ManifestVerifier`) |
| Pseudonimizacja z przywróceniem, wykrywanie identyfikatorów (PESEL, NIP, adresy) | `src/InferenceNode.Pseudonymization` (zależy tylko od `ServiceDefaults`) |
| Okno aplikacji, tray, WebView2 | `tools/InferenceNode.Desktop` (WinForms + WebView2, zamykanie, certyfikat) |
| Pobieranie i weryfikacja plików, konfiguracja, logi, ścieżki | `tools/InferenceNode.Launcher.Core` (foldery `Downloads`, `Licensing`, `Logging`, `Paths`, `Config`; **bez** `Wsl`, `Stack`, `Doctor`) |
| Zamówienia, płatności, dostarczanie licencji | `src/InferenceNode.Licensing` (po stronie sprzedawcy) |
| Brama z kredytami, licznik zużycia, polityka kroków | projekt `ADR-0024` oraz `src/InferenceNode.Egress` (`Spend.cs`, `Upstreams`) jako punkt wyjścia |
| Silnik wywiadu, quote check, profile scope guard, protokół kryzysowy | `src/InferenceNode.Mas` (`Interview`, `ConsultationPrep`, scope guard): dziś część usługi; trzeba **wyodrębnić do biblioteki lub przepisać lekko** (decyzja C-00.11) |
| Oferty: tożsamość, deduplikacja, wygaszanie, zdrowie źródeł, raport | `job-radar`: `JobRadar.Core` |
| Adaptery ATS (Greenhouse, Ashby, Lever, Remotive, WeWorkRemotely, Adzuna), adaptery przeglądarkowe, tryb `fake`, wzorce prompt injection | `job-radar`: `JobRadar.Sources`, `config/criteria.yaml` |
| Reguły jakości CV, układy, rubryki | `konrad-cinkusz-cv-maker` (bez treści osobistej właściciela: zdjęcie, telefony, historia) |

Licencje szablonów do potwierdzenia: `altacv.cls` LPPL 1.3 (sprawdzone), `curve` i `modern` (niesprawdzone). Produkt na sprzedaż wymaga wpisu w `docs/legal/THIRD-PARTY.md`.

## Skąd oferty (warstwy)

Stan wiedzy: probe job-radar z 2026-11-13 sprawdził tylko źródła IT i zagraniczne; **żadne nie pokrywa ogółu zawodów w Polsce**. Każdy adapter ma flagę statusu prawnego (`official` / `licensed` / `user-initiated` / `browser-local` / `disabled`), a lista portali jest **konfiguracją w podpisanej paczce z wyłącznikiem po stronie sprzedawcy**, nie kodem.

| Warstwa | Źródła | Uwagi |
|---|---|---|
| 1. API tablic firm | Greenhouse, Ashby, Lever (adaptery są), polskie ATS (SmartRecruiters, Teamtailor, Recruitee, Traffit, Workable: do weryfikacji, które mają publiczne API) | Wąskie pokrycie (IT, duże firmy) |
| 2. Sektor publiczny | Centralna Baza Ofert Pracy (oferty.praca.gov.pl) | Najszersze pokrycie zawodów. Oficjalna ścieżka niepotwierdzona: [instrukcja](https://oferty.praca.gov.pl/portal/instrukcja_pobierania_danych_z_cbop.pdf) opisuje usługę SOAP dotyczącą zdarzeń; zbioru ofert na dane.gov.pl nie znaleziono. **Pisemne zapytanie do Ministerstwa Rodziny, Pracy i Polityki Społecznej** (C-00.08) |
| 3. Przeglądarka użytkownika (3b) | pracuj.pl, OLX Praca, Indeed Polska, NoFluffJobs, JustJoin.it, GoWork i inne | Decyzja właściciela: wszystkie portale w v1. Przeglądarka użytkownika, jego łącze, niski wolumen i odstępy, **przerwanie przy captcha lub 403 bez obchodzenia zabezpieczeń**, przełącznik użytkownika, wyłącznik portalu po stronie sprzedawcy, informacja o regulaminie portalu. Ryzyko pozostaje ryzykiem sprzedawcy |
| 4. Z inicjatywy użytkownika | wklejony link lub tekst, import alertów e-mail (plik lokalny), zapis z kart otwartych przez użytkownika | Najbezpieczniejsze prawnie; gwarantuje pokrycie dowolnego portalu |
| Zestaw wyszukiwania | gotowe frazy, filtry i odnośniki do wyszukiwarek portali i urzędu pracy, parametry alertów | Klika użytkownik, nic nie jest pobierane automatycznie |

Dlaczego warstwa 3 jest tu w lepszej pozycji niż w chmurze: działa na komputerze użytkownika, z jego łącza, a nie z adresów centrum danych. Ryzyko pozostaje: regulaminy wielu portali zakazują automatycznego dostępu niezależnie od praw do bazy ([PARP](https://www.parp.gov.pl/component/content/article/83315:web-scraping-jak-prawidlowo-korzystac-z-tresci-dostepnych-w-internecie), [RPMS](https://rpms.pl/web-scraping-czym-jest-czy-jest-legalny/)), systematyczne pobieranie może być istotną częścią bazy, a producent narzędzia może odpowiadać. Zebrane wyszukiwaniem, nie czytałem regulaminów portali. **Przegląd prawny (C-00.03) jest bramką przed sprzedażą (C-07.04), nie przed pracą nad kodem**; jego wynik może zawęzić listę portali albo wymusić umowy. Stały koszt: utrzymanie adapterów (zmiany układu stron, captcha), jeszcze nieoszacowany.

## Ekonomia przy 50 zł rocznie (przybliżenie, założenia do zmierzenia)

- 50 zł brutto = około 40,65 zł netto (VAT 23%), minus prowizja płatności (założenie: kilka procent).
- Kredyty w cenie (wartość kosztowa, np. 20–25 zł) to realny koszt, jeśli klient je zużyje; **niewykorzystane kredyty są marżą**. Zostaje rząd kilkunastu złotych na licencję przed hostingiem bramki, KSeF, obsługą prawną i wsparciem.
- Szacunek z ADR-0027 (niezmierzony): duża sprawa (~190 wywołań, ~0,6 mln tokenów) to około 0,1 USD na Haiku i 1,9 USD na Sonnet. Ocena jednej oferty to ok. 1/150 takiej sprawy, więc przy tanim modelu 20–25 zł starcza na tysiące ocen; przy mocniejszym modelu na setki. Kurs i aktualne cenniki do sprawdzenia.
- Wniosek: **cena jest wykonalna tylko przy routingu na tani model, limicie kredytów i prostym wsparciu.** Rentowność zależy od liczby klientów (stałe koszty) i średniego zużycia; zmierzyć w C-00.05 i C-00.06. Dobór pakietów dokupowanych kredytów jako dodatek.

## Zasady etyczne i prawne (do ADR przed kodem)

- **Przetwarzający dane (RODO):** przez bramkę sprzedawca staje się podmiotem przetwarzającym dane użytkownika (tak opisuje to ADR-0024); potrzebna umowa powierzenia, polityka prywatności i DPIA (`docs/legal/PRIVACY-DPIA.md` jako baza). Wybór regionu UE (np. przez Vertex AI lub Bedrock, ok. +10% według ADR-0024) albo dostawcy z przetwarzaniem w UE.
- **Warunki dostawców modeli:** odsprzedaż dostępu wymaga zgody (Commercial Terms D.4); produkt ze znanymi krokami, nie ogólny proxy, jest zgodny z A.1, ale potrzebne jest pisemne potwierdzenie (N-K.20, niezałatwione). Alternatywa: modele otwarte w UE, inni dostawcy. Polityka użycia zakazuje wykorzystywania osób w trudnej sytuacji ekonomicznej: cena przejrzysta, bez ciemnych wzorców, z jasnym zwrotem. Dokumenty "do złożenia" i doradztwo w sprawach pracowniczych mogą być obszarem podwyższonego ryzyka: `TO-VERIFY`.
- **Sprzedaż w Polsce:** prawa konsumenta (14 dni na odstąpienie, wyjątki dla treści cyfrowych, informacje przedumowne), VAT i faktury (KSeF), regulamin po polsku, kredyty jako przedpłata (zasady wygasania i zwrotów, VAT od bonów: do weryfikacji). Czy dopasowywanie ofert podpada pod regulację pośrednictwa pracy: `TO-VERIFY`, wstępnie narzędzie działa po stronie użytkownika.
- **AI Act:** narzędzie po stronie kandydata zasadniczo nie jest systemem rekrutacyjnym pracodawcy; kwalifikację (załącznik III) i obowiązek informowania (art. 50) potwierdza prawnik.
- **Metryki bez ocen osób** (skill `metric-ethics`): oceniana jest oferta względem kryteriów (z dowodem i pewnością), nie człowiek; brak "wyniku zatrudnialności".
- **Nic spoza źródła w dokumentach**, każda zmiana CV zatwierdzana, nagłówek "Asystent AI, nie doradca zawodowy".
- **Oferty są cudze:** attribution, brak redystrybucji treści, szacunek dla regulaminów.
- **Protokół kryzysowy** (ubóstwo, wyczerpanie, myśli rozpaczliwe): stałe karty z numerami i instytucjami pomocy (teksty weryfikuje psycholog), nic nie jest zapisywane.
- **Prompt injection w ofertach:** ogłoszenia są niezaufanym wejściem do modelu; wzorce z `criteria.yaml` job-radar i brak narzędzi w kroku oceny.

## Główne ryzyka

1. **Zgoda dostawcy modeli** na model biznesowy z kredytami (N-K.20); bez niej bramka nie może nieść prawdziwych danych. Plan B: inny dostawca lub modele otwarte w UE.
2. **Źródła ofert i regulaminy portali** (patrz wyżej): bramka prawna przed sprzedażą.
3. **Marża przy 50 zł**: do potwierdzenia pomiarem; ryzyko, że wsparcie klientów zje marżę.
4. **Utrzymanie adapterów portali** jako stały koszt.
5. **Wyodrębnienie logiki z Mas** (wywiad, quote check, scope guard) do lekkiej biblioteki to osobna praca, której dotąd nikt nie oszacował.
6. **Jakość taniego modelu poza IT**, po polsku, na CV osób o różnym wykształceniu: zmierzyć przed obietnicą.
7. **Windows only** w v1 (macOS później); skanowane CV bez tekstu wymagają OCR (rozważyć usługę systemową Windows lub krok z modelem).

## Fazy i zadania (grupa "Career", format `docs/spec/TASKS.md`)

Zadanie = jedna sesja, jedna gałąź, jeden PR, ≤ ~400 zmienionych linii. Poniżej identyfikatory, zależności i warunek ukończenia; pełne wpisy (Executor, Read, Files, Do, Accept, Verify) powstaną po zatwierdzeniu planu. Zadania prawne, zapytania do urzędu i testy na sprzęcie to praca człowieka.

| Id | Zadanie | Zależy od | Gotowe, gdy |
|---|---|---|---|
| **Faza 0: decyzje i spike'i** | | | |
| C-00.01 | ADR produktu Kariera (aplikacja lokalna + API, cena, rynek PL) | — | ADR zatwierdzony |
| C-00.02 | ADR bramki dla Kariery: zmiany względem ADR-0024 (kredyty w licencji, kroki Kariery) | C-00.01 | ADR zatwierdzony |
| C-00.03 | Przegląd prawny: regulaminy portali i baza danych, pośrednictwo pracy, konsument, AI Act, RODO (praca prawnika) | — | Notatka w `docs/legal/`, lista dozwolonych portali |
| C-00.04 | Spike: polskie źródła ofert (CBOP, polskie ATS, portale): format, limity, status prawny | C-00.03 | `docs/spikes/pl-job-sources.md` |
| C-00.05 | Spike: jakość i koszt tanich modeli przez API (klasy Haiku i modele otwarte UE) na syntetycznych CV i ofertach z dowolnych zawodów, po polsku | — | Raport z liczbami jakości i tokenów |
| C-00.06 | Rachunek jednostkowy z C-00.05: limit kredytów w cenie, routing modeli, próg rentowności | C-00.05 | Decyzja o limicie i routingu |
| C-00.07 | Spike: generowanie PDF/DOCX (WebView2 vs mały TeX) i licencje szablonów | — | Rekomendacja, wpis w `THIRD-PARTY.md` |
| C-00.08 | Zapytanie do ministerstwa o CBOP i do wybranych portali o feed lub umowę (praca właściciela) | C-00.03 | Odpowiedzi zapisane |
| C-00.09 | Spike: dane o zawodach i szkoleniach (Barometr zawodów, KZiS, ESCO PL, BUR, urzędy pracy): dostępność, licencje, format | C-00.03 | `docs/spikes/pl-occupation-data.md` |
| C-00.10 | Decyzja o dostawcy modeli: zgoda Anthropic (N-K.20) albo inny dostawca / modele otwarte UE | C-00.02 | Dostawca i region wybrani |
| C-00.11 | Układ repozytoriów i współdzielenie kodu: repozytorium aplikacji `kariera` (osobne, z własnym `AGENTS.md`, CI na laptopie), osobne lub wspólne repozytorium usług serwerowych; biblioteki z Mas, Signing, Pseudonymization, job-radar i cv-maker jako paczki NuGet, podmoduły albo kopia | C-00.01 | Decyzja zapisana |
| C-00.12 | Spike: instalator w jednym pliku `.exe` (self-contained, WebView2, rozmiar, instalator na użytkownika, podpis kodu i SmartScreen) oraz sterowanie wyszukiwaniem przez WebView2/DevTools zamiast Playwright | — | Zmierzony rozmiar, rekomendacja i budżet rozmiaru w `docs/spikes/` |
| **Faza 1: usługi serwerowe (chmura sprzedawcy)** | | | |
| C-01.01 | Szkielet bramki: konta, licencja (token), zatwierdzone kroki aplikacji, brak zapisu treści | C-00.02 | Test: żądanie spoza listy kroków odrzucone |
| C-01.02 | Licznik zużycia i kredyty (koszt, saldo, limity, blokada licencji) | C-01.01 | Test: kredyty schodzą wg zmierzonych tokenów |
| C-01.03 | Routing do dostawców i polityka modeli per krok (tani/mocny), region UE | C-00.10, C-01.01 | Test polityki per krok |
| C-01.04 | Ochrona przed nadużyciem: limity, wykrywanie anomalii, blokada pojedynczej licencji | C-01.02 | Test limitów |
| C-01.05 | Zamówienia, płatności, dostarczanie licencji (reuse `InferenceNode.Licensing`), faktury VAT/KSeF | C-00.01 | Zakup i licencja end-to-end (mock, potem prawdziwe) |
| C-01.06 | Wdrożenie Fly.io UE: sekrety, monitoring, kopie, runbook | C-01.01 | Środowisko stage działa |
| C-01.07 | AppHost: bramka i licencjonowanie jako zasoby widoczne, zatrzymane (`WithExplicitStart()`), test architektury | C-01.01 | Dashboard pokazuje zatrzymane zasoby; start jednym kliknięciem |
| **Faza 2: fundament aplikacji** | | | |
| C-02.01 | Nowe repozytorium `kariera`: rozwiązanie i powłoka (okno, WebView2, tray) na bazie `tools/InferenceNode.Desktop`, UI w procesie | C-00.11 | Aplikacja startuje bez Dockera i WSL2 |
| C-02.09 | Odcięcie współdzielonych bibliotek od Aspire i usług (np. `InferenceNode.Pseudonymization` zależy dziś od `ServiceDefaults`) tak, by działały w zwykłej aplikacji desktopowej | C-00.11 | Biblioteka buduje się i ma testy bez `ServiceDefaults` |
| C-02.02 | Lokalna szyfrowana baza (SQLite, klucz chroniony przez Windows), eksport/import, "Usuń wszystko" z nieodwracalnym usunięciem klucza | C-02.01 | Test: po usunięciu dane nieczytelne |
| C-02.03 | Klient bramki, pseudonimizacja przed wysłaniem (`InferenceNode.Pseudonymization`), zgoda, tryb offline | C-01.01, C-02.01 | Test: do bramki nie wychodzą PESEL/NIP/adres |
| C-02.04 | Aktywacja licencji (weryfikacja offline, `InferenceNode.Signing`), wyświetlanie kredytów | C-01.05, C-02.01 | Licencja niepodpisana odrzucona |
| C-02.05 | Szkielet UI po polsku (zakładki), lint prostego języka, parytet zasobów | C-02.01 | Test parytetu kluczy |
| C-02.06 | Profil scope guard `kariera` i protokół kryzysowy (wyodrębnione z Mas) | C-00.11, C-02.01 | Zestaw testów reguł, 0 fałszywych flag w szablonach |
| C-02.07 | Import CV: PDF z tekstem, DOCX, wklejenie; ścieżka dla skanów (OCR) | C-02.01 | Syntetyczne CV importuje się do tekstu |
| C-02.08 | Informacja o AI, zgoda i nagłówek "Asystent AI, nie doradca zawodowy" | C-02.05 | Obecne na wszystkich ekranach z AI |
| **Faza 3: profil, ścieżki, dokumenty** | | | |
| C-03.01 | Schemat i silnik wywiadu (moduły: cel, doświadczenie, umiejętności, ograniczenia, oczekiwania) | C-00.11, C-02.06 | Walidacja schematu przy starcie |
| C-03.02 | Wywiad "od zera" dla osoby bez CV (praca dorywcza, opieka, wolontariat, uprawnienia) | C-03.01 | CV powstaje z rozmowy, fakty z cytatem |
| C-03.03 | Ekstrakcja faktów z CV z cytatem i zatwierdzaniem | C-02.07, C-02.03 | 0 faktów bez cytatu (eval) |
| C-03.04 | Kryteria wyszukiwania z wywiadu (zawody, region, umowa, pensja, wykluczenia, próg) | C-03.01 | Kryteria zapisane lokalnie |
| C-03.05 | Profil kompetencji: mapowanie na KZiS/ESCO | C-00.09, C-03.03 | Przypadki z różnych zawodów mapują się z zadaną dokładnością |
| C-03.06 | Kierunki zawodowe: dopasowanie, luki, popyt, uzasadnienie z dowodem | C-03.05 | Każdy kierunek ma dowód i źródło popytu; bez ocen osoby |
| C-03.07 | Luki i propozycje szkoleń/uprawnień, wsparcie urzędu pracy (z przepisem) | C-03.06 | Wskazania z danych źródłowych, nie z pamięci modelu |
| C-03.08 | Szablony CV (HTML/CSS) z układów cv-maker, eksport PDF i DOCX | C-00.07 | Syntetyczne CV buduje się do PDF i DOCX |
| C-03.09 | Reguły jakości dokumentów jako testy (limit stron, jedno zdanie na punkt, brak liczb spoza źródła) | C-03.08 | Testy czerwone dla złamania reguł |
| C-03.10 | Wersje CV pod kierunek i pod ofertę, zatwierdzanie zmian | C-03.08, C-03.06 | Zmiana bez zatwierdzenia nie trafia do dokumentu |
| C-03.11 | List motywacyjny z faktów zatwierdzonych | C-03.10 | Eval: brak dopisanych faktów |
| **Faza 4: oferty** | | | |
| C-04.01 | Model oferty, deduplikacja, wygaszanie (z `JobRadar.Core`) | C-00.11 | Testy przeniesione zielone |
| C-04.02 | Oferty od użytkownika: wklejenie linku/tekstu, import alertów e-mail, normalizacja | C-04.01 | Oferta z dowolnego portalu trafia do oceny bez pobierania |
| C-04.03 | Ocena oferty względem kryteriów (dowód, luka, pewność), przypadki z różnych zawodów | C-03.04, C-03.03 | Test na przypadkach spoza IT |
| C-04.04 | Obrona przed prompt injection w ofertach | C-04.03 | Podłożona oferta nie zmienia oceny ani nie wywołuje narzędzi |
| C-04.05 | Wykrywanie ofert podejrzanych (opłata wstępna, brak wynagrodzenia, niezgodność) | C-04.03 | Reguły z przepisem, testy |
| C-04.06 | Zestaw wyszukiwania z profilu: frazy, filtry, odnośniki, parametry alertów | C-03.04, C-03.06 | Generowany kodem; odnośniki otwiera użytkownik |
| C-04.07 | Lokalne wyszukiwanie przeglądarką użytkownika: szkielet, limity wolumenu i odstępów, przerwanie przy captcha/403, przełącznik, lista portali z konfiguracji | C-04.01 | Test na stronach testowych: respektuje limity i przerywa przy blokadzie |
| C-04.08 | Adaptery przeglądarkowe pierwszych sześciu portali (kolejność wg C-00.04), na zapisanych stronach | C-04.07 | Testy na fixtures; odporność na zmianę układu mierzona |
| C-04.09 | Konfiguracja portali w podpisanej paczce z wyłącznikiem po stronie sprzedawcy i informacją o regulaminie | C-04.07, C-06.02 | Wyłączenie portalu zatrzymuje adapter po aktualizacji |
| C-04.10 | Adaptery ATS z job-radar (Greenhouse, Ashby, Lever) dla firm z Polską | C-04.01 | Testy w trybie `fake` |
| C-04.11 | Adapter CBOP po zgodzie ministerstwa | C-00.08 | Test na nagranych odpowiedziach; bez zgody nie startuje |
| C-04.12 | Widok "Dzisiaj" i harmonogram lokalny (zadanie Windows/tray, bez workflow w CI) | C-02.05, C-04.03 | Widok pokazuje ofertę z uzasadnieniem; po wyłączeniu zero ruchu |
| **Faza 5: rozmowa i aplikacje** | | | |
| C-05.01 | Przygotowanie do rozmowy (pytania z oferty, odpowiedzi z faktów) | C-04.03 | Eval: odpowiedzi tylko z faktów |
| C-05.02 | Symulator rozmowy (kod ocenia pokrycie wymagań, bez punktacji osoby) | C-05.01 | Brak wyniku dla człowieka |
| C-05.03 | Rejestr aplikacji, przypomnienia, eksport | C-02.02 | Dane w szyfrowanej bazie |
| **Faza 6: instalator i wydanie** | | | |
| C-06.01 | Instalator Windows w jednym pliku `.exe` (self-contained, na użytkownika), sprawdzenie WebView2, podpis kodu, odinstalowanie z usunięciem danych na życzenie | C-02.01, C-00.12 | Instalacja i odinstalowanie na czystym Windows; instalator mieści się w budżecie rozmiaru i niczego nie pobiera poza WebView2, gdy go brakuje |
| C-06.02 | Aktualizacje: podpisany manifest minisign, weryfikacja sha256 (`Launcher.Core/Downloads`) | C-06.01 | Uszkodzony plik odrzucony |
| C-06.03 | Kreator pierwszego uruchomienia: licencja, zgoda, krótki wywiad, wgranie CV | C-02.04, C-03.01 | Ścieżka działa na dwóch klasach sprzętu |
| C-06.04 | Model zagrożeń i przegląd bezpieczeństwa (dane lokalne, bramka, klucze, przeglądarka) | C-02.03, C-04.07 | Raport przeglądu bez blokad |
| C-06.05 | Test ręczny na Windows i na słabym komputerze (praca właściciela) | C-06.01 | Wpisy w `MANUAL-TESTS.md` |
| C-06.06 | Paczka diagnostyczna bez treści i proces wsparcia | C-06.01 | Brak danych osobowych w paczce |
| **Faza 7: sprzedaż w Polsce** | | | |
| C-07.01 | Regulamin, polityka prywatności, umowa powierzenia, informacje przedumowne po polsku (praca prawnika) | C-00.03 | Teksty zatwierdzone |
| C-07.02 | Cennik, kredyty (wygasanie, zwroty, VAT), strona sprzedażowa | C-00.06, C-07.01 | Decyzja właściciela o cenie |
| C-07.03 | Dokumentacja: instrukcja użytkownika, RUNBOOK, procedura usunięcia danych | C-06.01 | Dokumenty zgodne z kodem |
| C-07.04 | Pilotaż z kilkoma osobami, DPIA, **opinia prawna przed startem (portale, baza danych)**, decyzja o sprzedaży | C-06.05, C-07.01, C-00.03 | Raport z pilotażu i opinia prawna; lista portali zgodna z opinią |

Łącznie 64 zadania; kolejność wymaga zatwierdzenia. Zasady z `AGENTS.md`: fixtures syntetyczne, zero danych klientów i sekretów, kod i dokumenty po angielsku, teksty po polsku tylko w `Resources/*.pl.*`, bramka `dotnet build -warnaserror && dotnet test --filter "tier!=integration"`, **żadnych workflow uruchamianych automatycznie** (CI na laptopie właściciela).

## Miary sukcesu pilotażu

- 100% faktów w CV i liście z cytatem (twarda bramka).
- Odsetek zmian w CV odrzucanych przez użytkownika jako nieprawdziwe.
- Odsetek ofert uznanych za trafne; odsetek martwych linków.
- Czas od instalacji do pierwszego CV dopasowanego do oferty.
- Zużycie kredytów na użytkownika wobec założeń rentowności.
- Bez wskaźnika "ile osób znalazło pracę dzięki narzędziu" (nie da się uczciwie przypisać).

## Weryfikacja

1. Bramka standardowa dla przenoszonych i nowych projektów .NET.
2. Eval grounding na syntetycznych CV z różnych zawodów: 0 faktów bez cytatu (`ai-evals`).
3. Test: do bramki nie wychodzą PESEL, NIP ani adres (pseudonimizacja), a po "Usuń wszystko" dane są nieczytelne.
4. Test prompt injection: podłożona oferta nie zmienia oceny ani nie wywołuje narzędzi.
5. Test limitów wyszukiwania przeglądarką: odstępy, przerwanie przy captcha/403, lista portali z konfiguracji, wyłącznik sprzedawcy.
6. Test kredytów: zużycie zgodne z licznikiem tokenów, blokada po wyczerpaniu, brak zapisu treści po stronie bramki.
7. Instalacja i odinstalowanie na czystym Windows i na słabym komputerze; test z 5 osobami szukającymi pracy; przegląd bezpieczeństwa i opinia prawna przed sprzedażą.

## Otwarte pytania do właściciela

1. Wartość kosztowa kredytów w cenie 50 zł i polityka dokupowania.
2. Dostawca modeli (zgoda Anthropic czy modele otwarte w UE) i region danych.
3. Forma współdzielenia kodu i repozytorium Kariery (C-00.11).
4. Nazwa handlowa (czy "Kariera"; dostępność znaku towarowego i domeny).
5. Obsługa skanowanych CV (OCR) w wersji 1 czy później.
6. Budżet na prawnika (regulamin, portale, RODO) i na start.
