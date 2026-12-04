**DRAFT FOR A LAWYER — not legal advice, not approved**

**PROJEKT DLA PRAWNIKA — nie jest poradą prawną i nie został zatwierdzony.** Każdy fragment oznaczony `TO-VERIFY` wymaga sprawdzenia przez prawnika przed publikacją.

---

# Polityka prywatności aplikacji Kariera

Wersja robocza: 2026-12-04. Obowiązuje po zatwierdzeniu. Dane w nawiasach [ ] to miejsca do uzupełnienia.

## 1. Kto jest administratorem i jak się z nami skontaktować

- Operator aplikacji Kariera: [NAZWA PODMIOTU], [ADRES], [NIP — tylko w stopce, nie w tym dokumencie], [KONTAKT DO SPRAW PRYWATNOŚCI].
- Inspektor ochrony danych: [do wyznaczenia lub: nie wyznaczono; TO-VERIFY, czy jest obowiązek].

## 2. Najważniejsze zasady (krótko)

- **Twoje dokumenty, fakty, profil, oferty i rejestr aplikacji są zapisane na Twoim komputerze**, w zaszyfrowanej bazie. Nie przechowujemy ich na naszym serwerze.
- **Sztuczna inteligencja działa przez nasz serwer pośredniczący** (proxy) w Unii Europejskiej. Do dostawcy modelu wysyłany jest tylko fragment tekstu potrzebny do jednego kroku, po zamaskowaniu danych osobowych (imię i nazwisko, PESEL, NIP, adres, e-mail, telefon i inne rozpoznane identyfikatory). Po odpowiedzi aplikacja przywraca dane lokalnie.
- **Zamaskowanie nie jest anonimizacją.** Tekst, który wysyłamy, nadal może zawierać dane osobowe w innej postaci. Dlatego opisujemy to w tej polityce.
- **Nie przechowujemy treści rozmów, CV, ofert ani odpowiedzi AI na serwerze.** Serwer zlicza tylko zużycie (np. liczbę wywołań i koszt w groszach) przypisane do licencji.
- **Nie obiecujemy, że znajdziesz pracę.** Aplikacja pomaga przygotować dokumenty i uporządkować poszukiwania. Nie jest doradcą zawodowym.

## 3. Jakie dane przetwarzamy i w jakim celu

| Dane | Gdzie są | Cel | Podstawa prawna (RODO) | Okres |
|---|---|---|---|---|
| Treść CV, fakty, profil, odpowiedzi z wywiadu, oferty, aplikacje, dokumenty | Tylko na Twoim komputerze | Działanie aplikacji | Art. 6 ust. 1 lit. b RODO (wykonanie usługi) — `TO-VERIFY` | Do usunięcia przez Ciebie („Usuń wszystko”) lub odinstalowania z usunięciem danych |
| Fragmenty tekstu wysłane do modelu AI (po zamaskowaniu) | Przetwarzane na serwerze proxy i u dostawcy modelu; serwer nie zapisuje treści | Wykonanie kroku, o który prosisz (np. ocena oferty, pismo) | Art. 6 ust. 1 lit. b RODO; zgoda z art. 6 ust. 1 lit. a RODO na wysyłanie, cofalna w ustawieniach — `TO-VERIFY` | Czas jednego zapytania; brak zapisu treści |
| Dane licencji (identyfikator licencji, data ważności) | Komputer i serwer | Aktywacja i sprawdzanie licencji | Art. 6 ust. 1 lit. b RODO | Czas trwania licencji i rozliczeń |
| Liczniki zużycia (liczba wywołań, koszt w groszach, data) | Serwer | Rozliczenie kredytów, ochrona przed nadużyciem | Art. 6 ust. 1 lit. b i f RODO — `TO-VERIFY` | [okres, np. 12 miesięcy: TO-VERIFY] |
| Dane rozliczeniowe i faktury (imię, nazwisko lub nazwa, adres do faktury, NIP) | Operator (system zamówień) | Zakup, faktura VAT, KSeF | Art. 6 ust. 1 lit. b i c RODO; przepisy o podatkach — `TO-VERIFY` | [okres z przepisów o rachunkowości: TO-VERIFY] |
| Dane z kontaktu z pomocą techniczną | Operator | Odpowiedź na zgłoszenie | Art. 6 ust. 1 lit. b lub f RODO — `TO-VERIFY` | [okres: TO-VERIFY] |

**Nie zbieramy** danych o Twojej aktywności w internecie poza tym, co jest potrzebne do wyszukiwania ofert na Twoim komputerze. Nie korzystamy z reklam ani z profilowania marketingowego. [TO-VERIFY: potwierdzić, że aplikacja nie wysyła statystyk ani raportów o awariach zawierających treść.]

## 4. Co dokładnie wychodzi z Twojego komputera

- Zamaskowany tekst jednego kroku (np. akapit CV albo tekst oferty).
- Klucz licencji (w trybie testowym: klucz demonstracyjny).
- Identyfikator kroku i rozmiar tekstu (potrzebne do działania i limitów).

Nie wychodzą: zaszyfrowana baza, klucz szyfrujący, pliki CV, dane logowania do portali, historia przeglądarki, pliki cookie.

## 5. Wyszukiwanie ofert na Twoim komputerze

Aplikacja może przeszukać strony wybranych portali ogłoszeń **z Twojego komputera i Twoim łączem**. Strony są pobierane lokalnie, a wynik zostaje u Ciebie. Gdy portal poprosi o potwierdzenie, że jesteś człowiekiem (captcha) albo zablokuje dostęp (błąd 403 lub 429), aplikacja zatrzymuje wyszukiwanie w tym portalu i nie próbuje obejść zabezpieczenia. Możesz wyłączyć każdy portal w ustawieniach. Zakres portali i ich status są do potwierdzenia przez prawnika (`TO-VERIFY`, zob. `docs/legal/PORTAL-TERMS-REVIEW.md`).

## 6. Dostawcy i podmioty przetwarzające

- **Dostawca modelu AI** — [nazwa dostawcy: TO-VERIFY], przetwarzanie w [region: TO-VERIFY]. Jest podpodmiotem przetwarzającym.
- **Hosting serwera pośredniczącego** — Fly.io, region w UE [TO-VERIFY: dokładny region i umowa powierzenia].
- **Operator płatności i system faktur** — [TO-VERIFY].

Z każdym podmiotem przetwarzającym zawieramy umowę powierzenia zgodnie z art. 28 RODO (`TO-VERIFY`). Dane nie są przekazywane poza Europejski Obszar Gospodarczy bez odpowiednich zabezpieczeń (`TO-VERIFY`: sprawdzić podstawę przekazania dla dostawcy modelu).

**Czy dostawca modelu używa wysłanych danych do trenowania modeli?** [TO-VERIFY: odpowiedź wynika z umowy z dostawcą i może się zmieniać; nie wolno tego obiecywać bez potwierdzenia na piśmie.]

## 7. Twoje prawa

Masz prawo do dostępu do danych, sprostowania, usunięcia, ograniczenia przetwarzania, przenoszenia oraz sprzeciwu, a także prawo do cofnięcia zgody (w ustawieniach aplikacji). Masz prawo wnieść skargę do Prezesa Urzędu Ochrony Danych Osobowych (adres do sprawdzenia przed publikacją: `TO-VERIFY`). Dane na Twoim komputerze usuwasz sam: w aplikacji wybierz „Usuń wszystko” albo odinstaluj aplikację z usunięciem danych. Po usunięciu klucza dane są nieczytelne także w kopiach pliku bazy.

## 8. Decyzje automatyczne i profilowanie

Aplikacja ocenia **oferty** względem kryteriów, które sam ustawiasz (np. zawód, miejscowość, rodzaj umowy). Nie ocenia Ciebie jako osoby, nie tworzy wyniku „zatrudnialności” i nie podejmuje decyzji wiążących wobec Ciebie. [TO-VERIFY: czy ocena oferty wymaga informacji z art. 13 ust. 2 lit. f RODO w tym zakresie.]

## 9. Bezpieczeństwo

Dane na komputerze są szyfrowane (AES-GCM, klucz chroniony przez system Windows). Serwer nie zapisuje treści. Połączenia z serwerem są szyfrowane (HTTPS). Kopia zapasowa jest tylko w postaci zaszyfrowanego eksportu z hasłem, które ustalasz sam; bez hasła nie odzyskamy danych.

## 10. Zmiany tej polityki

O istotnych zmianach poinformujemy w aplikacji przed ich wejściem w życie. [TO-VERIFY: okres wypowiedzenia i tryb zgody na zmiany.]

## 11. Dzieci i osoby wrażliwe

Aplikacja jest przeznaczona dla osób pełnoletnich szukających pracy w Polsce. [TO-VERIFY: czy dopuszczać osoby poniżej 18 lat i jakie zastrzeżenia.] Nie zbieramy danych wrażliwych w rozumieniu art. 9 RODO celowo; jeśli w rozmowie podasz takie informacje (np. o zdrowiu), są one przetwarzane tylko w zakresie potrzebnym do kroku, który uruchomiłeś, i nie są zapisywane na serwerze. [TO-VERIFY: pełna ocena w DPIA.]

## 12. Kontakt

[KONTAKT DO SPRAW PRYWATNOŚCI]
