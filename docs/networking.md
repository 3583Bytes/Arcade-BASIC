# Terminal servers and clients

Arcade BASIC can use TCP from the command-line host: a program can listen for
clients, accept them, and exchange lines. A client can be `nc`, `telnet`, a
browser terminal, or another Arcade BASIC program.

This is an **extension**, not part of ISO/ECMA Full BASIC. It is a text
protocol: UTF-8 lines in both directions. The browser IDE and the desktop player
have no network; they report that network is not available.

> **Status: phases 1–2.** Safe defaults, limits, a local browser terminal, and
> deployment recipes are here. **There is no TLS in the language runtime yet.**
> A public server goes through a TLS proxy (nginx `stream`, for example). Do not
> expose the BASIC listener directly.

## Quick start

Run the echo server from this repository:

```sh
dotnet run --project src/ArcadeBasic.Cli -- serve examples/network/echo-server.bas --web
```

The CLI prints a local URL with a random token, for example:

```
web terminal: http://127.0.0.1:8090/?token=...
serving examples/network/echo-server.bas; press Ctrl+C to stop.
echo server on 127.0.0.1: 8080
```

Open the URL in a browser, connect to port 8080, and type a line. The page is a
local admin tool: it listens on `127.0.0.1` only.

Without `--web`, use a terminal client:

```sh
printf 'hello\n' | nc -w 1 127.0.0.1 8080
```

The reply is `echo: hello`.

Run the matching BASIC client in a second terminal:

```sh
dotnet run --project src/ArcadeBasic.Cli -- run examples/network/echo-client.bas
```

The examples are in [`examples/network/`](../examples/network/). They are CLI-only,
so the browser bundle does not include them.

## The functions

| Function | Returns | Notes |
|---|---|---|
| `TCPLISTEN(port [, bind$])` | channel or 0 | Binds a listener. `port` is 0–65535; 0 asks the OS for a free port. `bind$` defaults to `"127.0.0.1"`. |
| `TCPACCEPT(listener)` | channel or 0 | Non-blocking. 0 means no client is waiting, or the accept failed; check `TCPERROR$`. |
| `TCPCONNECT(host$, port)` | channel or 0 | Opens an outbound connection. Blocks up to 10 seconds. |
| `TCPPORT(listener)` | port or 0 | The actual bound port, useful after `TCPLISTEN(0)`. |
| `TCPREADY(connection)` | -1 or 0 | Non-blocking. -1 means a complete line is waiting. It does not consume the line. |
| `TCPCONNECTED(connection)` | -1 or 0 | -1 while the peer is connected. A closed peer reads 0, even with no bytes waiting. |
| `TCPADDRESS$(connection)` | string | The peer as `address:port`; IPv6 is bracketed. Behind a proxy this is the proxy, not the real client. |
| `TCPERROR$` | string | The last TCP failure, or `""`. A successful listen, accept, or connect clears it. |

A listener and a connection are ordinary file channels. Use the file I/O
statements you already know:

```basic
LET LISTENER = TCPLISTEN(8080)
IF LISTENER = 0 THEN PRINT "listen failed: "; TCPERROR$ : END

DO
  LET CLIENT = TCPACCEPT(LISTENER)
  IF CLIENT = 0 THEN
    SLEEP 0.05
  ELSE
    LINE INPUT #CLIENT: TEXT$
    PRINT #CLIENT: "you said: "; TEXT$
    CLOSE #CLIENT
  END IF
LOOP
```

`PRINT #` and `LINE INPUT #` are the normal text path. `INPUT #` also works:
it splits a line on commas. `WRITE #`/`READ #` need `RECTYPE INTERNAL` and do
not work on a TCP channel. `CLOSE #` stops a listener or closes a connection.

Listener and connection channels take the lowest free channel number (1–255).
If no channel is free, the function returns 0 and `TCPERROR$` says so.

## Text rules

- **UTF-8** in both directions.
- **Writes** end a line with CRLF (`\r\n`). `PRINT #` adds one line; a trailing
  semicolon uses `Write` and does not add CRLF.
- **Reads** accept LF, CRLF, or CR as the end of a line. A final partial line at
  end of stream is returned.
- **Telnet IAC bytes** (`0xFF` and its command/option bytes) are stripped, so
  `telnet` clients work. The bridge does not answer telnet negotiation.
- **NUL and other C0/C1 control characters are rejected**, except TAB. A bad
  byte closes the connection with error 7110.
- **One line is at most 64 KiB** (bytes). A longer line closes the connection
  with error 7105.

A program that reads one client at a time blocks other clients until it returns
to `TCPACCEPT`. The `chat-server.bas` example keeps up to eight clients and polls
each with `TCPREADY`.

## Limits and timeouts

| Limit | Default |
|---|---:|
| Connect | 10 s |
| One line, from its first byte to its newline | 10 s |
| Idle connection, between lines | 5 min |
| Send/write | 10 s |
| Line length | 64 KiB |
| Clients per listener | 64 |
| Pending backlog | 32 |
| Browser bridge message | 64 KiB |
| Browser HTTP request line / headers | 8 KiB / 100 headers, 64 KiB total |

A slow client, a slow line, or a client that stops reading is closed. The
program can catch the error with `WHEN EXCEPTION IN` or check `TCPREADY` and
`TCPCONNECTED` first. `TCPREADY` checks the same line and idle deadlines even
when no new byte arrives, so a polling loop cannot keep a stalled client alive.
A closed connection makes `LINE INPUT #` report end of file (error 7020).

The defaults are in `TcpLimits` (`src/ArcadeBasic.Runtime/TcpLimits.cs`). A host
can pass shorter values for tests.

## Errors

Network errors use the `71xx` range; they do not reuse the file errors in
`70xx`.

| Code | Meaning |
|---:|---|
| 7101 | The channel is a listener, not a connection. |
| 7102 | The channel is a connection, not a listener. |
| 7105 | The line is longer than the limit. |
| 7106 | The line took too long. |
| 7107 | The connection was idle too long. |
| 7108 | The send timed out or failed. |
| 7110 | Invalid UTF-8 or a rejected control character. |
| 7111 | The connection is closed or a read failed. |
| 7112 | The text to send is not valid UTF-8. |

Channel table errors keep their existing `70xx` codes (for example, 7006 for a
channel that is not open).

## Safe defaults

`TCPLISTEN` binds `127.0.0.1` unless you name another address. A program can
still call:

```basic
LET L = TCPLISTEN(8080, "0.0.0.0")
```

That bind is refused unless the host allows it:

- `arcade-basic run` is **loopback only**. A non-loopback bind returns 0 and
  `TCPERROR$` says `remote bind refused: use serve --allow-remote --behind-proxy`.
- `arcade-basic serve` allows a non-loopback bind only with **both**
  `--allow-remote` and `--behind-proxy`.
- `--allow-remote` without `--behind-proxy` is a startup error. This is
  deliberate: there is no built-in TLS yet.
- `--behind-proxy` only says a proxy is in front. It does not add TLS, inspect
  headers, or authenticate anyone. You must configure the proxy.

The default loopback bind is the safe choice. A program behind a proxy on the
same machine can keep it:

```sh
arcade-basic serve app.bas --behind-proxy
```

A program in a container behind another container's proxy must bind the
container interface and pass both flags:

```basic
LET L = TCPLISTEN(8080, "0.0.0.0")
```

```sh
arcade-basic serve app.bas --allow-remote --behind-proxy
```

Do not publish that port. The proxy reaches it on a private network; nothing
else should.

The same policy exists for a bundled native binary, which has no `serve`
subcommand and no web terminal:

```sh
ARCADE_ALLOW_REMOTE=1 ARCADE_BEHIND_PROXY=1 ./app
```

Setting either variable alone is a startup error. The values are `0/1`,
`false/true`, `no/yes`, or `off/on`; an empty value is false.

## The local browser terminal

`serve --web [port]` starts a bridge on `127.0.0.1`, default port 8090. It is a
**local admin tool**, not a public service. It serves:

- `/` — one fixed page;
- `/app.js` and `/app.css` — the page's own files;
- `/ports` — the program's current listening ports;
- `/ws?port=N` — one WebSocket to one listening port.

It serves no other files and cannot be used as a general local port proxy: the
WebSocket accepts only a port the program is currently listening on.

Security properties:

- Random 32-byte token in the URL printed by the CLI.
- The token sets an `HttpOnly`, `SameSite=Strict`, `Path=/` session cookie.
  Wrong or missing token gets 401.
- `Host` must be `127.0.0.1:<port>` or `localhost:<port>`.
- The WebSocket `Origin` must be the page's own origin.
- Strict CSP (`frame-ancestors 'none'`), no CORS, no framing, `nosniff`,
  `no-referrer`, `no-store`.
- HTTP request line 8 KiB, 100 headers, 64 KiB total, 5 s timeout.
- WebSocket text frames only; binary frames are rejected; 64 KiB maximum.
- A small cap on concurrent bridge connections.

Do not expose the bridge with a reverse proxy. If you need a public browser
client, build a separate HTTPS/WSS gateway with login, CSRF protection, secure
cookies, CSP and rate limits. That is a later phase.

## Deploying a public server

The recommended first release is:

1. The BASIC program listens on `127.0.0.1` (or a private container interface).
2. A reverse proxy terminates TLS and is the only public listener.
3. The process runs as an unprivileged user or in a hardened container.
4. The proxy, not the BASIC program, enforces client authentication if you need
   "our client only".

Templates are in [`docs/deploy/`](deploy/):

- `nginx.conf` — raw TCP with `stream` TLS 1.2/1.3 and a commented mTLS block.
- `Caddyfile` — HTTP/WebSocket with automatic HTTPS.
- `arcade-basic.service` — a systemd unit.
- `Dockerfile` — an unprivileged container image.

### Raw TCP: nginx `stream`

Use this for the line protocol (echo, chat, or your own protocol). The client
speaks TLS to nginx; nginx speaks plaintext to the BASIC program on loopback.

```nginx
stream {
    upstream arcade_tcp { server 127.0.0.1:8080; }

    server {
        listen 443 ssl;
        ssl_protocols TLSv1.2 TLSv1.3;
        ssl_certificate     /etc/letsencrypt/live/example.com/fullchain.pem;
        ssl_certificate_key /etc/letsencrypt/live/example.com/privkey.pem;

        proxy_pass arcade_tcp;
        proxy_connect_timeout 5s;
        proxy_timeout 10m;
    }
}
```

Keep `proxy_timeout` at or above the program's 5-minute idle timeout. Do not
enable `proxy_protocol`: this runtime does not parse the PROXY header.

Caddy needs the non-standard `caddy-l4` plugin for raw TCP. For a raw line
protocol, nginx `stream` or HAProxy is simpler.

For client certificates:

```nginx
ssl_verify_client on;
ssl_client_certificate /etc/nginx/client-ca.pem;
```

Then a client without a certificate cannot connect. A BASIC client in this
release cannot use TLS; use a TLS-capable client (`openssl s_client`,
`ncat --ssl`, or your own) until phase 3.

### HTTP/WebSocket: Caddy

The `http-server.bas` example speaks HTTP on `127.0.0.1:8082`. Caddy gets a
certificate automatically and proxies both HTTP and WebSocket upgrades:

```
example.com {
    reverse_proxy 127.0.0.1:8082
    header {
        Strict-Transport-Security "max-age=31536000; includeSubDomains"
        X-Content-Type-Options "nosniff"
        -Server
    }
}
```

For mTLS in Caddy, use its `tls { client_auth { ... } }` block (see the
template). Caddy's basic auth is not mTLS; use client certificates or a
forward-auth provider if "our client only" is the requirement.

### Firewall and process

- Allow only 80 and 443 publicly. Keep 8080/8082 on loopback or a private
  network.
- Run as an unprivileged user. The systemd unit uses `User=arcade` and
  `NoNewPrivileges`, `ProtectSystem=strict`, `ProtectHome`, and `PrivateTmp`.
- In a container, drop all capabilities, use a read-only root, add a writable
  data folder only if the program writes files, and set memory/CPU limits.
- Keep .NET patched.
- Put connection-rate limits at the proxy. For serious public traffic, add a
  WAF or DDoS service in front.

### Certificates

- nginx: use certbot (or your ACME client) and reload nginx after renewal.
- Caddy: automatic HTTPS and renewal; no separate cron job.
- Test with `openssl s_client -connect example.com:443 -servername example.com`
  and `testssl.sh`. TLS 1.0/1.1 should fail; TLS 1.2/1.3 should work; a wrong
  hostname, an expired certificate, or an untrusted self-signed certificate
  should fail.

### What the program sees

Behind any proxy, `TCPADDRESS$(client)` is the address of the proxy connection,
not the real client. This release does not parse the PROXY protocol. If the
program needs the real address, use application-level authentication or add a
header-aware HTTP gateway; do not trust a client-supplied address.

## Examples

| File | What it shows |
|---|---|
| [`network/echo-server.bas`](../examples/network/echo-server.bas) | `TCPLISTEN`, `TCPACCEPT`, `LINE INPUT #`, `PRINT #`; one client at a time. |
| [`network/echo-client.bas`](../examples/network/echo-client.bas) | `TCPCONNECT`, `TCPREADY`, `TCPCONNECTED`, interactive input. |
| [`network/chat-server.bas`](../examples/network/chat-server.bas) | Eight clients, line broadcast, `TCPREADY`, dropping a failed client with `WHEN`. |
| [`network/http-server.bas`](../examples/network/http-server.bas) | A fixed HTTP/1.0 response; put Caddy in front. |

Run a server with `serve`; run a client with `run`. Use `--web` only for the
local page.

## Troubleshooting

| Symptom | Check |
|---|---|
| `TCPLISTEN` returns 0 | `TCPERROR$`; is the port in use? Is a non-loopback bind missing the two flags? |
| The web page says "no listener" | The program has not reached `TCPLISTEN`, or the listener is on an address the bridge cannot reach (bind loopback or `0.0.0.0`). |
| The page says 401 | Open the exact URL printed by `serve --web`, including the token. The token changes when the process restarts. |
| A client connects but gets no reply | The program may be busy with another client. Use `TCPREADY` and a poll loop; see `chat-server.bas`. |
| `LINE INPUT #` reports end of file (7020) | The peer closed. Check `TCPCONNECTED`; catch the error with `WHEN`. |
| A slow client stops the server | The line/idle/send timeouts close it. Catch the error and continue. |
| The proxy cannot reach the program | The program is on `127.0.0.1` but the proxy is in another container. Bind `0.0.0.0` and pass both flags; do not publish the port. |
| `TCPADDRESS$` shows 127.0.0.1 | A host proxy is in front; this is expected. |

## Not in this release

- No `SslStream`, certificate flags, runtime mTLS, or `TCPCONNECT(..., "TLS")`.
- No public web terminal gateway.
- No password hashing or custom crypto in BASIC.
- No UDP, binary frames, or `PARACT` threads.

Built-in TLS and a BASIC TLS client are phase 3. Until then, use a TLS proxy and
a TLS-capable client.
