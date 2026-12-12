# Changelog

What each release changed, for someone using Arcade BASIC. A release's notes on GitHub
are its section here (the release workflow copies it), followed by the commits since
the last one. Releases before 2.0.0 are on the
[releases page](https://github.com/3583Bytes/Arcade-BASIC/releases).

## Unreleased

(Renamed to the version when it's released.)

- **Terminal servers and clients**: `arcade-basic serve` runs a program that talks
  TCP. New `TCPLISTEN`, `TCPACCEPT`, `TCPCONNECT`, `TCPPORT`, `TCPREADY`,
  `TCPCONNECTED`, `TCPADDRESS$` and `TCPERROR$` use ordinary file channels with
  `PRINT #`, `INPUT #`, `LINE INPUT #` and `CLOSE #`: UTF-8 lines, CRLF writes,
  telnet IAC stripped, 64 KiB lines, with connect/line/idle/send timeouts and
  client caps. TCP is a CLI-only extension; the browser IDE and player have no
  network.
- **Safe network defaults**: a listener binds `127.0.0.1` unless the host allows
  a remote bind. `run` stays loopback-only; `serve` needs both `--allow-remote`
  and `--behind-proxy` for a non-loopback bind; bundled binaries read
  `ARCADE_ALLOW_REMOTE` and `ARCADE_BEHIND_PROXY`. There is no TLS in the runtime.
- **Local web terminal**: `serve --web [port]` starts a token-protected page on
  `127.0.0.1` that reaches only the ports the program is listening on. It checks
  Host, Origin, cookie, CSP and HTTP limits; it is an admin tool, not a public
  gateway.
- **Deployment kit**: [`docs/networking.md`](docs/networking.md) and
  [`docs/deploy/`](docs/deploy/) cover nginx `stream` TLS, Caddy, mTLS, systemd
  and an unprivileged container, plus certificate checks and the proxy-address
  limitation.
- **Examples**: `examples/network/` has echo server/client, chat and a fixed
  HTTP server. They are CLI-only, so the browser bundle leaves them out.
- **Save Project As**: *File → Save Project As…* — offered only while a bundled example
  is the project — writes every file, including its libraries and `resources/`, to a
  folder you choose and makes that folder the project. Without a folder picker it
  downloads a zip to unzip and open. A folder project doesn't have the item: it is
  already on the computer.
- **Pictures in a resource file**: `DATA FILE "resources/maze3d.pic"` includes a text
  resource's `DATA` items at that point in the program — compiled in, so runs, links
  and exported programs need no file at run time. A project's `resources/` and
  `images/` folders are listed in the Files panel (a folder you open, or a bundled
  example), click one to edit it in a tab — a `.pic` of `DATA` rows opens in the pixel
  editor — and Save writes it back; Save Project As keeps the relative paths. maze3d's
  nine palettes and textures moved to
  `examples/resources/maze3d.pic`.
- **Play on a phone**: on a touch screen the program's screen gets a pad over it — a D-pad,
  A for Space, Q to quit and Start for Enter — sending the keys programs already answer, so
  no game had to change. A program that only prints gets the pad under its output instead,
  and its buttons stay at least 44 px. A gamepad works on any screen (A or X, B, Start), and
  `?pad` shows the pad on a computer. The player page carries the pad too, so an exported
  game plays without a keyboard.
- **Install the IDE**: it installs from the browser (Install in Chrome and Edge, Add to Home
  Screen in Safari) and then opens with no connection — a service worker, started as the
  page loads, keeps the page and the runtime it loads, and still fetches new deploys when
  there is one.
- **The IDE has three views**, tabs under the toolbar: **Code** (the editor, with the
  debugger's Variables beside it), **Output** (the program's screen, as large as fits,
  what it prints, its input line) and **Console** (problems, and what each run did).
  Running shows Output; a pause or an error shows the code at its line; Alt+1, 2 and 3
  switch.
- **Export**: *File → Export…* makes your program a **Mac, Windows or Linux app**, or a
  **web page** to upload to itch.io or put on any website — a zip of a player and the
  compiled program, no source. The Mac app is signed ad hoc in the browser, so a Mac
  that downloads it offers Open Anyway; the dialog says how to open each the first time.
- **App icons**: an exported app (or web page) has an icon — a picture in the program
  (one named `icon` is chosen for you), its screen as it was last, a picture file, or
  Arcade BASIC's, a space invader. `arcade-basic build --desktop --icon <file>` takes a
  PNG, or an `.icns` or `.ico`; without one, a desktop app has Arcade BASIC's. The IDE
  has it as its tab's icon too.
- `arcade-basic build --desktop` on a Mac signs the Mac app ad hoc, so it opens on other
  Macs (after Open Anyway) rather than being called damaged.
- **`arcade-basic run` opens a program that draws in a window**, the desktop player's,
  when the player is next to `arcade-basic` (or `--player <path>`): it looks as it does in
  the browser, its files are the ones in the folder you ran it from, and what it prints
  and an error it stops with come back to the terminal. `--terminal` draws in the
  terminal as before, which is also where it draws without a player.
- **Graphics that look like an application's**: `SET TEXT HEIGHT` and `SET TEXT
  JUSTIFY` (the standard's) size text and place it — `"CENTER", "HALF"` centres a label;
  `SET TEXT FONT "SANS BOLD"` picks a font, and `TEXTWIDTH(s$)` says how wide text
  draws; `GRAPH AREA, ROUND r:` (and `LINES`) rounds corners; and a fourth value in `SET
  COLOR MIX` makes a colour see-through, for shadows and highlights.
- **Right-clicks**: `GET MOUSE x, y, s, b` says which button — 1 the left, 2 the right
  (or a Mac's Ctrl+click), 3 the middle — in the browser, the desktop player and a
  terminal. Without the fourth value `GET MOUSE` is about the left button, as before.
- **The Kanban board looks and works like an application**: rounded lanes and cards with
  shadows, text in sizes and weights, wrapped to fit, a progress bar, buttons, and help
  in a dialog over the dimmed board. It's worked with the mouse, not typed commands:
  click a card's ••• (or right-click it) for its menu — edit, move it to another lane or to
  the top or bottom, delete it, with Undo after; "+ Add a card" adds one after another;
  and the board's name opens a menu to start a new board, open one or save as, each
  with a dialog for the name — and the board that was open is the one it opens next time. (Without a mouse it still takes typed commands.) It's
  made with **`examples/ui.bas`**, a library of components any program can use
  (`LIBRARY "ui.bas"`): a theme, boxes, text that fits, buttons, badges, typing, menus
  that pop up, and dialogs. **`examples/ui-gallery.bas`** shows every part, each with
  the line of BASIC that draws it.
- **The language**, closer to the standard:
  - `DATA` takes unquoted strings, `DATA red, big apple, 3 apples`, as old listings
    write them (the editor colours them as strings).
  - `MOD(x, y)` and `REMAINDER(x, y)`, the standard's functions, as well as the
    operators `x MOD y` and `x REMAINDER y`.
  - `LBOUND(A)` and `UBOUND(A)`, and `UBOUND(M, 2)` for a dimension, give an array's
    bounds; they were recognised but couldn't be called.
  - Arrays pass to a `SUB` or `FUNCTION`: `SUB SORT(B())` (`M(,)` for two
    dimensions), `CALL SORT(A)`. The procedure works on the caller's array. Passing one
    was an error, and so was indexing an array parameter.
  - `RESTORE 200` goes on reading from line 200's `DATA`; it went back to the start.
  - Giving a value to an array's name (`INPUT A` when `A` is an array), a constant
    (`LET PI = 3`) or a function is an error at its line, where it was an internal
    compiler error, a crash (`FOR A = …`), or nothing at all (`LET A = 1`).
- The desktop player passes the app's name to the page as its title, and doesn't open a
  console window on Windows.

## 2.0.0

The biggest release so far: an IDE in the browser, one engine for everything, and a
language with mouse input, held keys, raster graphics and programs in several files.

### The IDE is in the browser

**[Open it](https://3583bytes.github.io/Arcade-BASIC/)** — nothing to install:

- an editor that checks your program as you type, with tabs, your own files (open,
  save, a whole folder), and six themes (QBasic blue and Commodore 64 among them);
- a debugger: breakpoints, stepping over, into and out, the variables as they change;
- a pixel editor for the pictures and textures kept in `DATA`, colour swatches and a
  palette, and a tune editor for `PLAY`;
- an outline and folding for long programs, and go to definition;
- sound, and the files programs write kept in the browser (File → Program files…);
- links that carry a whole program: one to open it in the editor, and a *play link*
  that opens straight into it, no editor.

### One engine

Every program now runs on the bytecode VM — in the browser, with `arcade-basic run`
(`vm` still works: it's the same), in the REPL, and in standalone binaries. The
tree-walking interpreter is gone.

- It's faster than the old `run`: up to 2.4× in our benchmarks, most with `OPTION
  ARITHMETIC NATIVE`.
- Deep recursion raises exception 5000 (past 100,000 calls), which `WHEN` can catch,
  instead of crashing `run`.
- The REPL keeps going after a line that stops with an error.

### The language

- **Programs in several files:** `LIBRARY "file.bas"` brings in another file's
  modules and procedures; modules have `PUBLIC` and `SHARE` variables, `DECLARE
  PUBLIC`, start-up code and their own `DATA` (ISO 10279).
- **Held keys:** `KEYDOWN(key$)`, for games that move while a key is down.
- **The mouse:** `LOCATE POINT` / `GET POINT` (ANSI X3.113) and `GET MOUSE x, y,
  state`.
- **Raster graphics and colours:** `MAT GRAPH CELLS` draws an array as an image (with
  see-through cells, for sprites); `SET` / `ASK COLOR MIX` change any of 256 colours.
- **`OPTION ARITHMETIC NATIVE`:** hardware doubles instead of exact decimals, for
  speed.
- **`RND`** gives the same sequence every run until `RANDOMIZE`; `RANDOMIZE n` repeats
  the sequence for `n`.
- **Fixes:** `STOP` and errors inside procedures end the program as they should; the
  `PRINT` column carries across statements and procedures; `CONTINUE` leaves the
  `WHEN` block protected, and a `WHEN` inside a handler no longer disturbs the
  exception it's handling; a `GOSUB` from a `WHEN` block returns into it; `FOR`
  evaluates its limit and step once; `MAT A = B` copies; `SQR(-1)`, `(-8) ^ 0.5` and
  their kind raise BASIC exceptions instead of crashing; `STR$` formats as `PRINT`
  does; arrays start at 1 without `OPTION BASE`.

### In the terminal

Graphics draw with box-drawing lines, block fills and Braille, in up to 256 colours,
and text over a filled area keeps its colour.

### Examples

- `maze3d.bas` — a first-person 3D maze with textured walls, floor and ceiling, and
  sprites; a program in three files.
- `kanban.bas` — a Kanban board for your own tasks that saves itself as you go: drag
  cards, edit them, move them with the keys.
- `editor.bas` — a text editor for your own files, with tabs and the mouse.
- The games have sound effects.

### Desktop apps (preview)

`arcade-basic build game.bas --desktop` makes a program a desktop app: a window with
just the program — a Mac `.app`, or a Windows or Linux executable. For now it needs
the desktop player built yourself (`desktop/player/build.sh`; see
[docs/building.md](docs/building.md)); a later release will include it.

### Removed

- The terminal IDE (`arcade-basic-ide`) and the Unity package: the browser IDE
  replaces them. Releases now ship the command-line tool, `arcade-basic`, for Linux
  (x64), macOS (Apple Silicon) and Windows (x64).
- For programs embedding Arcade BASIC: the tree-walking interpreter
  (`ArcadeBasic.Interpreter`). `BasicEngine` is now in `ArcadeBasic.Vm` and runs the VM.

### Compatibility

- Standalone binaries built with 1.0.x keep running (each carries its own VM); build
  them again to get this version's fixes. The bytecode format is now version 9.
- Building from source needs the .NET 10 SDK.
- `arcade-basic --version` now reports the release (1.0.x always said 1.0.0).
