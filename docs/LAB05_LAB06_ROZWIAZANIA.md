# Lab 05 i Lab 06: rozwiązania i uzasadnienia

## Lab 05

### Etap 1. Reguły dla agentów AI
**Co:** `AGENTS.md` (mapa dokumentów, komendy, Plan → Red → Green, reguły warstw, CQRS, ACL, testy) oraz skrót w `.github/copilot-instructions.md`.

**Dlaczego tak:** pełne reguły są w jednym pliku, a Copilot dostaje skrót z odnośnikiem, żeby dwie kopie się nie rozjechały. Stara wersja kazała zwracać `409` przy innej treści z tym samym kluczem. Nowszy katalog błędów i kontrakt OpenAPI mówią `422`, więc reguła została poprawiona.

### Etap 2. Testy architektury
**Co:** `tests/Architecture/.../CleanArchitectureGuardTests.cs`, 7 metod, 19 przypadków dla trzech serwisów.

| Reguła | Pilnuje | Błąd, który zatrzymuje |
|---|---|---|
| FF-01 | Domain bez EF Core, ASP.NET, HTTP i innych warstw | technologia w logice biznesowej |
| FF-02 | brak publicznych setterów i zmiennych kolekcji; wyjątki `sealed` ze wspólną klasą bazową serwisu | ominięcie niezmienników |
| FF-03 | Application nie zna Infrastructure; handlery `internal sealed` | wywołanie logiki z pominięciem interfejsu |
| FF-04 | repozytoria, `DbContext` i ACL niepubliczne; obce DTO tylko w ACL | wyciek modelu bramki płatności |
| FF-05 | serwisy nie znają swoich projektów ani schematów SQL | ukryta zależność między mikroserwisami |

**Dlaczego tak:** nazwy i predykaty pochodzą z `fitness-functions.md`, punkt 2.4. Każdy test sprawdza też, że coś zbadał, bo test na pustej liście typów przechodzi zawsze.

### Etap 3. CQRS i CRUD (ProjectManagement)
**Co:** 6 komend (rejestracja, parametry, zrzut DOM, zakończenie, błąd, usunięcie) i 4 zapytania; kontroler tylko przekazuje je do handlerów. Stary `ProjectManagementService` usunięty.

**Dlaczego tak:** komenda ładuje śledzony agregat i woła metodę domenową, więc reguły działają zawsze. Zapytanie używa `.AsNoTracking()`, bo niczego nie zapisuje.

**Naprawione błędy zastane:** API nie startowało z SQL Server (`PendingModelChangesWarning`, relacja zmapowana dwa razy), a projekt ładował się bez swoich `Scopes`.

### Etap 4. Anti-Corruption Layer (AccountAndBilling)
**Co:** port `IPaymentGatewayPort` → fasada `PaymentGatewayAcl` → `PaymentGatewayTranslator` (samo mapowanie) i `HttpPaymentGatewayAdapter` (sama sieć).

| Obce | Nasze |
|---|---|
| `TX_AMT_CENTS` + `TX_CURR` | `MoneyAmount` (`19900`, `PLN` = 199,00 PLN) |
| `SUB_EXT_REF` (`sub_<guid>`) | `SubscriptionId` |
| `CARD_TOK_REF` | `PaymentToken` (odrzuca numer karty) |
| `TX_ID`, `TX_PROCESSED_EPOCH` | `GatewayTransactionId`, czas UTC |
| `PG_ERR_CODE` 05, 51 | `CardDeclinedException` |
| `PG_ERR_CODE` 91, nieznany, 5xx, timeout | `PaymentGatewayUnavailableException` |

**Dlaczego tak:** nieznany kod oznacza „nie wiadomo, czy pobrano pieniądze", a nie odmowę. Kwoty, których nie da się wyrazić w groszach, są odrzucane zamiast zaokrąglane. Waluty ograniczono do PLN, EUR, USD i GBP, bo np. JPY nie ma setnych.

**Red → Green:** `verification/lab5-acl-red.log` (16 z 16 czerwonych) i `verification/lab5-acl-green.log` (32 z 32 zielonych).

## Lab 06

### Etap 1. API zgodne z kontraktem i idempotencja (AuditAndCompliance)
**Co:** `POST /api/v1/compliance-evaluations`, `GET /api/v1/compliance-reports/{id}`, `POST /api/v1/compliance-reports/{id}/re-evaluations`; Scalar pod `/scalar/v1`; enumy jako tekst.

| Sytuacja z `Idempotency-Key` | Odpowiedź |
|---|---|
| nowy klucz | `201` |
| ten sam klucz i treść | ta sama odpowiedź i `Idempotent-Replayed: true` |
| ten sam klucz, żądanie jeszcze trwa | `409` i `Retry-After` |
| ten sam klucz, inna treść | `422 idempotency.payload_mismatch` |

**Dlaczego tak:** raport i rekord klucza z hashem SHA-256 zapisuje jedna transakcja, więc awaria nie zostawi jednego bez drugiego. Klucz główny w SQL rozstrzyga wyścig równoległych żądań. Nieudane żądanie zwalnia klucz, żeby klient mógł je poprawić.

### Etap 2. Docker Compose
**Co:** SQL Server, Redis, Kafka (KRaft), Kafka UI i dwa API. Każdy kontener ma healthcheck, a API startują dopiero, gdy infrastruktura jest zdrowa. Healthcheck SQL Server sprawdza też, czy bazy dają się otworzyć, bo sam `SELECT 1` odpowiada za wcześnie.

**Dlaczego tak:** obraz jest dwuetapowy (bez SDK w wyniku) i działa bez uprawnień roota. Porty są tylko na `127.0.0.1`, hasło tylko w `.env`, którego git nie śledzi. Redis jest dodatkiem: bez niego API czyta z SQL.

### Etap 3. Testy integracyjne
**Co:** 14 przypadków na prawdziwym SQL Server i Redis (Testcontainers), z prawdziwymi migracjami.

**Dlaczego tak:** baza InMemory nie sprawdza kluczy, transakcji ani migracji, a na nich stoi idempotencja. Test Redisa zmienia wiersz w SQL za plecami API i sprawdza, że odczyt nadal pochodzi z cache.

## Testy mutacyjne
Każda zmiana była robiona w kopii projektu, tylko po to, żeby sprawdzić, czy testy ją wykryją.

| Zepsuty kod | Czerwony test |
|---|---|
| publiczny setter w `MoneyAmount` | FF-02 |
| publiczna klasa `GatewayErrorDto` w ACL | FF-04 |
| publiczny `RegisterWebsiteCommandHandler` | FF-03 |
| zakomentowane mapowanie kodów 05 i 51 | 3 testy odrzuconej karty |
| usunięty `JsonStringEnumConverter` | `Evaluate_WhenValid_...PersistsInSqlServer` |
| zakomentowane porównanie hasha | `Evaluate_WhenKeyIsReusedWithTamperedBody_Returns422Problem` |

## Świadomie poza zakresem
- Stronicowana lista raportów, czwarta operacja kontraktu.
- Publikowanie zdarzeń: Kafka działa, ale żaden serwis jeszcze jej nie używa.
- Podsumowanie AI: `aiRemediationSummary` ma wartość `null`, na co kontrakt pozwala.
- Baza i endpointy w AccountAndBilling. Bramka płatności jest fikcyjna, testy podstawiają samą sieć.
- `Idempotency-Key` w `POST` serwisu ProjectManagement i jego klient HTTP do AuditAndCompliance.
- Ocena WCAG sprawdza wybrane reguły (alt, etykiety, tytuł, język, autocomplete, hasła). Kara 4 punktów za naruszenie to własna decyzja, bo dokumentacja jej nie podaje.

## Jak uruchomić
1. Otwórz `AccessAudit.sln` w Visual Studio i wybierz profil **All three services** (LocalDB, bez Dockera).
2. Testy: Test Explorer. `IntegrationTests` wymagają włączonego Dockera.
3. Całość w kontenerach: skopiuj `.env.example` do `.env`, zmień hasło, potem `docker compose up -d --build --wait`.

| Adres | Co |
|---|---|
| http://localhost:5252/scalar/v1 | Scalar w Compose (z Visual Studio: port 5242) |
| http://localhost:5250/api/projects | ProjectManagement w Compose (z Visual Studio: 5240) |
| http://localhost:8085 | Kafka UI |
