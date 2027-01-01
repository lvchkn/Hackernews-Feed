# Runbooks

Step-by-step procedures for running the service in production.

| Situation | Runbook |
| --- | --- |
| Releasing, a failed deploy, or rolling back | [release.md](release.md) |
| Changing the Postgres version | [postgres-upgrade.md](postgres-upgrade.md) |
| Making, checking or restoring a backup | [postgres-backup-restore.md](postgres-backup-restore.md) |
| The database looks empty | [postgres-backup-restore.md](postgres-backup-restore.md#the-database-looks-empty) |
| 502, or a CORS error in the browser | [nginx.md](nginx.md#502-or-a-cors-error-in-the-browser) |
| Changing the nginx config | [nginx.md](nginx.md#applying-a-config-change) |

## Conventions

Commands run on the server, in the folder the [deploy job](../../.github/workflows/ci.yml) copies files to:

```bash
cd ~/hnfeed-proj/hnfeed
```

`$POSTGRES_USER` and `$POSTGRES_DB` appear inside single quotes on purpose: the container fills them in, so you don't need to type credentials.

## Rules for production

- Never run `docker compose down -v`, `docker volume rm` or any `docker ... prune`. They can permanently delete the database.
- A successful pipeline on `main` deploys: it overwrites the server's compose, nginx and `.env` files, then runs `up -d`. Docs-only pushes don't deploy. Commit any change you made on the server before the next deploy, or it will be undone.
- Don't commit dumps, `.env` files, hostnames or credentials.
