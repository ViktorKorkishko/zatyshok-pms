#!/bin/sh
# Smoke test of a running deployment (report 2, figure 10.4): the API and its database answer through nginx,
# the staff workplace is served and a demo user signs in.
#   sh deploy/smoke-test.sh [http://localhost:8080]
set -eu
BASE_URL="${1:-http://localhost:8080}"
EMAIL="${SMOKE_EMAIL:-admin@zatyshok.ua}"
PASSWORD="${SMOKE_PASSWORD:-Zatyshok2026!}"

fail() { echo "smoke: FAIL - $1" >&2; exit 1; }

health=$(curl -fsS "$BASE_URL/health") || fail "GET /health does not answer"
[ "$health" = "Healthy" ] || fail "GET /health: $health"
echo "smoke: /health is Healthy"

curl -fsS "$BASE_URL/" | grep -q '<div id="root">' || fail "the staff workplace is not served at /"
curl -fsS "$BASE_URL/front-desk" | grep -q '<div id="root">' || fail "a page of the SPA is not served by its path"
echo "smoke: the staff workplace is served"

login=$(curl -fsS -H 'Content-Type: application/json' \
    -d "{\"email\":\"$EMAIL\",\"password\":\"$PASSWORD\"}" "$BASE_URL/api/v1/auth/login") \
    || fail "POST /api/v1/auth/login of $EMAIL"
token=$(printf '%s' "$login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')
[ -n "$token" ] || fail "no accessToken in the answer of the login"
echo "smoke: $EMAIL signed in"

curl -fsS -H "Authorization: Bearer $token" "$BASE_URL/api/v1/users" | grep -q '"items"' \
    || fail "GET /api/v1/users with the token of $EMAIL"
echo "smoke: GET /api/v1/users answers with the token"
echo "smoke: OK"
