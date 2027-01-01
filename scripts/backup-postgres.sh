#!/bin/bash
#
# Dumps the production database to a compressed file, checks it, and deletes old dumps.
# See docs/runbooks/postgres-backup-restore.md
#
# Optional environment variables:
#   COMPOSE_FILE    compose file to use          (default: docker-compose.production.yml)
#   BACKUP_DIR      where dumps are stored       (default: ~/backups)
#   RETENTION_DAYS  delete dumps older than this (default: 14)

set -euo pipefail

export COMPOSE_FILE="${COMPOSE_FILE:-docker-compose.production.yml}"
BACKUP_DIR="${BACKUP_DIR:-$HOME/backups}"
RETENTION_DAYS="${RETENTION_DAYS:-14}"

if ! [[ "$RETENTION_DAYS" =~ ^[0-9]+$ ]]; then
    echo "RETENTION_DAYS must be a whole number, got: $RETENTION_DAYS" >&2
    exit 1
fi

# Dumps contain user data, so only the owner may read them.
umask 077
mkdir -p "$BACKUP_DIR"

target="$BACKUP_DIR/hnfeed-$(date -u +%Y%m%dT%H%M%SZ).dump"
partial="$target.partial"
trap 'rm -f "$partial"' EXIT

# Size of the largest existing dump, to notice a database that has suddenly shrunk.
largest=0
for file in "$BACKUP_DIR"/hnfeed-*.dump; do
    [[ -f "$file" ]] || continue
    size=$(($(wc -c < "$file")))
    if ((size > largest)); then largest=$size; fi
done

# The variables are expanded inside the container, so no credentials are needed here.
# shellcheck disable=SC2016
docker compose exec -T postgres \
    sh -c 'pg_dump -Fc -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < /dev/null > "$partial"

# Reads the whole archive, so a truncated file fails here. (--list would only read its header.)
docker compose exec -T postgres pg_restore -f /dev/null < "$partial"

mv "$partial" "$target"
size=$(($(wc -c < "$target")))
echo "Backup written: $target ($size bytes)"

if ((size * 2 < largest)); then
    echo "WARNING: this dump is less than half the size of the largest existing one ($largest bytes)." >&2
    echo "The database may have lost data. No old dumps were deleted." >&2
    exit 1
fi

find "$BACKUP_DIR" -maxdepth 1 -type f -name 'hnfeed-*.dump' -mtime +"$RETENTION_DAYS" -print -delete
