# Deploy templates for an Arcade BASIC terminal server

These are starting points, not a turnkey public service. Read
[../networking.md](../networking.md) first.

| File | Use |
|---|---|
| `nginx.conf` | Raw TCP with `stream` TLS 1.2/1.3, optional mTLS. |
| `Caddyfile` | HTTP/WebSocket with automatic HTTPS. |
| `arcade-basic.service` | systemd unit for an unprivileged process. |
| `Dockerfile` | Unprivileged, read-only container image. |
| `app.bas` | Container sample; binds `0.0.0.0` and is meant only for a private proxy network. |

## Before you start

- The runtime has **no TLS**. The proxy terminates TLS; the BASIC process speaks
  plaintext on loopback or a private network.
- A non-loopback bind needs **both** `--allow-remote` and `--behind-proxy`.
- The local web terminal (`--web`) is an admin tool on `127.0.0.1`. Do not
  publish it. These templates do not proxy it.
- `TCPADDRESS$` reports the proxy's address, not the real client. PROXY protocol
  is not parsed in this release.

## nginx (raw TCP)

1. Put the `stream` block in `/etc/nginx/nginx.conf` (the template is a full
   file) or in a file included from it.
2. Replace `example.com` and the certificate paths.
3. Run `nginx -t` and reload nginx.
4. Start the program on loopback:

   ```sh
   arcade-basic serve app.bas --behind-proxy
   ```

5. Test with a TLS client:

   ```sh
   openssl s_client -connect example.com:443 -servername example.com
   ```

6. For mTLS, uncomment the `ssl_verify_client` lines. A client without a
   certificate is refused. Keep the CA private key off the server.

## Caddy (HTTP/WebSocket)

1. Put the `Caddyfile` in `/etc/caddy/Caddyfile`; change `example.com`.
2. `caddy validate --config /etc/caddy/Caddyfile` and reload Caddy.
3. Run `arcade-basic serve examples/network/http-server.bas --behind-proxy`.
4. `curl -v https://example.com/` should return the fixed page over TLS.

Caddy obtains and renews certificates automatically. Raw TCP needs the
`caddy-l4` plugin; use nginx `stream` if you do not already run it.

## systemd

1. Create the user and folders:

   ```sh
   sudo useradd --system --home /var/lib/arcade --shell /usr/sbin/nologin arcade
   sudo install -d -o arcade -g arcade /opt/arcade /var/lib/arcade
   sudo install -m 0644 app.bas /opt/arcade/app.bas
   sudo install -m 0755 arcade-basic /usr/local/bin/arcade-basic
   ```

2. Copy the unit to `/etc/systemd/system/arcade-basic.service`, then:

   ```sh
   sudo systemctl daemon-reload
   sudo systemctl enable --now arcade-basic
   sudo systemctl status arcade-basic
   ```

3. The unit listens on loopback. If the program must bind a private interface
   (for example, a proxy in another container), add
   `--allow-remote --behind-proxy` to `ExecStart`, and do **not** publish that
   port.

4. Logs: `journalctl -u arcade-basic -f`.

## Container

Build from the repository root, because the CLI embeds files from
`desktop/player/`:

```sh
docker build -f docs/deploy/Dockerfile -t arcade-app .
```

Run it on a private network with the proxy:

```sh
docker network create arcade-net

docker run -d --name arcade-app --network arcade-net \
  --read-only --tmpfs /tmp \
  --cap-drop=ALL --security-opt no-new-privileges \
  --memory=256m --cpus=1 --pids-limit=128 \
  arcade-app

docker run -d --name arcade-proxy --network arcade-net \
  -p 443:443 -p 80:80 \
  -v /etc/letsencrypt:/etc/letsencrypt:ro \
  -v "$PWD/docs/deploy/nginx.conf:/etc/nginx/nginx.conf:ro" \
  nginx:stable
```

The sample `app.bas` binds `0.0.0.0`; the image passes both flags. The app port
has no host mapping, so only the proxy network can reach it. Change the nginx
upstream to `arcade-app:8080`.

If the program writes files, add a writable volume (for example
`-v arcade-data:/data` and `WORKDIR /data`) and keep the rest read-only. Do not
mount the Docker socket.

## Checklist

- [ ] Only 80/443 are public; the app port is loopback or private.
- [ ] The proxy is the only TLS endpoint; the app has no public certificate.
- [ ] The app runs as a non-root user (or non-root container user).
- [ ] `NoNewPrivileges`, read-only root, no added capabilities.
- [ ] Certificate renewal works; `openssl s_client` and `testssl.sh` pass.
- [ ] A slow, oversized, or non-reading client does not stop the server.
- [ ] `TCPADDRESS$` is not used as a security identity.
- [ ] The web terminal is not published.
