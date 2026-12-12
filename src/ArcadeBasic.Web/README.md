# Arcade BASIC in the browser

A small IDE for Arcade BASIC that runs in the browser: an editor with a tab per
program, and the program's screen beside it. Programs run on the bytecode VM,
compiled to WebAssembly with the plain .NET WebAssembly SDK (no Blazor). The page
(`wwwroot/main.js`) owns the loop: every animation frame it calls `BasicVm.Step`
for up to ~10 ms, waits out `SLEEP`s, shows `PRINT` output, asks for `INPUT`, and
replays the newest frame onto a `<canvas>`. Keys go to the program while the
canvas has focus, with exact held-key state for `KEYDOWN`.

**No network in the browser or player.** The IDE and the desktop player use a
null network provider: `TCPLISTEN` and `TCPCONNECT` return 0 and `TCPERROR$`
says network is not available. Terminal TCP is a command-line feature; run a
server with `arcade-basic serve` (see
[`docs/networking.md`](../../docs/networking.md)) and a client with `run`. The
IDE continues to send nothing anywhere.

The editor is [CodeMirror 6](https://codemirror.net) set up for BASIC:

- **Colours** from the engine's own reserved words and supplied functions, with
  line numbers after `GOTO`/`GOSUB`/`THEN` coloured as labels.
- **Three views**, tabs under the toolbar: **Code** (the editor, and the debugger's
  Variables beside it), **Output** (what the program shows: its screen, as large as
  fits, once it draws; what it prints; the line it's reading) and **Console** (the
  problems, and what happened each run: started, ended, stopped, its errors — click
  one to see its line). Running shows Output; a breakpoint, a pause or an error
  shows Code at its line; Alt+1, 2 and 3 choose one.
- **Problems as you type**: the engine checks the program (lexer, parser,
  analyzer, compiler, no run) and underlines errors and warnings — an undeclared
  name is usually a typo. The status line counts them (click for the Console's
  list); F8 goes to the next.
- **Runtime errors** highlight the line that raised them; the Console has the message.
- **Completion** of keywords, functions and the program's own names; **F12** or
  Ctrl/⌘-click goes to a line number, `SUB`, `FUNCTION` or `DEF`; find and
  replace, comment toggling, bracket matching.
- **Six themes** — Midnight, Daylight, QBasic blue, Commodore 64, green screen and
  amber — each a set of CSS variables in `wwwroot/style.css` that the editor
  shares. The first visit follows the system's light or dark setting.
- **Files**: New, Open, Save, Save as and drag-and-drop. A project — a folder
  opened with *File → Open a folder…*, or a bundled example with its libraries —
  lists its `.bas` files in **▤ Files** beside the editor; click one to open it in a
  tab (closing the tab leaves it in the project), and only the files you are working
  on take a tab; a project file's tab carries a small ▤. A bundled example's header
  carries an **Example** tag, so it is clear the files aren't from a folder. A tab
  opened outside the project is its own copy, even when it has a project file's name;
  the project row (and a ▤ tab) is the project's copy. In Chrome and Edge (the File System Access
  API) a program stays linked to its file
  and Save writes straight back to it, even after a reload; Firefox and Safari open
  with a file picker and save by downloading. A file's line endings are kept as they
  were. *File → Save Project As…* appears only while a bundled example is the project:
  it writes every file of the example, changes included, into a folder you choose, and
  makes that folder the project, its files linked — how a bundled example becomes a
  project of your own. It isn't offered for a folder project, which is already local.
  The folder's other `.bas` files and its `resources/` and `images/` files come too, just
  as *Open a folder* would list them. Without a folder picker (Firefox, Safari) the
  example downloads as a zip containing the project folder, the resource paths and all;
  unzip it, then open it with *File → Open a folder…*.
- **Resource files**: a folder's text files under `resources/` and `images/` are part of
  the project too. **▤ Files** lists them by their relative path
  (`resources/maze3d.pic`) with a ▦ mark, and clicking one opens it in a tab; a `.pic`
  of `DATA` rows gets the pixel editor, and Save writes it back to the file. They aren't
  programs, so the program pick and the Examples menu leave them out; F5 in one runs the
  program that names it with `DATA FILE`.
- **Program files**: the files programs write (`OPEN #1: NAME "todo.board", ACCESS
  OUTPUT`) are kept in the browser — the page copies what a running program writes
  into local storage, and puts it back in the program's folder when it starts — so
  the kanban board is still there tomorrow. *File → Program files…* lists them, to
  download, upload or delete.
- **Programs in several files**: `LIBRARY "file.bas"` names another file whose
  modules and procedures join the program; the IDE finds it among the open tabs,
  the project's other files, then the bundled examples. A bundled example is a
  project too: maze3d's two libraries are listed in **▤ Files**, not opened as tabs,
  and are still found when you run the program or click one to read it. *File →
  Open a folder* makes the folder a project: its program (the first file whose first
  line doesn't name `@library`) opens in a tab and every `.bas` file in the folder
  is listed in **▤ Files** (subfolders aren't part of the flat list), so a library
  needn't have a tab to be found. F5 in a library's tab runs the program that names
  it; problems in a library show on its `LIBRARY` line; breakpoints, pauses and
  runtime errors work in any of the files, bringing its tab forward (opening it
  from the project if need be); a link to a program carries its own libraries
  along. `DATA FILE "resources/maze3d.pic"` works the same way for a picture
  resource: its `DATA` items join the program at that point (compiled in, so links
  and exported programs need no file at run time), the IDE finds it among the
  project's files or the bundled examples, and a link carries a folder project's
  resources too.
- **Finding your way round a long program**: *☰ Outline* lists its sections
  (comments ruled with `====` or `----`), `SUB`s, `FUNCTION`s, the lines `GOSUB`
  calls, and pictures, marking where the cursor is; folding (the ▾ in the margin,
  or by keyboard) works on the same blocks and on indented bodies; *Go to*
  (⌘/Ctrl+Shift+O) jumps to any of them, or to a line number.
- **Kept in this browser**: every open tab and its text, and the project's files
  (a folder's or an example's), are saved in `localStorage` as you type, so a reload
  brings it all back — the Files panel too. Nothing is sent anywhere.
- **A debugger**: click beside a line number (or F9) for a breakpoint; the
  program stops before that line, which is marked, and the **Variables** panel shows
  every call in progress and its variables — arrays open to their elements, a
  small two-dimensional one as a grid (maze3d's map, say), and what the last step
  changed in colour. Point at a name for its value. Step over (F10), into (F11),
  out (Shift+F11), continue (F5) or pause a running program (F6); F10/F11 with
  nothing running starts it stopped at the first line. While a program runs, the
  Variables panel (◫ Variables) updates twice a second. Breakpoints are kept with the program.
- **A pixel editor for pictures in the code**: a block of `DATA` lines that are
  each one quoted string, all the same length, is a picture — a character per
  pixel, the way maze3d keeps its map, textures and sprites. It can be in the
  program, a library, or a project resource file (`resources/maze3d.pic`): open the
  resource in a tab and the same editor edits it in place. Each picture gets an
  *Edit picture* label; the editor draws, fills, picks, mirrors, flips, turns and
  shifts, with undo, and previews it at size and tiled (does a texture repeat
  cleanly?). *Apply* writes the strings back as one change. Its colours: when the
  picture's comment name (`! stone`) also labels a `DATA` line of red, green, blue
  triples from 0 to 1 (maze3d's `SET COLOR MIX` values), the digits 0, 1, 2 … are
  those colours and editing them rewrites that line; otherwise the editor picks
  colours (digits dark to light, `.` and space see-through) and remembers any you
  change. *Tools → Insert a new picture* starts one.
- **Colours you can see**: a swatch beside each `SET LINE|AREA|TEXT|POINT COLOR n`
  (colour *n* as the program starts, or as a literal `SET COLOR MIX (n)` in it
  makes it) opens the 256-colour palette to pick another number; one beside each
  literal `SET COLOR MIX (n) r, g, b`, and each red-green-blue triple of a
  picture's colour `DATA`, opens a colour picker that rewrites the numbers.
  *Tools → Colours…* shows the palette — the running program's, or the starting
  one — and can insert a `SET COLOR MIX` for any colour.
- **A tune editor**: beside each `PLAY "…"` (a whole string, not in a comment),
  ▶ plays it and ♫ edits it: its notes on a piano roll (click one to find it in
  the string), a two-octave piano to add notes at the cursor (or play the keyboard,
  A W S E D F T G Y H U J K), note lengths, dots, rests and tempo, and the string
  itself, kept in step. The notes come from the engine's own reading of the string
  (`Playground.PlayTones`), so what you hear is what `PLAY` plays, and a mistake
  shows the engine's message. *Tools → Insert a tune* starts one.
- **Sound**: `SOUND`, `BEEP` and `PLAY` play through Web Audio as a square wave,
  like the PC speaker (`wwwroot/audio.js`); foreground music holds the program up
  until it's played and background (`MB`) music doesn't, up to GW-BASIC's 32 tones.
  The browser allows sound after the first click or key press (Run counts), and the
  Sound box turns it off. The arcade examples have sound effects.
- **A phone or tablet**: on a touch screen the program's screen gets a pad over it — a
  D-pad, a big A (Space), Q (quit) and Start (Enter) — and the keys it sends are the ones
  programs already read, so the arcade examples play; a held direction repeats as a
  keyboard's does. A program that only prints gets the pad along the bottom of its output
  instead, so a text adventure that reads keys plays too (one that asks for a typed line
  still needs the keyboard); its buttons stay at least 44 px, the size a thumb can hit.
  A gamepad works on any screen, wired or wireless: its D-pad or left stick moves, A (or X)
  is Space, B is Q and Start is Enter. The × in the corner hides the pad for
  the rest of that run (mouse-driven programs don't need it). `?pad` shows the pad on a
  computer. The pad is `wwwroot/pad.js`; the player page has it too.
- **Offline, installed**: the page installs from the browser (Install in Chrome and Edge,
  Add to Home Screen in Safari). A service worker (`wwwroot/sw.js`, from
  `manifest.webmanifest`) keeps the page and the runtime it loads, so once it has finished
  loading once it opens and runs with no connection; it starts as the editor loads, so even
  a first visit that ends early keeps the shell. Pages still come from the network first
  (revalidating the copy the browser holds), so a new deploy shows up on the next load.
- **Links**: the address names the example showing (`…/Arcade-BASIC/#breakout`),
  and *File → Copy a link* puts a whole program, compressed, in the address
  (`#code=…`). *Copy a link to play this program* makes a play link (`#play=…`):
  it opens the program's screen with a Play button and a small bar (Restart, Full
  screen, Sound, Open in the editor), no editor, and doesn't open the program in a
  tab. The screen shows once the program draws, so a program that only prints is
  just its output and input line. An example has a short one: `#play/breakout`.
- **Export**: *File → Export…* makes the program something to give people, as a
  zip: the program compiled to bytecode (`game.bin`, with its libraries; no source)
  with a player, named with the name you give.
  - A **Mac, Windows or Linux app**: the desktop player (`desktop/player`, which the
    site carries in `desktop/`, one per OS) with the program — in a Mac app's
    Resources, the app signed ad hoc in the browser (`wwwroot/macsign.js`), so a Mac
    that downloads it offers Open Anyway rather than calling it damaged; appended to
    the Windows or Linux player. The dialog says how to open each the first time.
  - A **web page**: the player page (`src/ArcadeBasic.Player`, in `player/`). Upload
    it to itch.io as an HTML game, or put its files on any website.

  It offers what the site has players for, choosing your own OS. Each has an **icon**:
  a picture in the program (one named `icon` is chosen for you), its screen as it was
  last, a picture file, or Arcade BASIC's (`wwwroot/icon.png`, the IDE's own). A
  picture's pixels stay square at every size. A program with errors isn't exported:
  the code view shows the first. (`wwwroot/export.js` packs it, `wwwroot/icons.js`
  makes the icon of each kind, `wwwroot/zip.js` zips it, `Playground.Export.cs`
  compiles it.)

It's live at <https://3583bytes.github.io/Arcade-BASIC/>, published by
[`.github/workflows/pages.yml`](../../.github/workflows/pages.yml) whenever `main`
changes (GitHub Pages must be set to deploy from GitHub Actions: Settings → Pages →
Source). With no address it opens what was open last time, or `maze3d`. It isn't
in `ArcadeBasic.sln`, so the CI workflow doesn't build it; the Pages one does.

## Run it

```sh
dotnet run --project src/ArcadeBasic.Web -c Release
# open the "App url: http://127.0.0.1:…/" it prints — pick an example, Run,
# click the screen to play. (The HTTPS dev-certificate warning is harmless; use the http URL.)
```

To host it anywhere static (GitHub Pages, `python3 -m http.server`), build the
site — the IDE with the player Export needs in `player/` — and serve it:

```sh
src/ArcadeBasic.Web/build-site.sh                  # → publish/site
python3 -m http.server -d publish/site 8080
```

(`dotnet publish -c Release src/ArcadeBasic.Web` alone makes the IDE without the
player: everything works but Export.)

Publishing compiles the .NET code to WebAssembly ahead of time
(`RunAOTCompilation`), so it needs the WebAssembly build tools once:
`dotnet workload install wasm-tools` (run it outside the repo, with `sudo` if your
.NET install is system-wide). It takes about a minute and makes the download
about 2.2 MB compressed, against 1.65 MB for the plain build — and the VM about
ten times faster: in Firefox, native Mandelbrot runs in 15 ms rather than 150, and
`maze3d` takes 5 ms of each 40 ms frame rather than 16. `dotnet run` and
`dotnet build` don't compile ahead of time, so they stay quick for trying changes,
at the interpreter's speed.

`?bench=1` runs the measurements and POSTs them to `/results` (for a test server
that accepts them; a plain static server just ignores the request): compute
loops, then ten seconds each of `invaders`, `breakout` and `maze3d` for their
frame rate and VM time per frame. Add `&snapshot` to include each game's last
frame as a PNG. `?selftest=kanban` drags a card with real pointer events,
right-clicks one and deletes it from its menu, quits from the board's menu, and reports
the board, and what it saved; `?selftest=page` reports which program the address opened and
the tabs; `?selftest=ide` (`wwwroot/selftest.js`) uses the editor as a person
would — colours, themes, problems, runtime errors, completion, go-to-definition,
tabs, the project panel and multi-file projects, Save (catching the download), line endings,
Save Project As (to a folder, or a zip), links, play links, sound timing and Web
Audio (oscillators started, with the test profile allowing autoplay), and the
debugger (breakpoints, stepping, the Variables panel, values on hover), the views
(Run shows Output, Alt+1/2/3), and the
pixel editor (painting maze3d's stone texture, recolouring it, one undo; a new
picture), the colour swatches and palette, and the tune editor (hearing a tune,
the piano, the keyboard, rests, tempo, an error, applying) — and reports each step.
Run `?selftest=page` again in the same browser profile to see the tabs come back. The
IDE self-test also checks a resource: it edits `resources/maze3d.pic` in the picture
editor, saves maze3d to a fake project folder and finds the resource written under
`resources/`, and opens it again from the folder.

## The editor bundle

`wwwroot/lib/codemirror.js` is CodeMirror, bundled into one file with esbuild and
committed, so publishing needs no npm. To change which parts are in it
(`codemirror/entry.js`) or their versions (`codemirror/package.json`), rebuild it
with Node 18 or later:

```sh
cd src/ArcadeBasic.Web/codemirror
npm ci && npm run build
```

## Pieces

| File | Role |
|---|---|
| `Program.cs` | `[JSExport]` surface for the IDE: the examples, check, load (compile) |
| `Playground.Run.cs` | running a program (shared with the player, `src/ArcadeBasic.Player`): `Step`, output, input, frames, keys, the pointer, sound, the error's line |
| `Playground.Debug.cs` | the debugger's exports: breakpoints, pause and step, the variables by name (as JSON) |
| `Playground.Files.cs` | programs' files: their folder, and what's changed for the page to keep |
| `CanvasGraphicsDevice.cs` | §13 backend: records each frame as a flat command list the page replays |
| `BrowserKeyboard.cs` | `IKeyboard` + `IKeyState` from DOM `keydown`/`keyup` |
| `BrowserAudio.cs` | `IAudioDevice` + `IAudioQueue`: collects tones for the page |
| `wwwroot/main.js` | the IDE: running and debugging, output and input, menus, shortcuts, themes, links, play links |
| `wwwroot/screen.js` | the program's screen (shared with the player): frames drawn on the canvas (optional phosphor glow), keys and the pointer passed on |
| `wwwroot/pad.js`, `wwwroot/pad.css` | a touch screen's controls over the screen, and gamepads (shared with the player): the keys they send |
| `wwwroot/sw.js`, `wwwroot/manifest.webmanifest` | installed and offline: the service worker that keeps what the page loads, and the web app manifest |
| `wwwroot/runner.js` | stepping a program from animation frames, waiting out `SLEEP` and sound (shared with the player) |
| `wwwroot/editor.js` | the CodeMirror editor: BASIC colouring, problems, runtime-error line, completion, go to definition, breakpoints, the paused line, values on hover |
| `wwwroot/documents.js` | the tabs and the folder project: examples, files and resource files (open, save, drop), changes, what's kept in the browser |
| `wwwroot/audio.js` | sound: tones on a timeline, played as Web Audio square waves |
| `wwwroot/pictures.js` | pictures in `DATA`: finding them, their labels, their colours, the pixel editor |
| `wwwroot/colours.js` | colour swatches in the code, and the palette dialog |
| `wwwroot/tunes.js` | ▶ and ♫ beside `PLAY` strings, and the tune editor |
| `Playground.Tools.cs` | the tools' exports: a `PLAY` string's tones, the starting palette |
| `wwwroot/outline.js` | a program's sections, blocks and subroutines: the outline, folding, Go to |
| `wwwroot/files.js` | the files programs write, kept in the browser; File → Program files… (the player keeps its game's too) |
| `wwwroot/export.js`, `wwwroot/zip.js` | File → Export…: the dialog, and the program packed with the player into a zip |
| `wwwroot/macsign.js` | signing a Mac app ad hoc, as `codesign --sign -` does: each architecture's code directory, the sealed resources |
| `wwwroot/icons.js` | Export's icons: a picture drawn at each size, as PNGs, a Mac `.icns`, and written into the Windows player's icon |
| `wwwroot/icon.png` | Arcade BASIC's icon, 16 × 16 (made by `desktop/player/icons/make-icons.mjs`): the IDE's, and Export's unless you choose one |
| `Playground.Export.cs` | Export's compiling: the program as bytecode (`game.bin`) |
| `build-site.sh` | the site: the IDE, with the player in `player/` (what Pages publishes, with the desktop players from `desktop/player/add-to-site.sh`) |
| `wwwroot/style.css` | the layout and the themes |
| `codemirror/` | builds `wwwroot/lib/codemirror.js` (npm; see above) |
