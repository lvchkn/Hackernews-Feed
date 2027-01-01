# Backing up and restoring Postgres

## Making a backup

[`scripts/backup-postgres.sh`](../../scripts/backup-postgres.sh) dumps the database, reads the dump back to check it's complete, and deletes dumps older than 14 days. Settings are described at the top of the script.

Every deploy copies the script to the server and runs it before starting the new version. If the backup fails, the deploy stops and the old version keeps running.

To run it yourself, on the server:

```bash
./scripts/backup-postgres.sh
ls -lh ~/backups
```

If a dump is less than half the size of the largest existing one, the script keeps all old dumps and exits with an error, because the database may have lost data. If the shrink was intended, move the larger dumps elsewhere.

### Daily schedule

After one successful manual run (which also creates `~/backups`), add this with `crontab -e`:

```cron
0 3 * * * cd ~/hnfeed-proj/hnfeed && ./scripts/backup-postgres.sh >> ~/backups/backup.log 2>&1
```

Nothing sends an alert if it fails, so check `backup.log` and the date of the newest dump from time to time.

### Copying dumps off the server

A backup on the same server is lost along with the server. Pull the dumps to another machine regularly:

```bash
mkdir -p ~/hnfeed-backups
rsync -av --include='hnfeed-*.dump' --exclude='*' <user>@<server>:backups/ ~/hnfeed-backups/
```

Dumps contain user data, so store them somewhere private.

## Testing a backup

Restore into a temporary container that is separate from production. Do this occasionally, and before any upgrade. Use the same Postgres version as production.

```bash
docker run -d --rm --name hnfeed-restore-test -e POSTGRES_PASSWORD=test postgres:19.0-alpine
until docker exec hnfeed-restore-test pg_isready -h 127.0.0.1; do sleep 1; done

docker exec -i hnfeed-restore-test \
  pg_restore --no-owner --no-privileges --single-transaction -U postgres -d postgres < <file>.dump

docker exec hnfeed-restore-test psql -U postgres \
  -c 'ANALYZE;' -c 'SELECT relname, n_live_tup FROM pg_stat_user_tables ORDER BY 1;'

docker stop hnfeed-restore-test
```

## Restoring

The target must be an **empty** database, with `feed` stopped. If the current database has anything in it, restore into a new volume as in [postgres-upgrade.md](postgres-upgrade.md#steps), steps 3 and 4, instead of clearing it. Then commit the new volume name before the next deploy, or the deploy switches back to the old volume.

### 1. Find out which kind of dump you have

```bash
head -5 <file>
grep -nE '^(CREATE ROLE|CREATE DATABASE|CREATE TABLE|\\connect)' <file>
```

| What you see | Format |
| --- | --- |
| Starts with `PGDMP`, otherwise unreadable | Custom format, from the backup script |
| `PostgreSQL database dump`, no `CREATE ROLE` | Plain SQL from `pg_dump` |
| `PostgreSQL database cluster dump`, with `CREATE ROLE` | Plain SQL from `pg_dumpall` |

A SQL file should end with a "dump complete" line. If it has no `CREATE TABLE`, it holds no tables, or only data, and these steps won't work.

### 2. Restore it

**Custom format.** All or nothing: an error leaves the database empty.

```bash
docker compose -f docker-compose.production.yml exec -T postgres sh -c \
  'pg_restore --no-owner --single-transaction -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < <file>.dump
```

**Plain SQL from `pg_dump`.** Also all or nothing.

```bash
docker compose -f docker-compose.production.yml exec -T postgres sh -c \
  'psql -v ON_ERROR_STOP=1 --single-transaction -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < <file>.sql
```

**Plain SQL from `pg_dumpall`.** Don't use the command above: it stops at `role already exists` and restores nothing.

```bash
docker compose -f docker-compose.production.yml exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d postgres' < <file>.sql 2>&1 | tee restore.log
grep -E 'ERROR|FATAL' restore.log
```

- `role "..." already exists` and `database "..." already exists` are expected. Look into anything else.
- The data goes into the database named in the file's `\connect` line, which must match `POSTGRES_DB`.
- Don't run it twice on the same database.
- It can change the database password to the one in the backup. If `feed` then logs `password authentication failed`, set the password from `.env` again:

  ```bash
  docker compose -f docker-compose.production.yml exec postgres sh -c 'psql -U "$POSTGRES_USER" -d postgres -c "\password"'
  ```

### 3. Verify before starting the app

```bash
docker compose -f docker-compose.production.yml exec postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
  -c "ANALYZE;" -c "SELECT relname, n_live_tup FROM pg_stat_user_tables ORDER BY 2 DESC;" \
  -c "SELECT * FROM \"__EFMigrationsHistory\";"'
```

- **No tables:** the restore was rolled back or went into another database. Check the first error, and `\l+` for a database that is larger than the rest.
- **Tables, but no `__EFMigrationsHistory`:** don't start the app. It would try to create tables that already exist, and fail. This applies to dumps from before the first migration (`20251123001446_InitialCreate`), whose schema has to be reconciled by hand.
- **Older migrations only:** fine. The app applies the missing ones when it starts.

Then start the app with `docker compose -f docker-compose.production.yml up -d`.

## The database looks empty

The app creates missing tables at startup, so with a new, empty volume it runs normally but shows no data. The old data may still be on disk.

1. Stop the app with `docker compose -f docker-compose.production.yml stop feed`. **Don't delete or prune anything.**
2. Copy the latest backup off the server.
3. Look for other Postgres data folders:

   ```bash
   docker volume ls
   sudo find /var/lib /home /root /opt /srv -name PG_VERSION -not -path '*/base/*' \
     -exec sh -c 'for f; do d=$(dirname "$f"); echo "v$(cat "$f") $(du -sh "$d" | cut -f1) $d"; done' _ {} +
   ```

4. If one has a realistic size, copy that folder, start the **same major version** of Postgres on the copy, and dump it from there.
5. If there is none, restore the latest backup into a new volume.
