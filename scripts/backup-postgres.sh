#!/usr/bin/env bash
# Encrypted-at-rest destination is recommended; pg_dump output is gzip-compressed and checksummed.
set -Eeuo pipefail
umask 077
: "${COMPOSE_FILE:=docker-compose.production.yml}"
: "${POSTGRES_USER:?Set POSTGRES_USER}"
: "${POSTGRES_DB:?Set POSTGRES_DB}"
: "${BACKUP_DIR:=./backups}"
: "${RETENTION_DAYS:=14}"
mkdir -p "$BACKUP_DIR"
exec 9>"$BACKUP_DIR/.backup.lock"
flock -n 9 || { echo 'Backup already running' >&2; exit 1; }
timestamp="$(date -u +%Y%m%dT%H%M%SZ)"
tmp="$BACKUP_DIR/.${POSTGRES_DB}-${timestamp}.sql.gz.tmp"
final="$BACKUP_DIR/${POSTGRES_DB}-${timestamp}.sql.gz"
trap 'rm -f "$tmp"' EXIT
docker compose -f "$COMPOSE_FILE" exec -T postgres pg_dump --no-owner --no-privileges -U "$POSTGRES_USER" -d "$POSTGRES_DB" | gzip -9 > "$tmp"
gzip -t "$tmp"
mv "$tmp" "$final"
sha256sum "$final" > "$final.sha256"
find "$BACKUP_DIR" -type f \( -name "${POSTGRES_DB}-*.sql.gz" -o -name "${POSTGRES_DB}-*.sql.gz.sha256" \) -mtime "+$RETENTION_DAYS" -delete
echo "Backup created: $final"
