# Releasing

Pushing to `main` is the release. There is no version number to edit: each image is tagged with the SHA of its commit. Git tags such as `v3.0.0` are optional and don't affect deploys.

## What a push to `main` does

The [`ci` workflow](../../.github/workflows/ci.yml) runs these steps and stops at the first failure:

1. Builds the solution and runs the tests.
2. Builds the image and pushes it as `hnfeed:<commit SHA>`.
3. Copies the compose file, nginx config, `.env` and backup script to the server.
4. Pulls the image and [backs up the database](postgres-backup-restore.md#making-a-backup).
5. Runs `up -d`. The API applies new migrations when it starts.
6. Requests `/api/tags` through nginx for up to about 2 minutes, until it responds.

Pushes that only change docs are skipped. If several pushes are waiting, only the newest is deployed.

**nginx config changes are copied but not applied.** The run shows a warning when the latest push changed the file. Follow [nginx.md](nginx.md#applying-a-config-change).

To see which commit is live, check the `production` environment under Deployments on GitHub, or run this on the server:

```bash
docker compose -f docker-compose.production.yml ps feed
```

## When a deploy fails

| Failed step | State of production | What to do |
| --- | --- | --- |
| Tests or image | Unchanged | Fix it and push again |
| Image pull or backup | The old version is still running, but the new files are already on the server. **Don't run `up -d`**, as it would start the new version without a backup | Read the error, fix the cause, then re-run the failed job. If Postgres isn't running, see [below](#postgres-isnt-running-or-the-server-is-new) |
| API check | The new version was started but doesn't respond | See below |

If the API check failed, look at the app on the server:

```bash
docker compose -f docker-compose.production.yml ps -a
docker compose -f docker-compose.production.yml logs --tail=50 feed
```

For a 502, see [nginx.md](nginx.md#502-or-a-cors-error-in-the-browser). If you can't fix it quickly, roll back.

### Postgres isn't running, or the server is new

The backup needs a running Postgres, so the deploy stops before `up -d`. This is on purpose: starting everything could hide a missing database behind a new, empty one. By then the files are on the server, so start only Postgres by hand.

1. On an existing server, find out why it stopped. If its major version or volume changed, follow [postgres-upgrade.md](postgres-upgrade.md) instead.

   ```bash
   docker compose -f docker-compose.production.yml ps -a postgres
   docker compose -f docker-compose.production.yml logs --tail=50 postgres
   ```

2. Start only Postgres:

   ```bash
   docker compose -f docker-compose.production.yml up -d --wait postgres
   ```

3. Check the data:

   ```bash
   docker compose -f docker-compose.production.yml exec postgres sh -c \
     'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "ANALYZE;" -c "SELECT relname, n_live_tup FROM pg_stat_user_tables ORDER BY 2 DESC;"'
   ```

   - **Existing server:** you should see the usual tables and row counts. If not, stop and follow [The database looks empty](postgres-backup-restore.md#the-database-looks-empty).
   - **New server:** it's empty. To bring data over, [restore a backup](postgres-backup-restore.md#restoring) now, before the app creates its tables.

4. Re-run the failed deploy job.

A new server also needs the certificates that `nginx.production.conf` refers to, and a reachable `react-app`. Without them nginx doesn't start, and the API check fails.

## Rolling back

First check whether the release contained a migration:

```bash
git diff --stat <previous SHA> <released SHA> -- Infrastructure/Migrations
```

**If it didn't**, or the old version can work with the new schema:

1. On the server, set `FEED_TAG` in `.env` to the previous commit's full SHA, from Deployments on GitHub. The last image from before SHA tags is `2.5.0`.
2. Start it:

   ```bash
   docker compose -f docker-compose.production.yml up -d feed
   ```

3. Revert the commit on `main`. Otherwise the next deploy brings the problem back.

**If the old version can't work with the new schema**, the database has to go back too. Anything written since the release's backup will be missing.

**Don't push to `main` or re-run a deploy until step 6.** A deploy overwrites the server's compose file, which would switch Postgres back to the old volume and hide everything written since the restore.

1. Stop the app: `docker compose -f docker-compose.production.yml stop feed`.
2. On the server, set `FEED_TAG` in `.env` as above.
3. On the server, give Postgres a new volume name in `docker-compose.production.yml`, such as `pgdata19b`, and start only Postgres. See [postgres-upgrade.md](postgres-upgrade.md#steps), steps 3 and 4, but keep the same image version.
4. Restore the dump that the release made before it started, and verify it. See [Restoring](postgres-backup-restore.md#restoring).
5. Start the app: `docker compose -f docker-compose.production.yml up -d feed`. Check it in the browser.
6. In the repo, revert the release **and** put the new volume name in `docker-compose.production.yml`. Push both to `main` together. Keep the old volume listed.

## Old images

Every deploy leaves the previous image on the server. To free space, list them and remove specific old ones. Keep the current and the previous one, and never use `prune`.

```bash
docker image ls ghcr.io/lvchkn/hnfeed
docker image rm ghcr.io/lvchkn/hnfeed:<old SHA>
```
