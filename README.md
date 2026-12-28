# DJoin

Wspólna kolejka muzyki na imprezę: YouTube + Spotify, głosowanie 👍/👎, panel hosta, powiadomienia push, podsumowanie.
Stos: .NET 10 (ASP.NET Core + SignalR + EF Core: SQL Server lub PostgreSQL), React + TypeScript (Vite, PWA).

## Uruchomienie lokalne

```powershell
# 1. frontend -> build trafia do server/DJoin.Api/wwwroot
cd web; npm install; npm run build

# 2. backend (domyślnie SQL Server LocalDB, baza tworzy się sama)
cd ..\server\DJoin.Api; dotnet run
```
Otwórz http://127.0.0.1:5080. Przy pierwszym uruchomieniu przejdź do **Ustawień**: ustaw PIN i wpisz klucze API.

Tryb deweloperski z hot-reloadem: `dotnet run` w backendzie oraz `npm run dev` w `web` (http://127.0.0.1:5173, proxy do API).

PostgreSQL: w `appsettings.json` ustaw `"Database": { "Provider": "Postgres" }` i connection string `Postgres`.

## Konta i klucze (wpisywane w aplikacji, nie w kodzie)
| Co | Gdzie | Po co |
|---|---|---|
| YouTube Data API key | console.cloud.google.com → YouTube Data API v3 → API key | wyszukiwarka (bez klucza działają linki) |
| Spotify Client ID/Secret | developer.spotify.com/dashboard → Create app (Web API) | wyszukiwanie + sterowanie Spotify hosta |
| Spotify Redirect URI | skopiuj z ekranu Ustawień do Dashboardu | logowanie hosta |
| Spotify User Management | dodaj e-mail konta hosta | tryb deweloperski Spotify |

Klucze są szyfrowane (ASP.NET Data Protection) i trzymane w tabeli `Settings`.

## Test na telefonach
PWA, Wake Lock, push i logowanie Spotify wymagają **HTTPS**. Najprościej użyć tunelu, np.:
```powershell
devtunnel host -p 5080 --allow-anonymous     # albo: ngrok http 5080
```
Adres tunelu wpisz w Ustawieniach → „Publiczny adres aplikacji”, a jego `/api/spotify/callback` w Spotify Dashboard.

## Wdrożenie
Frontend: Azure Static Web Apps, API i PostgreSQL: Docker na VPS za Cloudflare Tunnel. Instrukcja: [deploy/mikrus/README.md](deploy/mikrus/README.md).

## Jak to gra
- Telefon hosta łączy się z głośnikiem BT w ustawieniach systemu, a w aplikacji zaznacza „Ten telefon jest odtwarzaczem”.
- YouTube gra w osadzonym odtwarzaczu na tym telefonie: ekran musi być włączony (Wake Lock), bo YouTube nie gra w tle.
- Spotify gra aplikacja Spotify na telefonie hosta (Premium), sterowana z serwera przez Web API.
- Kolejność: FIFO + głosy (1 głos netto = 1 pozycja). Utwór nigdy nie spada więcej niż N pozycji (suwak u hosta), więc każdy w końcu zagra.
  Host może przesuwać ▲▼, ustawić „Zagraj następny”, pomijać, pauzować i usuwać.
- Gdy kolejka jest pusta, a do końca utworu zostało < 60 s, wszyscy dostają powiadomienie (SignalR + Web Push).

