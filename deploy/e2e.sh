#!/bin/bash
# Test API w kontenerach djoin-e2e-* (Docker z kontenerami Linux). Najpierw: docker build -t djoin-test-app .
export MSYS_NO_PATHCONV=1
N=djoin-e2e; B=http://127.0.0.1:5099; F=https://djoin.ambrodev.pl
clean() { docker rm -f $N-app $N-pg >/dev/null 2>&1; docker volume rm $N-keys >/dev/null 2>&1; docker network rm $N >/dev/null 2>&1; }
trap clean EXIT; clean
docker network create $N >/dev/null
docker run -d --name $N-pg --network $N -e POSTGRES_DB=djoin -e POSTGRES_USER=djoin -e POSTGRES_PASSWORD=x postgres:17-alpine >/dev/null
for i in $(seq 40); do docker exec $N-pg pg_isready -h 127.0.0.1 -U djoin >/dev/null 2>&1 && break; sleep 0.5; done
run_app() {
  docker run -d --name $N-app --network $N -p 127.0.0.1:5099:8080 -v $N-keys:/app/keys \
    -e Database__Provider=Postgres -e "ConnectionStrings__Postgres=Host=$N-pg;Database=djoin;Username=djoin;Password=x" \
    -e App__FrontendUrl=$F -e App__PublicApiUrl=https://djoin-api.ambrodev.pl -e App__SetupCode=kod-testowy \
    -e App__BehindCloudflare=true -e DataProtection__KeysPath=/app/keys djoin-test-app >/dev/null
  for i in $(seq 60); do curl -sf $B/api/health >/dev/null && return; sleep 0.5; done
  echo "APP NIE WSTAŁA"; docker logs --tail 40 $N-app; exit 1
}
FAIL=0
chk() { if [[ "$2" == *"$3"* ]]; then echo "OK   $1"; else echo "FAIL $1 | oczekiwano: $3 | jest: ${2:0:300}"; FAIL=1; fi; }
r() { local m=$1 u=$2 d=$3; shift 3; curl -s -w ' [%{http_code}]' -X $m "$B$u" -H 'Content-Type: application/json' ${d:+-d "$d"} "$@"; }
run_app
chk "health" "$(r GET /api/health '')" '"status":"ok"} [200]'
chk "PIN bez kodu odrzucony" "$(r POST /api/setup/pin '{"pin":"123456"}')" '[401]'
chk "PIN za krotki" "$(r POST /api/setup/pin '{"pin":"1234","setupCode":"kod-testowy"}')" '[400]'
chk "PIN z kodem" "$(r POST /api/setup/pin '{"pin":"123456","setupCode":"kod-testowy"}')" '[200]'
chk "ponowne ustawienie kodem odrzucone" "$(r POST /api/setup/pin '{"pin":"999999","setupCode":"kod-testowy"}')" '[401]'
A='X-Admin-Pin: 123456'
S="$(r GET /api/setup/settings '' -H "$A")"
chk "redirect Spotify" "$S" 'https://djoin-api.ambrodev.pl/api/spotify/callback'
chk "adres ustalony" "$S" '"baseUrlFixed":true'
chk "CORS dla frontendu" "$(curl -si -X OPTIONS $B/api/sessions -H "Origin: $F" -H 'Access-Control-Request-Method: POST' -H 'Access-Control-Request-Headers: content-type,x-admin-pin')" "Access-Control-Allow-Origin: $F"
chk "CORS na bledzie" "$(curl -si $B/api/sessions/BRAK00/state -H "Origin: $F")" "Access-Control-Allow-Origin: $F"
X="$(curl -si $B/api/health -H 'Origin: https://evil.example')"; [[ "$X" == *Access-Control-Allow-Origin* ]] && { echo "FAIL obcy origin"; FAIL=1; } || echo "OK   obcy origin bez CORS"
chk "SignalR negotiate" "$(curl -si -X POST "$B/hubs/party/negotiate?negotiateVersion=1" -H "Origin: $F")" 'connectionToken'
H="$(r POST /api/sessions '{"name":"Test","nickname":"DJ"}' -H "$A")"; chk "sesja" "$H" '[200]'
C=$(sed -E 's/.*"code":"([^"]+)".*/\1/' <<<"$H"); T="X-Participant-Token: $(sed -E 's/.*"token":"([^"]+)".*/\1/' <<<"$H")"
G="$(r POST /api/sessions/$C/join '{"nickname":"Gosc"}')"; GT="X-Participant-Token: $(sed -E 's/.*"token":"([^"]+)".*/\1/' <<<"$G")"
for v in dQw4w9WgXcQ 9bZkp7q19f0 kJQP7kiw5Fk; do chk "dodanie $v" "$(r POST /api/sessions/$C/queue "{\"source\":\"youTube\",\"externalId\":\"$v\",\"title\":\"$v\"}" -H "$GT")" '[200]'; done
ST="$(r GET /api/sessions/$C/state '' -H "$GT")"; chk "stan" "$ST" 'kJQP7kiw5Fk'
ID=$(grep -oE '"id":"[0-9a-f-]{36}","source"' <<<"$ST" | tail -1 | cut -d'"' -f4)
chk "glos" "$(r POST /api/sessions/$C/queue/$ID/vote '{"value":1}' -H "$GT")" '[200]'
chk "gosc nie steruje" "$(r POST /api/sessions/$C/player/start '' -H "$GT")" '[403]'
chk "start" "$(r POST /api/sessions/$C/player/start '' -H "$T")" '[200]'
chk "nastepny" "$(r POST /api/sessions/$C/player/next '' -H "$T")" '[200]'
chk "vapid" "$(r GET /api/push/vapid '')" 'publicKey'
chk "podsumowanie (Postgres)" "$(r GET /api/sessions/$C/summary '' -H "$GT")" '[200]'
for i in $(seq 10); do r POST /api/setup/verify '{"pin":"zly"}' -H 'CF-Connecting-IP: 203.0.113.7' >/dev/null; done
chk "limit prob" "$(r POST /api/setup/verify '{"pin":"123456"}' -H 'CF-Connecting-IP: 203.0.113.7')" '[429]'
chk "inny adres dziala" "$(r POST /api/setup/verify '{"pin":"123456"}' -H 'CF-Connecting-IP: 203.0.113.8')" '[200]'
chk "wlasciciel katalogu kluczy" "$(docker exec $N-app ls /app/keys)" 'key-'
L1="$(docker logs $N-app 2>&1 | grep -iE 'fail:|crit:|exception' | head -5)"
docker rm -f $N-app >/dev/null; run_app
chk "PIN po wymianie kontenera" "$(r GET /api/setup/settings '' -H "$A")" '[200]'
echo "--- bledy w logach:"; echo "${L1:-brak}"; docker logs $N-app 2>&1 | grep -iE 'fail:|crit:|exception' | head -5
[ $FAIL = 0 ] && echo "WYNIK: PASS" || { echo "WYNIK: FAIL"; exit 1; }
