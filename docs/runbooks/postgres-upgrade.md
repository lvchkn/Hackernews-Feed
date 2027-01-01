# Upgrading Postgres

**Minor versions** (19.0 to 19.1) keep the same data format. Take a backup, change the image tag and run `docker compose -f docker-compose.production.yml up -d`.

**Major versions** (19 to 20) need the steps below. A new major version can't open the old data folder, so the data is dumped from the old version and restored into a new, empty volume. The old volume stays untouched as the way back.

## Volume path

The image changed where it keeps data in version 18:

| Version | Mount the volume at |
| --- | --- |
| 17 and older | `/var/lib/postgresql/data` |
| 18 and newer | `/var/lib/postgresql` |

With 18 or newer and the old path, the volume doesn't cover the data folder. Current images detect this and refuse to start.

## Steps

The API is down from step 1 to step 6.

1. **Stop the app** so nothing is written after the dump.

   ```bash
   docker compose -f docker-compose.production.yml stop feed
   ```

2. **Back up**, then copy the dump off the server. See [postgres-backup-restore.md](postgres-backup-restore.md#making-a-backup). Also save the row counts to compare later:

   ```bash
   docker compose -f docker-compose.production.yml exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
     -c "ANALYZE;" -c "SELECT relname, n_live_tup FROM pg_stat_user_tables ORDER BY 1;"' | tee rows-before.txt
   ```

3. **Edit `docker-compose.production.yml`**: new image tag and a **new volume name**. Keep the old volume listed. For example, for version 20:

   ```yaml
     postgres:
       image: postgres:20.0-alpine
       volumes:
         - pgdata20:/var/lib/postgresql
   # ...
   volumes:
     pgdata19: # previous version, kept for rollback
     pgdata20:
   ```

4. **Start only Postgres.** If the app starts first, it creates empty tables that clash with the restore.

   ```bash
   docker compose -f docker-compose.production.yml up -d --wait postgres
   docker compose -f docker-compose.production.yml exec postgres postgres --version
   ```

5. **Restore the dump and verify it.** See [Restoring](postgres-backup-restore.md#restoring). Compare the row counts with `rows-before.txt`. They are estimates for large tables, so small differences there are fine.

6. **Start the app** and check it in the browser.

   ```bash
   docker compose -f docker-compose.production.yml up -d
   docker compose -f docker-compose.production.yml logs --tail=50 feed
   ```

   For a 502, see [nginx.md](nginx.md#502-or-a-cors-error-in-the-browser).

7. **Commit the compose change before the next deploy.** Otherwise the deploy puts the old version and volume back. Update the other places that name a version too:
   - `Tests/Integration/TestServerFixture.cs`
   - `docker-compose.local.yml` (check the volume path as well)

## Rolling back

Put the old image tag, volume name and mount path back, then run `docker compose -f docker-compose.production.yml up -d`. Anything written since the upgrade exists only in the new volume and will be missing.

Keep the old volume until the new version has run without problems for a while and has its own backup stored off the server.
