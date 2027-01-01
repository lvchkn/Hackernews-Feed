# nginx

nginx (`nginx-be`) handles HTTPS and forwards API requests to `feed`, and site requests to `react-app`. `react-app` is not part of this repo's compose file.

## 502, or a CORS error in the browser

The browser may report `CORS header 'Access-Control-Allow-Origin' missing` along with status 502. **Fix the 502, not CORS.** The error page comes from nginx, which doesn't add the app's CORS headers.

1. See whether the app is running, and what nginx reports:

   ```bash
   docker compose -f docker-compose.production.yml ps -a
   docker compose -f docker-compose.production.yml logs --tail=20 nginx-be
   docker compose -f docker-compose.production.yml logs feed | grep -iE 'listening|fail|exception'
   ```

2. Find the cause:

   | nginx log | Meaning |
   | --- | --- |
   | `Connection refused`, `No route to host` | Wrong address, or the app isn't listening. `feed` should log `Now listening on: http://[::]:5245` |
   | `could not be resolved`, `host not found in upstream` | The container isn't running, or isn't on the same Docker network |
   | `upstream prematurely closed connection` | The request reached the app, which failed while handling it. Check the `feed` logs |

3. If the app is healthy, make nginx look up the addresses again:

   ```bash
   docker compose -f docker-compose.production.yml exec nginx-be nginx -t && docker compose -f docker-compose.production.yml exec nginx-be nginx -s reload
   ```

**Reload, don't restart.** If nginx can't find `react-app`, a restart takes everything down, while a failed reload keeps the current config running.

### Why it happens

With a plain `proxy_pass http://name`, nginx looks the name up only when it starts or reloads. A recreated container can get a new IP, and nginx keeps using the old one.

For `feed`, the config avoids this with `resolver` and a variable, so the address is looked up again every 10 seconds. Keep both when editing that block. `react-app` still uses a plain name, so reload nginx after recreating that container.

## Applying a config change

A deploy copies `nginx.production.conf` to the server, but `up -d` doesn't notice that its content changed. A reload may not pick it up either: the container can stay attached to the old copy of a file that was replaced.

1. Test the new file in a temporary container:

   ```bash
   docker compose -f docker-compose.production.yml run --rm --no-deps nginx-be nginx -t
   ```

   If this fails, stop here. The running nginx isn't affected. `host not found in upstream "react-app"` means `react-app` isn't reachable from this compose network, so recreating nginx would take the site down.

2. Recreate nginx. This interrupts traffic for a few seconds.

   ```bash
   docker compose -f docker-compose.production.yml up -d --no-deps --force-recreate nginx-be
   docker compose -f docker-compose.production.yml logs --tail=20 nginx-be
   ```

3. Check both the site and the API in the browser.

**To roll back**, restore the previous `nginx.production.conf` from git and repeat the steps. The file in git contains `%domain%` placeholders, which the deploy fills in with `prepareConfig.sh`, so do the same if you copy it by hand.
