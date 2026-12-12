# Example Arcade BASIC programs

Open any of these in the [browser IDE](https://3583bytes.github.io/Arcade-BASIC/)
(File ▸ Examples), or run it from the command line:

```sh
dotnet run --project src/ArcadeBasic.Cli -- run examples/<file>.bas
# or, after `dotnet publish src/ArcadeBasic.Cli -c Release -r <RID> -o publish/cli`:
./publish/cli/arcade-basic run examples/<file>.bas
```

`maze3d`'s nine palettes and textures are in `resources/maze3d.pic`, a text picture
resource that `maze3d-textures.bas` includes with
`DATA FILE "resources/maze3d.pic"`. The CLI looks for it next to the file that names
it, so run the game from any folder; the browser IDE lists it under **▤ Files** and
opens it in the pixel editor when you click it.

| File             | Demonstrates                                    |
|------------------|-------------------------------------------------|
| `hello.bas`      | PRINT, IF/THEN/ELSE, FOR, ^                     |
| `factorial.bas`  | recursive FUNCTION                              |
| `fibonacci.bas`  | DIM array, FOR loop                             |
| `primes.bas`     | sieve, nested FOR, IF inside loop               |
| `strings.bas`    | LEN/MID$/LEFT$/RIGHT$/UCASE$/REPEAT$/CHR$/ORD   |
| `matrix.bas`     | MAT + / * / TRN / INV / PRINT                   |
| `exception.bas`  | WHEN/USE/END WHEN, CAUSE, EXLINE, EXTYPE, RETRY |
| `fileio.bas`     | OPEN / PRINT # / LINE INPUT # / CLOSE           |
| `formatted.bas`  | PRINT USING with picture strings                |
| `modules.bas`    | MODULE block, PUBLIC vs private declarations    |
| `pi.bas`         | Leibniz series, MOD, ABS, PI constant           |
| `mandelbrot.bas` | escape-time Mandelbrot as ASCII art — pure-compute benchmark (nested loops, `z=z*z+c`) |
| `guess.bas`      | INPUT loop, IF/ELSEIF/ELSE, EXIT DO             |
| `kanban.bas`     | a Kanban board for your own tasks that keeps itself in `kanban.board` (saved after every change, opened next time — or the board that was open, which `kanban.last` names), made with `ui.bas` (`LIBRARY "ui.bas"`): rounded lanes and cards with shadows, card text wrapped to fit (a selected card shows all of it), lanes that scroll, a progress bar, buttons, a help dialog over the dimmed board, laid out in points from ASK DEVICE SIZE; worked with the mouse (GET MOUSE, with its button): drag cards between lanes and up and down, double-click to edit one where it is, click its ••• (or right-click it) for its menu (move, delete, with Undo), and the board's name for another board (new, open, save as, in a dialog); without a mouse, a typed-command INPUT loop |
| `ui.bas`         | a library of the parts an application's screen is made of, for `LIBRARY "ui.bas"`: a dark and a light theme (`SET COLOR MIX`, with see-through colours for shadows), rounded boxes (`GRAPH AREA, ROUND`), outlines and shadows; text in sizes and fonts (`SET TEXT HEIGHT`, `FONT`, `JUSTIFY`) that's measured (`TEXTWIDTH`), cut to fit and wrapped; buttons that click themselves as they're drawn, badges and a progress bar; typing with a caret; menus that pop up (where the right button's pressed, `UIRIGHT`); a dialog panel over a dimmed screen. Arrays pass to its functions (`UIWRAP`'s lines) |
| `ui-gallery.bas` | every part of `ui.bas` on one screen, each panel with the line of BASIC that draws it: the dark and light themes, text sizes and fonts, the four kinds of button (and a count of clicks), badges and a progress bar, a paragraph wrapped to a width you change and a line cut to fit, a text field to type in, boxes lifted by their shadows, a menu (right-click anywhere), and a dialog over the dimmed screen that nothing behind answers (`UILOCK`) |
| `readyedit.bas`  | Ready Edit, a text editor for your own files: several open at once, each in a tab (click to switch, × to close, + for a new one); File, Edit and Tabs menus (click a title, or Esc and the arrow keys) with New/Open/Save/Save as/Close tab/Quit and Cut/Copy/Paste/Select/Select all (an editor-wide clipboard; with nothing selected, a whole line); every command is also Esc and a letter (Ctrl and the letter in a terminal), shown beside it on the menu — Select (B) selects from the keyboard alone; with a mouse (GET MOUSE) click to place the cursor, drag or Shift+click to select, double-click a word, drag the scroll bar; tab characters drawn out to stops of 4 (a faint →), Tab/Shift+Tab indent and undent selected lines, Enter keeps the indent; reopens last time's files from `readyedit.files`; reads to the end of a file by catching exception 7020 in WHEN; text in monospace cells laid out from ASK DEVICE SIZE |
| `startrek.bas`   | Super Star Trek (Ahl 1978) — GOSUB-heavy port   |
| `lunar.bas`      | Lunar Lander (Storer 1969) — physics simulation |
| `graphics.bas`   | §13 graphics: SET WINDOW/VIEWPORT, GRAPH LINES/AREA/POINTS/TEXT (render with `--svg`) |
| `invaders.bas`   | Space Invaders — real-time `KEYDOWN` (held keys) + `INKEY$` + `SLEEP` + §13 graphics; play-again on game over; persists a high score via `WRITE #`/`READ #` (RECTYPE INTERNAL) |
| `snake.bas`      | Snake — real-time `INKEY$` + `SLEEP` + §13 graphics; growing body array, food via `RND`, anti-reverse steering, play-again, high score via `WRITE #`/`READ #` (RECTYPE INTERNAL) |
| `breakout.bas`   | Breakout — real-time `KEYDOWN` (held keys) + `INKEY$` + `SLEEP` + §13 graphics; ball physics (wall/brick/paddle reflection, angle steered by paddle hit point), lives, play-again, high score via `WRITE #`/`READ #` (RECTYPE INTERNAL) |
| `tetris.bas`     | Tetris — real-time `INKEY$` + `SLEEP` + §13 graphics; piece table from `READ`/`DATA`, live 90° rotation via the `(r,c)->(c,-r)` transform, full-row clearing, levels, play-again, high score via `WRITE #`/`READ #` (RECTYPE INTERNAL) |
| `maze3d.bas`     | a program in three files: `LIBRARY "maze3d-level.bas", "maze3d-textures.bas"` brings in two modules — the map and the objects, and the textures and their colours — which set themselves up before the game runs (their `DATA` their own; the textures' pictures and colours are a resource, `resources/maze3d.pic`, included with `DATA FILE`) and share variables through `PUBLIC` / `DECLARE PUBLIC`. A first-person 3D maze, Wolfenstein-style — a ray cast per screen column (DDA grid stepping); each wall slice is a column of a 16 × 16 texture stretched over it with `MAT GRAPH CELLS`, and the floor and ceiling are textured a dot at a time (floor casting) and drawn as two cell arrays; a key and gems are sprites (scaled pixel art with see-through `-1` cells, hidden behind nearer walls, drawn farthest first); colours from `SET COLOR MIX` (darker copies for side and distance shading); find the key to unlock the door, gems add time; a fog-of-war minimap; `KEYDOWN` walking/turning + `INKEY$` + `SLEEP`, `OPTION ARITHMETIC NATIVE`, a time limit, play-again |
| `music.bas`      | Audio — `SOUND`, `BEEP`, `PLAY` (Music Macro Language); a Microsoft-BASIC/GW-BASIC dialect extension. Render to a WAV with `--wav out.wav` |

### Terminal network examples (CLI only)

These are in [`network/`](network/), not in the table above, and they are **not
available in the browser IDE or the desktop player**. They use the terminal TCP
extension; see [`docs/networking.md`](../docs/networking.md). Run a server with
`serve`, not `run`:

```sh
dotnet run --project src/ArcadeBasic.Cli -- serve examples/network/echo-server.bas --web
```

| File | Demonstrates |
|---|---|
| `network/echo-server.bas` | `TCPLISTEN` on `127.0.0.1`; `TCPACCEPT`; `LINE INPUT #` / `PRINT #`; one client at a time |
| `network/echo-client.bas` | `TCPCONNECT`; `TCPREADY`; `TCPCONNECTED`; interactive lines |
| `network/chat-server.bas` | eight clients, line broadcast, `TCPREADY` polling, dropping a failed client with `WHEN` |
| `network/http-server.bas` | a fixed HTTP/1.0 response with header caps; use a TLS proxy in front |

```sh
# client (server already running)
dotnet run --project src/ArcadeBasic.Cli -- run examples/network/echo-client.bas

# chat: two clients
printf 'hi from nc\n/quit\n' | nc -w 1 127.0.0.1 8081

# HTTP, then open http://127.0.0.1:8082/ (plaintext; Caddy adds TLS)
dotnet run --project src/ArcadeBasic.Cli -- serve examples/network/http-server.bas
curl -i http://127.0.0.1:8082/
```

They bind loopback by default. There is no TLS in the runtime; a public server
uses a proxy. `--allow-remote` needs `--behind-proxy` and is for a private
interface behind a proxy, never for publishing the BASIC port directly.

`resources/maze3d.pic` is not an example program: it is a text picture resource — `DATA`
rows of digits, the nine 16 × 16 pictures and their palettes, named by `!` comments — that
`DATA FILE` includes. Its data is compiled into the program, so an exported or native
build needs no file at run time.

To produce a self-contained native binary for any example:

```sh
./publish/cli/arcade-basic build examples/factorial.bas -o factorial
./factorial
```

## `startrek.bas` — Super Star Trek

The full Mike Mayfield / Bob Leedom / Dave Ahl Super Star Trek (Microsoft 8K
BASIC, March 1978), ported to Arcade BASIC. Recognisable commands:
`NAV`, `SRS`, `LRS`, `PHA`, `TOR`, `SHE`, `DAM`, `COM`, `XXX`.

```sh
dotnet run --project src/ArcadeBasic.Cli -- run examples/startrek.bas
```

Translation notes (preserved at the top of the source file):
- Original line numbers kept as labels, so the structure still maps 1:1 to
  the 1978 listing.
- `ON i GOTO L1,L2,...` expanded into explicit `IF i=k THEN GOTO Lk` chains.
- `IF cond THEN <line>` rewritten as `IF cond THEN GOTO <line>`.
- Inline `FOR ... NEXT` collapsed onto multiple lines (Arcade BASIC requires a
  newline after the FOR header).
- String concat `+` → `&` and the scalar/array name `N` renamed where it
  collided.

Porting this game surfaced (and we fixed) three latent bugs in the
interpreter/sema: GOSUB-from-inside-a-FOR-body never resumed the loop; RND
output occasionally produced scientific notation that BigDecimal.Parse
rejected; and implicit declarations inside DEF FN bodies allocated a fresh
local slot, breaking closure over program-level vars.
