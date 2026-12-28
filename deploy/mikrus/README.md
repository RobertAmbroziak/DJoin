# Wdrożenie DJoin

```text
przeglądarka ── https://djoin.ambrodev.pl ── Azure Static Web Apps (Free, frontend)
            └─ https://djoin-api.ambrodev.pl ── Cloudflare Tunnel ── Mikrus (Docker: API + PostgreSQL)
```

## 1. Cloudflare Tunnel

Utwórz osobny tunel `djoin-api` i skopiuj jego token. Dodaj publiczny hostname `djoin-api.ambrodev.pl`, typ usługi `HTTP`, adres `app:8080`. Rekord DNS powstanie automatycznie.

## 2. Mikrus

```sh
git clone https://github.com/RobertAmbroziak/DJoin.git /opt/djoin
cd /opt/djoin/deploy/mikrus
cp .env.example .env
chmod 600 .env
openssl rand -hex 32    # POSTGRES_PASSWORD
openssl rand -hex 32    # SETUP_CODE
nano .env
docker compose config --quiet
docker compose up -d --build
docker compose ps -a
curl https://djoin-api.ambrodev.pl/api/health
```

Ostatnie polecenie powinno zwrócić `{"status":"ok"}`.

Hasło Postgresa jest ustawiane tylko przy pierwszym uruchomieniu. Późniejsza zmiana w `.env` nie zmieni go w bazie.

## 3. Azure Static Web Apps

1. Utwórz **Static Web App**: plan **Free**, źródło wdrożenia **Other**.
2. Skopiuj **Manage deployment token**.
3. W **Custom domains** dodaj `djoin.ambrodev.pl`. W Cloudflare dodaj rekord CNAME `djoin` do adresu `*.azurestaticapps.net` jako **DNS only**.

## 4. GitHub Actions

**Settings → Secrets and variables → Actions**

| Secret | Wartość |
|---|---|
| `AZURE_STATIC_WEB_APPS_API_TOKEN` | token z Azure |
| `VPS_SSH_PRIVATE_KEY` | prywatny klucz SSH do wdrożeń |
| `VPS_SSH_KNOWN_HOSTS` | klucz hosta Mikrusa, sprawdzony z panelem |

| Variable | Wartość |
|---|---|
| `VITE_API_BASE_URL` | `https://djoin-api.ambrodev.pl` |
| `VPS_SSH_HOST`, `VPS_SSH_PORT`, `VPS_SSH_USER` | dane SSH Mikrusa |
| `VPS_APP_PATH` | `/opt/djoin` |
| `DEPLOY_FRONTEND` | `true`, gdy Azure jest gotowy |
| `DEPLOY_API` | `true`, gdy Mikrus jest gotowy |

Bez dwóch ostatnich zmiennych wdrożenia się nie uruchamiają. Można je też wywołać ręcznie w zakładce **Actions**.

## 5. Pierwsze uruchomienie aplikacji

1. Wejdź na https://djoin.ambrodev.pl/setup, podaj `SETUP_CODE` i ustaw PIN. Po 10 nieudanych próbach adres jest blokowany na 15 minut.
2. Wpisz klucze YouTube i Spotify.
3. W Spotify Dashboard ustaw Redirect URI `https://djoin-api.ambrodev.pl/api/spotify/callback`.

## Utrzymanie

- **Nie używaj `docker compose down -v`**. Usuwa bazę i klucze, którymi zaszyfrowane są ustawienia.
- **Zmiana tabel:** aplikacja nie ma jeszcze migracji. Schemat powstaje tylko w pustej bazie.
- **Kopia bazy:** `docker compose exec -T postgres pg_dump -U djoin djoin > djoin.sql`. Zawiera dane uczestników i sesji, więc nie wrzucaj jej do repo. Do odczytania ustawień potrzebny jest też wolumen `api-keys`.
- **Logi:** `docker compose logs -f app`
