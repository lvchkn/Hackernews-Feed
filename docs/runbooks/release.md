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
| Image pull or backup | The old version is still running, but the new files are already on the server. **Don't run `up -d`**, as it would start the new version without a backup | Read the error, fix the cause, then re-run the failed job |
| API check | The new version was started but doesn't respond | See below |

If the API check failed, look at the app on the server:

```bash
docker compose -f docker-compose.production.yml ps -a
docker compose -f docker-compose.production.yml logs --tail=50 feed
```

For a 502, see [nginx.md](nginx.md#502-or-a-cors-error-in-the-browser). If you can't fix it quickly, roll back.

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

**If the old version can't work with the new schema**, the database has to go back too. Stop `feed`, set `FEED_TAG` as above, and restore the dump made by the failed release into a new volume: see [Restoring](postgres-backup-restore.md#restoring). Anything written since that dump will be missing.

## Old images

Every deploy leaves the previous image on the server. To free space, list them and remove specific old ones. Keep the current and the previous one, and never use `prune`.

```bash
docker image ls ghcr.io/lvchkn/hnfeed
docker image rm ghcr.io/lvchkn/hnfeed:<old SHA>
```
