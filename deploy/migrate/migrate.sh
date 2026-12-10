#!/bin/sh
# Prepares the database of a deployment in the order of deploy/sql/roles-and-grants.sql (report 2, 12.8.4):
#   1. the superuser creates the owner role and the database owned by it (only the first time);
#   2. the migrations run under the owner, so the owner owns every table, view and sequence;
#   3. the superuser grants the application role its rights;
#   4. the application role gets its password.
# Every step can run again: the script of migrations is idempotent and so is the grants script.
#
# Environment: PGHOST, PGPORT (5432), POSTGRES_USER (postgres), POSTGRES_PASSWORD, DB_NAME (zatyshok),
# OWNER_PASSWORD and APP_PASSWORD.
set -eu

: "${PGHOST:?PGHOST is not set}"
: "${POSTGRES_PASSWORD:?POSTGRES_PASSWORD (the superuser) is not set}"
: "${OWNER_PASSWORD:?OWNER_PASSWORD (zatyshok_owner) is not set}"
: "${APP_PASSWORD:?APP_PASSWORD (zatyshok_app) is not set}"
DB_NAME="${DB_NAME:-zatyshok}"
SUPERUSER="${POSTGRES_USER:-postgres}"

as_superuser() {
    PGPASSWORD="$POSTGRES_PASSWORD" psql -X -q -v ON_ERROR_STOP=1 -U "$SUPERUSER" "$@"
}

echo "migrate: 1/4 the owner role and the database $DB_NAME"
as_superuser -d postgres -v owner_password="$OWNER_PASSWORD" -v db="$DB_NAME" <<'SQL'
SELECT 'CREATE ROLE zatyshok_owner LOGIN'
 WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'zatyshok_owner') \gexec
ALTER ROLE zatyshok_owner PASSWORD :'owner_password';
SELECT format('CREATE DATABASE %I OWNER zatyshok_owner', :'db')
 WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = :'db') \gexec
SQL

echo "migrate: 2/4 the migrations under zatyshok_owner"
PGPASSWORD="$OWNER_PASSWORD" psql -X -q -v ON_ERROR_STOP=1 -U zatyshok_owner -d "$DB_NAME" \
    -f /migrate/migrations.sql > /dev/null

echo "migrate: 3/4 the rights of zatyshok_app"
as_superuser -d "$DB_NAME" -f /migrate/roles-and-grants.sql > /dev/null

echo "migrate: 4/4 the password of zatyshok_app"
as_superuser -d "$DB_NAME" -v app_password="$APP_PASSWORD" <<'SQL'
ALTER ROLE zatyshok_app PASSWORD :'app_password';
SQL

echo "migrate: done"
