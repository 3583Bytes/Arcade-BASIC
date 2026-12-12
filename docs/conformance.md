# Conformance to ISO/IEC 10279:1991

The implementation targets **ISO/IEC 10279:1991** (Full BASIC — the standard's official language name). ANSI X3.113-1987 is the historical predecessor and is used as a fallback reference when 10279 is ambiguous. The standard permits a number of implementation-defined choices; this document records the choices we made and the deviations we know about.

The spec uses "shall" for normative requirements and "should" for recommendations. Where we deviate from a "shall", it's called out as a **DEVIATION**. Where we make a permitted implementation-defined choice, it's called out as an **IMPLEMENTATION-DEFINED**.

## Scope

| Module | Status |
|---|---|
| Core language (programs, blocks, expressions, control flow) | ✅ Implemented |
| Arrays + MAT | ✅ Implemented |
| Exception handling (`WHEN` / `USE` / `HANDLER` / `CAUSE` / `RETRY` / `CONTINUE`) | ✅ Implemented |
| Modules | ✅ Implemented |
| File I/O (DISPLAY mode, SEQUENTIAL/STREAM) | ✅ Implemented |
| File I/O (INTERNAL mode, sequential — `WRITE #`/`READ #`) | ✅ Implemented (exact-value records) |
| File I/O (BYTE mode, NATIVE records, RANDOM/KEYED organisation) | ❌ Not yet |
| Terminal TCP (Arcade BASIC extension) | ✅ CLI only; no TLS in the runtime |
| Editing module — `PRINT USING` | ✅ Implemented |
| Editing module — formatted `INPUT` | ❌ Not yet |
| Graphics (§13: coordinate systems, attributes, output) | ✅ Implemented (SVG, terminal/braille, and browser canvas backends) |
| Fixed-decimal | ❌ Not yet (skipped per project plan unless asked) |
| Real-time (§14 — concurrent tasks + process/hardware I/O) | ❌ Not in scope |

Items marked ❌ Not yet are scoped for later phases; the parser and analyzer recognise their syntax but emit "not implemented" diagnostics at execution time, or reject the syntax outright.

The **Real-time** module (ANSI X3.113 §14) is a different beast: parallel sections (`PARACT`), scheduling, hardware **process ports** (`IN`/`OUT`), shared data, and message passing — i.e. BASIC for industrial control and instrumentation, not interactive programs. ECMA-116 omits it entirely (its §14 is a "not in ECMA BASIC" stub), so it is out of scope here. The interactive bits an arcade game wants are provided instead by the Microsoft-dialect extensions below (`INKEY$`, `SLEEP`).

## Numeric representation

**IMPLEMENTATION-DEFINED:** Numeric values are arbitrary-precision decimal via `Singulink.Numerics.BigDecimal`. There is no integer fast path: `42` and `42.0` are the same value. Range is effectively unbounded. Results of `+`, `-`, `*` are rounded to a **working precision of 40 significant digits**, and `/` to 30, both with banker's rounding (`MidpointToEven`). The 40-digit cap sits above everything else the language guarantees (`PI` is 37 digits; INTERNAL file records round-trip exactly to their stored precision) while far exceeding the ~15–16 digits of IEEE `double`; a result that already fits in 40 digits is left untouched. The cap exists because `BigDecimal` multiply is exact — without it, an iterative loop like Mandelbrot's `z = z*z + c` doubles its significant-digit count every step, making per-operation cost grow exponentially. See `src/ArcadeBasic.Runtime/Numbers.cs`.

**IMPLEMENTATION-DEFINED:** PRINT output rounds to **9 significant digits**. ISO 10279 requires at least 6. Internal computation keeps full precision; only the display is rounded. `PRINT USING` uses its picture string verbatim and is unaffected.

**IMPLEMENTATION-DEFINED:** `OPTION ARITHMETIC NATIVE` (§5.6) selects IEEE 754 binary64 (`double`): ~15–17 significant digits and a range of ~2.2E-308 to ~1.8E308, well past the standard's minimum of six digits and 2E-38 to 1E+38. Every number the program creates — literals, `INPUT`/`READ`/`DATA` items, supplied-function results, array elements — is a double, and arithmetic runs in hardware; PRINT still rounds to 9 significant digits, so most programs print identically under both modes. Decimal fractions are no longer exact (`0.1 + 0.2 = 0.3` is false), integers are exact only up to 2^53, and a result past the double range raises exception **1002** (decimal arithmetic is unbounded, so it never overflows). `MAT` operations compute in decimal and store the result back as doubles. INTERNAL files written under one mode read back under the other (the record holds the shortest decimal that round-trips the double). Typical speed-up over `DECIMAL` is 1.3–4× (largest for trig/`SQR`/array-heavy code).

**DEVIATION:** ISO 10279 scopes `OPTION ARITHMETIC` to its program-unit; here it applies to the **whole program**, wherever it appears (the main program or a `MODULE`). Units that name different modes are rejected at analysis time (`FB0311`), so a program never mixes representations.

**DEVIATION:** `OPTION ARITHMETIC FIXED` is parsed but runs as `DECIMAL`. The fixed-decimal subset was deferred per the project plan.

## Strings

**IMPLEMENTATION-DEFINED:** Strings are sequences of Unicode codepoints. `LEN`, `MID$`, `LEFT$`, `RIGHT$`, `ORD`, `CHR$` all operate over codepoints, not bytes or UTF-16 code units. `LEN("π")` is 1; `LEN("😀")` is 1 even though it's a surrogate pair in the underlying UTF-16 storage.

**DEVIATION:** String concatenation uses `&` only. MS-BASIC-style `+` for string concat is rejected (`error FB0302: left operand of Add must be numeric`). ISO 10279 specifies `&` for concatenation and permits `+` only for numeric; we enforce that strictly.

## Lexical

- **Keywords are case-insensitive.** `PRINT`, `print`, `Print`, `PrInT` are all the same token. Identifiers are case-preserving but compared case-insensitively in sema, so `foo` and `FOO` refer to the same variable.
- **Comments:** both `REM ...` and `! ...` to end-of-line. The `!` form is an ISO 10279 addition over Minimal BASIC.
- **Line labels.** Leading integers on a logical line become labels (used as GOTO/GOSUB/RESTORE targets). Optional per ISO. Embedded numeric literals later in the line are not labels.
- **Scientific notation.** Numeric literals with an exponent (`1E-03`, `2.5E3`, `6.022E2`) are lexed and evaluated. Literals are parsed with `NumberStyles.Float`.

## Statements

### Implemented

```
LET / assignment without LET
PRINT / PRINT USING / PRINT #channel /
INPUT / INPUT #channel / LINE INPUT / LINE INPUT #channel
READ / DATA / DATA FILE (extension) / RESTORE
GOTO / GO TO / GOSUB / RETURN
ON i GOTO / ON i GOSUB (with optional ELSE)
STOP / END / RUN
RANDOMIZE [seed]
REM / !
DIM
OPTION BASE 0|1 / OPTION ARITHMETIC DECIMAL|NATIVE   (FIXED runs as DECIMAL)
IF / THEN / ELSE / ELSEIF / END IF    (block and single-line)
FOR / NEXT / EXIT FOR
DO / LOOP (WHILE/UNTIL pre or post) / EXIT DO
SELECT CASE / CASE / CASE ELSE / END SELECT / EXIT SELECT
DEF FN... (single-line or multi-line)
SUB / END SUB / CALL / EXIT SUB
FUNCTION / END FUNCTION / EXIT FUNCTION
MAT (assignment, read, input, print, redim)
OPEN / CLOSE
WHEN EXCEPTION ... USE ... END WHEN / EXIT WHEN
HANDLER / END HANDLER
CAUSE / RETRY / CONTINUE
MODULE / END MODULE
PUBLIC / PRIVATE
```

### `DATA FILE`

**EXTENSION:** `DATA FILE "name"` includes another file's `DATA` items at that point in
the enclosing program unit's data pool, as if they were typed there (a picture resource,
say). The file holds `DATA` lines and comments only; it can't nest another `DATA FILE`.
**IMPLEMENTATION-DEFINED:** the host resolves the name like a `LIBRARY`'s — the CLI next
to the file that names it, the browser IDE among the project's files, then the bundled
examples — and reports a missing file as `FB0212` and a non-`DATA` statement in it as
`FB0213`. The items are part of the compiled program, so a compiled or exported program
needs no resource file at run time.

### `ON i GOTO` / `ON i GOSUB`

Supported, including the `GO TO`/`GO SUB` two-word spellings and the optional
`ELSE <statement>` clause: `ON i GOTO L1, L2, ... [ELSE stmt]`. The index is
**rounded** (banker's rounding, matching the `ROUND` builtin) to select the
1-based target. An out-of-range index runs the `ELSE` statement if present;
otherwise it raises exception **10001** (§8.2), which `WHEN`/`USE` can catch.

`ON i GOSUB` pushes the return address like a plain `GOSUB`, so `RETURN` comes
back to the statement after the `ON`. The compiler lowers the statement to a
compare-and-jump chain (the index rounded via the `ROUND` builtin).

### `FOR` / `NEXT`

Follows the §8.3.5 equivalence: the limit and the step are
evaluated **once**, on entry (limit first, then step, then the initial value),
and `NEXT` adds the step to the control variable's *current* value — so a body
that assigns the control variable steers the loop. After a loop that runs to
completion the variable holds the first value past the limit.

**DEVIATION:** a zero step raises exception **6002** ("FOR step cannot be zero")
when the loop is entered. The equivalence's exit test `(v - limit) * SGN(step) > 0`
never fires for a zero step, so the standard would loop forever.

### Bare `IF cond THEN <line>`

`IF cond THEN 1990` is supported as the ISO shorthand for an implicit `GOTO`: a bare line-number in the THEN (or ELSE) arm of a single-line `IF` parses to a `GotoStmt`. `IF cond THEN 100 ELSE 200` works too. No statement otherwise begins with a numeric literal, so the form is unambiguous.

### Labels on block terminators

A line label on a block terminator (`120 NEXT I`, `999 END IF`, `LOOP`, `END SELECT`, …) is retained and is a valid `GOTO`/`GOSUB` target. The parser preserves it as a labeled no-op at the end of the block body — exactly the old `<label> REM` workaround, applied automatically. Jump semantics follow from where that no-op sits:

- on `NEXT` / `LOOP`: the jump lands at the end of the loop body, so the loop's increment/test runs next (i.e. "continue this iteration"), matching flat-BASIC behaviour.
- on `END IF` / `END SELECT` / `END WHEN`: the jump falls past the block.

Cross-section jumps (e.g. into an `END IF` label from inside an `ELSE` arm) are the one rough edge — the label is anchored to the last sub-block — but these are vanishingly rare and were previously rejected outright.

## Expressions

### Operators

| Op | Form | Notes |
|---|---|---|
| `^` | numeric ^ numeric | Integer exponents are exact under `DECIMAL` (a negative one is a reciprocal rounded like `/`); non-integer exponents go through `double`. A negative base with a non-integer exponent raises 3002, zero to a negative power 3003 |
| `*` `/` | numeric only | `*` capped at 40 significant digits, `/` at 30 (see Numeric representation) |
| `MOD` `REMAINDER` | numeric, as operators and as the functions `MOD(x, y)`, `REMAINDER(x, y)` | `MOD` follows mathematical modulo (result has sign of divisor); `REMAINDER` has sign of dividend, per spec |
| `+` `-` | numeric only | **`+` is rejected for strings** (see DEVIATION above) |
| `&` | string only | The only string concat operator |
| `=` `<>` `<` `<=` `>` `>=` | numeric or string | String comparison is `string.CompareOrdinal` |
| `AND` `OR` `NOT` `XOR` `IMP` `EQV` | numeric (treated as boolean: nonzero = true) | Result is -1 (true) or 0 (false) per BASIC convention |
| `BAND` `BOR` `BXOR` `BNOT` | numeric, integer-converted | Operate on `(long)x` |

### IMPLEMENTATION-DEFINED: short-circuit evaluation

`AND` and `OR` are **not** short-circuiting. Both operands are evaluated. The spec doesn't require short-circuiting; ours doesn't do it.

## Built-in functions

Implemented per `src/ArcadeBasic.Sema/Builtins.cs` (registration) and `src/ArcadeBasic.Runtime/BuiltinImpls.cs` (semantics):

```
Numeric → numeric:   ABS SGN INT TRUNCATE CEIL ROUND
                     SQR EXP LOG LOG2 LOG10
                     SIN COS TAN ATN ASIN ACOS SEC CSC COT
                     RND  (0 or 1 arg; argument ignored)
Variadic numeric:    MAX MIN
Binary numeric:      MOD REMAINDER  (and as operators)
String → numeric:    LEN VAL ORD POS
Numeric → string:    STR$ CHR$ REPEAT$
String → string:     LCASE$ UCASE$ UPRC$ LTRIM$ RTRIM$
                     MID$ LEFT$ RIGHT$
System:              DATE$ TIME$
Network (extension, CLI only):
                     TCPLISTEN TCPACCEPT TCPCONNECT TCPPORT
                     TCPREADY TCPCONNECTED
                     TCPADDRESS$ TCPERROR$
Array introspection: LBOUND UBOUND  (LBOUND(A), UBOUND(M, 2))
Exception accessors: EXTYPE EXLINE EXTEXT$
Constants:           PI EPS INF MAXNUM

Extensions (non-ISO): INKEY$   ← Microsoft BASIC (see "Extensions" below)
```

**Arrays as arguments.** `LBOUND(A)`, `UBOUND(A)` and a `SUB`'s or `FUNCTION`'s array
parameter (`SUB S(B())`, `M(,)` for two dimensions) take an array by its name, `A` or
`A()`. **IMPLEMENTATION-DEFINED:** an array is passed by reference to a `FUNCTION` as well
as a `SUB` (True BASIC's rule), so a function can change its argument's elements; scalar
arguments are passed by value. **Not yet:** `MAT` statements on an array parameter.

`STR$(x)` is the string `PRINT` shows for `x` without its leading and trailing spaces (§6.4), so it rounds to the same 9 significant digits: `STR$(1/3)` is `"0.33333333"`.

Domain errors raise the §5.4 exceptions: `SQR` of a negative (3005), `ASIN`/`ACOS` outside [-1, 1] (3007), and a non-finite result from any supplied function (1003). `LOG`/`LOG2`/`LOG10` of a non-positive argument raises 2001 (the standard's code is 3004).

**IMPLEMENTATION-DEFINED:** `RND` takes 0 or 1 arguments. The argument is **ignored**; every call advances the underlying PRNG. ISO permits dialect-specific behaviour; MS-BASIC's `RND(0) = last value` is not implemented.

`RND` follows §5.4.4: without `RANDOMIZE` a program gets the same sequence every run, one sequence for the whole program (all its program units); `RANDOMIZE` starts an unpredictable one from the clock. **EXTENSION:** `RANDOMIZE n` starts the repeatable sequence that belongs to `n`. **IMPLEMENTATION-DEFINED:** the generator is SplitMix64 (`BasicRandom` in `ArcadeBasic.Runtime`), so .NET and WebAssembly produce identical numbers; values are uniform in [0, 1) with 53 random bits. An embedding host can pass a *randomize seed* (`randomizeSeed:` on `BasicVm`) that a plain `RANDOMIZE` uses instead of the clock, which makes a whole run repeatable — the tests use it to replay the real-time games.

**IMPLEMENTATION-DEFINED:** `PI`, `EPS`, `INF`, `MAXNUM` are modelled as constant symbols (no parens). Their values:

| Constant | Value |
|---|---|
| `PI` | 3.141592653589793238462643383279502884 (37 digits) |
| `EPS` | 1e-14 |
| `INF` | 1e308 |
| `MAXNUM` | 1e308 |

`EPS`/`INF`/`MAXNUM` are conservative placeholders, not derived from the BigDecimal type's actual limits.

**IMPLEMENTATION-DEFINED:** Trigonometric and exponential functions evaluate through `double` and parse back to `BigDecimal`. Result accuracy is ~15 significant decimal digits (double precision), well above ISO's recommended 6. Pure-decimal big-precision implementations would be slower and aren't necessary for any conformance test we have.

## Extensions beyond ISO/ECMA Full BASIC

Everything above is ISO/IEC 10279 (ECMA-116) Full BASIC. A few features come from
other dialects and are **not** part of that standard; they're tracked here so it
stays clear which keyword belongs to which specification. Each is tagged with its
source.

| Feature | Source | Notes |
|---|---|---|
| `INKEY$` | **Microsoft BASIC** (GW-BASIC / QuickBASIC) | Niladic string function; **non-blocking** keyboard poll. Returns `""` when no key is waiting, a 1-char string for a normal key, or `CHR$(0)` + a key code for special keys (arrows: 72/80/75/77 — Up/Down/Left/Right). ISO/ECMA Full BASIC has no interactive single-key input at all (its only "real-time" facility is the §14 process-control module above — concurrent tasks and hardware I/O, unrelated to keyboards — which ECMA omits anyway), so this is a deliberate arcade extension. Reads from the active keyboard backend (console for `run`/`vm`/standalone; the IDE captures keys globally while a program runs). With no interactive keyboard (piped input, headless) it always returns `""`. |
| `KEYDOWN(key$)` | **Arcade BASIC** (in the spirit of QB64's `_KEYDOWN`) | Numeric function: **-1 while the key is held**, 0 otherwise. Doesn't consume key presses — `INKEY$` still returns each one — so a game moves with `KEYDOWN` and fires/quits with `INKEY$`. `key$` names the key either the way `INKEY$` returns it (a character, letters ignoring case, meaning the key that types it; `" "`, `CHR$(13)`, `CHR$(9)`, `CHR$(8)`, `CHR$(27)`; or `CHR$(0)` + a GW-BASIC extended code — 72/80/75/77 arrows, 71/79/73/81 Home/End/PageUp/PageDown, 82/83 Insert/Delete, 59–68/133/134 F1–F12) or by a **W3C UI Events `KeyboardEvent.code` name**, ignoring case (`"ArrowLeft"`, `"Space"`, `"Enter"`, `"Escape"`, `"KeyA"`, `"Digit1"`, `"ShiftLeft"`, `"F1"`, `"Numpad0"`, …). A code name is a **physical position**: `"KeyW"` is the W position, Z on an AZERTY keyboard. Any other string raises exception **4000** (the parameter-error class). **IMPLEMENTATION-DEFINED:** a keyboard backend that sees key releases (browser, game engine) answers exactly. A terminal only reports presses and the OS's auto-repeat, so there the state is estimated: a single press reads as held for 0.1 s, and once repeats arrive the key stays held until 0.2 s after the last one — a tap nudges, a hold moves smoothly once the OS starts repeating, and a release takes effect within 0.2 s; a terminal reports Shift only along with another key, so Shift (`"ShiftLeft"` and `"ShiftRight"` alike) reads as held while keys pressed with it arrive, estimated in the same way, and let go at the first key without it — other modifier keys never read as held, code names assume a US layout, and with two keys held the OS repeats only the newest, so the other drops out. |
| `GET MOUSE x, y, s [, b]` | **True BASIC** style | Samples the pointer without waiting — what drag-and-drop needs, which the standard's request-mode `LOCATE POINT` can't do. `x, y` get its position in problem coordinates; `s` the button: **0** up, **1** held, **2** pressed and **3** released since the last `GET MOUSE` (at the press/release point — a click that starts and ends between two samples still reports 2, then 3), and **-1** when there's no pointing device at all (an Arcade BASIC addition, so a program can fall back to typed commands, as `kanban.bas` does). Without `b`, `s` is the primary (left) button's and the others pass unseen; `b`, an Arcade BASIC addition, makes every button's presses and releases come through and says which: **1** the primary, **2** the secondary (the right, or a Mac's Ctrl+click — in a terminal, a Ctrl+click anywhere), **3** the middle, and **0** with none held. `LOCATE POINT` answers only the primary button. **IMPLEMENTATION-DEFINED:** in a terminal (`arcade-basic run`, standalone binaries; not the Windows console) the CLI asks the terminal to report the mouse (xterm reporting, SGR coordinates) the first time a program looks for the pointer, and stops when the program ends; the pointer is the middle of the character cell reported, and there's no pointer (-1, and `LOCATE POINT` asks for typed coordinates) until the terminal's first report, since an older terminal never sends one. An ANSI-style colon after `MOUSE` is accepted. |
| `TCPLISTEN(port[, bind$])`, `TCPACCEPT`, `TCPCONNECT`, `TCPPORT`, `TCPREADY`, `TCPCONNECTED`, `TCPADDRESS$`, `TCPERROR$` | **Arcade BASIC** (terminal TCP) | Not ISO/ECMA sockets; ISO has no TCP API. A listener or connection is a file channel for `PRINT #`, `INPUT #`, `LINE INPUT #`, and `CLOSE #`. Text only: UTF-8, CRLF writes, LF/CRLF/CR reads, telnet IAC stripped, NUL and C0/C1 controls rejected, 64 KiB lines. Default bind is loopback; a public process needs `serve --allow-remote --behind-proxy`, and TLS terminates at a proxy (there is no TLS in the runtime). The browser IDE and player have no provider and report network unavailable. See [networking.md](networking.md). |
| `SLEEP <seconds>` | **Microsoft BASIC** (QuickBASIC), extended | Pause execution for the given number of seconds; **fractional seconds are allowed** (QuickBASIC only took whole seconds). Pairs with `INKEY$` to pace a real-time loop. Also acts as the frame boundary — the console graphics backend presents the current frame at each `SLEEP`. A cancellation (the IDE's Stop) interrupts a long `SLEEP` promptly. |
| `SOUND freq, duration` | **Microsoft BASIC** (GW-BASIC / QuickBASIC) | Emit a tone. `freq` in Hz (37–32767); `duration` in clock ticks of 18.2/second (so `duration/18.2` seconds). `duration = 0` stops the current sound. Both arguments are required, as in GW-BASIC. |
| `BEEP` | **Microsoft BASIC** (GW-BASIC / QuickBASIC) | The standard alert tone — ~800 Hz for ~0.25 s (equivalent to `PRINT CHR$(7)`). |
| `PLAY "<MML>"` | **Microsoft BASIC** (GW-BASIC / QuickBASIC) | Play a Music Macro Language string. Commands: notes `A`–`G` with `#`/`+`/`-` accidentals and an optional length digit and dots; `O n` octave (0–6, default 4); `>`/`<` octave shift; `N n` note number (0–84, 0 = rest); `L n` default length (1–64, default 4); `P n` rest; `T n` tempo (32–255, default 120); `MN`/`ML`/`MS` normal/legato/staccato (note sounds 7/8 / full / 3/4 of its slot); `MF`/`MB` foreground/background (foreground blocks until the music finishes; background plays asynchronously, up to 32 buffered tones). **Implementation-defined / deviations:** pitch is equal-tempered with A4 = 440 Hz (octave numbers follow scientific pitch notation; GW-BASIC's 8253-divisor frequencies differ by a few cents); the `X` (execute substring) and `=` (variable substitution) commands are **deliberately unsupported** — in GW-BASIC they work only through `VARPTR$` (a raw variable-memory address spliced into the PLAY string, e.g. `PLAY "X" + VARPTR$(A$)`), which has no analog in this managed runtime, so rather than invent a non-standard syntax they raise a clear error. Output backends: a deterministic `--wav` file (square wave, 44.1 kHz/16-bit mono), the browser playground (Web Audio), and **real-time audible playback** on an interactive terminal (Windows via `winmm`; macOS/Linux via AudioQueue/ALSA — written-to-spec but not yet hardware-verified; any failure falls back to silence). The full sourced spec and phase plan are in [audio-extension.md](audio-extension.md). |

> **Reserved-but-unimplemented:** `WAIT` is reserved in the lexer but has no
> behaviour (in Microsoft BASIC `WAIT port, mask` is a hardware port-wait, *not*
> a delay — `SLEEP` above is the delay statement). The standard
> `INPUT … TIMEOUT/ELAPSED` (§10.2) is also not yet implemented.

## Arrays + MAT

- **OPTION BASE 0 | 1** controlled. With no OPTION BASE, arrays start at subscript 1 (ANSI X3.113 §7.1.1: "if no such declaration occurs, the lower bound shall be one").
- **DEVIATION:** OPTION BASE is one declaration for the whole program: the main program's (the last, if there are several) applies everywhere, modules and libraries included, and from the start — before any module starts up. ISO 10279 gives each program-unit its own.
- **MAT operations:** `=`, `+`, `-`, `*` (matrix multiply), `TRN`, `INV`, `IDN`, `ZER`, `CON`, `PRINT`, `READ`, `INPUT`, `REDIM`.
- **MAT INV** uses LU decomposition with partial pivoting.
- **MAT REDIM preserves elements** within the new bounds; element-wise per the spec.
- **DEVIATION:** Element-wise string `MAT` is **not allowed.** ISO 10279 §13 explicitly forbids string MAT element-wise concat; we reject it at sema time.

## File I/O

Implemented surface: `OPEN #channel: NAME …` (with optional `ACCESS`, `ORGANIZATION`, `CREATE`, `RECTYPE`), `CLOSE #channel`, and both record types:
- **DISPLAY** (text): `PRINT #channel:`, `INPUT #channel:`, `LINE INPUT #channel:`.
- **INTERNAL** (exact-value): `WRITE #channel:`, `READ #channel:` — numbers stored at full precision (round-trip exactly, no display rounding), strings verbatim. Per the standard, `PRINT`/`INPUT` are DISPLAY-only and `WRITE`/`READ` are the INTERNAL statements.

Channel 0 is implicit stdin/stdout.

**IMPLEMENTATION-DEFINED:** DISPLAY mode files use UTF-8. SEQUENTIAL and STREAM organizations are supported; RANDOM/KEYED are not yet.

**IMPLEMENTATION-DEFINED:** INTERNAL records are encoded as one field per line (number = canonical full-precision decimal, string = the raw line). v1 limitation: an INTERNAL string field can't contain an embedded newline. Also v1: `WRITE`/`READ` require a `RECTYPE INTERNAL` channel (the standard additionally permits them on DISPLAY records, mapping to `PRINT`/`INPUT` — not implemented). **BYTE mode** (raw `byte[]` I/O) and **NATIVE** records are not implemented.

## Network (extension)

Terminal TCP is an Arcade BASIC extension, not ISO/ECMA Full BASIC and not the
ISO/ECMA sockets model (there is no standard sockets module in Full BASIC).
It is available only from the command-line host. The browser IDE and desktop
player use a null provider: `TCPLISTEN` and `TCPCONNECT` return 0 and
`TCPERROR$` says network is not available.

A listener and a connection are file channels. `PRINT #`, `INPUT #`, `LINE
INPUT #`, and `CLOSE #` work on a connection; `CLOSE #` stops a listener.
`WRITE #`/`READ #` do not work on TCP. `TCPLISTEN(0)` chooses a free port and
`TCPPORT` reports it. The default bind is `127.0.0.1`; `run` refuses a
non-loopback bind, and `serve` allows it only with both `--allow-remote` and
`--behind-proxy`. A bundled binary refuses it unless both
`ARCADE_ALLOW_REMOTE=1` and `ARCADE_BEHIND_PROXY=1` are set.

Text is UTF-8 in both directions. Writes end a line with CRLF; reads accept LF,
CRLF, or CR. Telnet IAC bytes are stripped. NUL and C0/C1 controls other than
TAB are rejected; a line is capped at 64 KiB. Limits: 10 s connect, 10 s line
assembly, 5 min idle, 10 s send, 64 clients per listener, backlog 32. TCP errors
use `71xx` (7101 listener/connection mismatch, 7102 connection/listener
mismatch, 7105 line too long, 7106 line timeout, 7107 idle, 7108 send, 7110
control/UTF-8, 7111 closed, 7112 output UTF-8). File channel errors remain
`70xx`.

There is no TLS in the runtime in this release. A public deployment terminates
TLS at a proxy; `TCPADDRESS$` then reports the proxy, because the PROXY protocol
is not parsed. See [networking.md](networking.md).

## Exception handling

`WHEN EXCEPTION IN ... USE ... END WHEN`, `HANDLER name ... END HANDLER`, `CAUSE EXCEPTION n`, `RETRY`, `CONTINUE` all work. Handler stack is explicit; the runtime maintains it without using .NET `Exception`.

Implicit exceptions (division by zero, INPUT type mismatch when the stream is exhausted, MAT dimension mismatch, etc.) raise via a central `RaiseImplicit(type, line, text)` helper.

**IMPLEMENTATION-DEFINED:** Exception type codes follow the spec for the ones we implement. Our extensions (e.g. `4003` for INPUT-stream-closed) are documented inline in `BasicRuntimeException` callsites.

**IMPLEMENTATION-DEFINED:** procedure calls may nest 100,000 deep (the VM keeps its own call stack, not the host thread's); the next call raises exception **5000** (the "storage exhausted" class), which `WHEN`/`USE` can catch.

## Modules

`MODULE name ... END MODULE` is a program-unit (ISO 10279), with static linkage:

- **Procedures:** a module's `SUB`/`FUNCTION`/`DEF`s are private to it unless marked `PUBLIC`.
- **Variables:** `SHARE` declares the module's own variables (scalars, and arrays with bounds as in `DIM`), visible to its start-up code and its procedures; `PUBLIC` declares ones other units can use after `DECLARE PUBLIC name, array()`.
- **Start-up:** a module's statements outside its procedures run before the main program, modules in the order they appear (a library's before the program that names it).
- **Visibility:** code in a module doesn't see the main program's variables. A name a module procedure reads before setting is local to that procedure, as for an external procedure; one in the start-up code is the module's.
- **`DATA`:** each program-unit has its own: a `READ`, `MAT READ` or `RESTORE` in a module (start-up code or procedure) uses the module's, in the main program (or its internal procedures) the main program's.

**IMPLEMENTATION-DEFINED (finding program-units):** ISO 10279 leaves how a program's units are assembled to the implementation. Here a main program names other files with **`LIBRARY "file" [, …]`** — True BASIC's statement (Kemeny and Kurtz's own Full BASIC). Each file is loaded once; a file's libraries load before it. A library holds `MODULE`s and procedures of its own, which are **external procedures**: callable from the whole program, seeing only their own variables (they're treated as a module named after the file, every procedure public). Any other top-level statement in a library is an error (`FB0211`); a missing file is `FB0210`. The CLI (`run`, `vm`, `build`, `analyze`) looks for a library next to the file that names it; the browser IDE among its open tabs and the project's files (a folder's or an example's), then the bundled examples. A program embedding the engine gives `BasicEngine.Run` a `libraries` function. `run` still also accepts module files after the main file.

Errors and the debugger say which file a line is in: a runtime error in a library reads `… at line 8 in greet.bas: …`.

**Not implemented:** `EXTERNAL SUB`/`EXTERNAL FUNCTION` written after a main program's `END` (and `DECLARE EXTERNAL`) — put external procedures in a library file; `DECLARE` forms other than `DECLARE PUBLIC`; `PRIVATE` as a statement listing routines (the `PRIVATE` prefix is accepted and is the default). `RESTORE` to a line number goes to the first `DATA` at or after that line, in the
`RESTORE`'s own program-unit (a line in another is an error).

**DEVIATION:** No on-disk compiled module format. Modules are recompiled from source on each invocation.

## PRINT USING (Editing module)

Picture-string formatting (ISO §10.4). The picture language is a pragmatic
subset; it is **not** the literal ISO grammar (e.g. zero-fill is `0` rather than
the spec's `%`, and string fields use `<`/`>`/`=` rather than the spec's
justifier + floating-character form). Supported format characters:

**Numeric fields**

- `#` digit position (space if no digit)
- `0` digit position (zero-fill)
- `*` digit position (asterisk-fill — cheque protection)
- `$` digit position with a floating currency sign (one `$` prints immediately left of the most-significant digit)
- `,` group the integer part with thousands separators
- `.` decimal point
- `+` / `-` sign placeholder (leading or trailing). A negative value with no sign placeholder floats a `-` next to the leading digit.

A value whose integer part exceeds the field's digit positions overflows and the
field is filled with `*`. Fill precedence when a field mixes characters is
`*` over `0` over space.

**String fields**

- `<####` left-justified, `>####` right-justified, `=####` centred; width = number of `#`.

Multiple values are emitted by re-applying the picture; `Apply` cycles the parsed parts list.

```basic
PRINT USING "##,###":     12345      ! 12,345
PRINT USING "$$,$$$.##":  12345.67   ! $12,345.67
PRINT USING "*****":      42         ! ***42
```

**DEVIATION:** The `^^^^` exponent (scaled-notation) field is not implemented; a
picture containing `^` treats it as literal text.

## Graphics (§13)

The coordinate-systems, attributes, and graphic-output sections are implemented:
`SET WINDOW/VIEWPORT/DEVICE WINDOW/DEVICE VIEWPORT/CLIP`, `ASK …` (with optional
`STATUS`), `CLEAR`, `SET {POINT|LINE} STYLE`, `SET {POINT|LINE|TEXT|AREA} COLOR`,
`SET`/`ASK COLOR MIX`, `GRAPH POINTS|LINES|AREA` / `GRAPH TEXT`, and the cell array
`MAT GRAPH CELLS, IN x1, y1; x2, y2: A` (ANSI X3.113 §13.3.4.4), and the text attributes
`SET`/`ASK TEXT HEIGHT` and `TEXT JUSTIFY` (§13.2.4). **Not yet:**
`MAT GRAPH POINTS|LINES|AREA`, `TEXT ANGLE`.

**Text.** **IMPLEMENTATION-DEFINED:** a text height is the font's size (a capital letter
is about 0.7 of it); a height of zero or less is the device's usual size (80 monospace
columns across the browser's screen, one cell in a terminal). A justification that isn't
one of the standard's words leaves that one as it was. A terminal draws one character a
cell whatever the height. **EXTENSIONS:** `SET`/`ASK TEXT FONT` (`"MONO"` or `"SANS"`, either
`"BOLD"`) and `TEXTWIDTH(s$)` — the width `GRAPH TEXT` would draw `s$` at, in window units,
measured by the device (the browser's canvas measures its own font; elsewhere it's
estimated from Helvetica's widths, or a monospace character 0.6 of the height).

**Rounded corners and opacity.** **EXTENSIONS:** `GRAPH LINES|AREA, ROUND r:` rounds each
corner to radius `r` (window units, measured up; round in device units, and no more than
half of either edge allows), drawn as a polygon, so every device shows it. A fourth value in
`SET COLOR MIX` is the colour's opacity, 0–1 (1 when it's left out), and `ASK COLOR MIX`
takes a fourth variable for it; a terminal leaves a colour under 0.5 undrawn.

**Colours and cell arrays.** `MAT GRAPH CELLS` takes a two-dimensional numeric array
(the analyzer rejects any other declared rank; a run-time rank change raises
**6401**): the first subscript runs horizontally, the lowest subscripts sit at the
first point, and each element's rounded value is its cell's colour.
**IMPLEMENTATION-DEFINED:** there are 256 colours (`ASK MAX COLOR` is 255 on every
backend): 0 is the background (black) and 1 white, 2–15 the bright and dark
primaries, 16–255 the xterm 256-colour palette — the starting values `ASK COLOR MIX`
reports. `SET COLOR MIX` changes what an index draws from then on (terminals also
recolour what's already on screen; colour 0 can't change a terminal's background).
The 16-colour IDE shows every colour as the nearest of its 16, the console the
nearest of its 256; the SVG backend keeps its print palette (paper white) for
colours 0–15 until they're mixed. A cell colour outside 0–255 (exception 11085,
nonfatal — the standard leaves the default to the implementation) leaves its cell
undrawn, so a cell array with `-1` in it is a sprite with see-through parts;
`SET COLOR MIX` with an index outside the device's
colours (11085, nonfatal) is ignored, and an intensity outside 0–1 (11088, nonfatal)
is taken to the nearer end. `ASK COLOR MIX … STATUS s` reports 11086 for an index
out of range (and zeros); every index has a colour from the start, so 11087 never
occurs. A zero-width or zero-height cell rectangle draws nothing (the standard
recommends a line of cells).

**Graphic input** (ANSI X3.113 §13.4 — ECMA-116 omits it): `LOCATE POINT [(device)]
[, AT x, y] : x, y` and `GET POINT …` are implemented. They wait until the user
presses the primary button over the drawing surface and assign the point in
problem coordinates (`GraphicsState.ToProblem` runs the output pipeline backwards).
`GET` differs from `LOCATE` only by picture transforms (§13.5.4.1), which aren't
implemented, so the two are the same here. The pointer is an optional
`IPointer` on the graphics device: the browser IDE's canvas provides one.
**IMPLEMENTATION-DEFINED:** only device 1 exists (any other raises **11140**); the
`AT` initial point is evaluated but can't move a mouse pointer; a pick outside the
current window is ignored and the wait continues (the standard leaves this
implementation-defined and recommends exception 8106); clicks made before the
statement runs don't answer it. With no pointing device, device 1 is simulated
from the keyboard as the standard requires: it reads `x, y` like `INPUT`.
`LOCATE`/`GET` aren't reserved words — the statements are recognised by the
`POINT` (or `MOUSE`) after them. **Not yet:** `MAT LOCATE POINT`, `LOCATE CHOICE`,
`LOCATE VALUE`, `ASK MAX … DEVICE`, `ASK PIXEL …`.

**Architecture:** a device-independent core (`GraphicsState` in
`ArcadeBasic.Runtime`) performs all coordinate mapping and clipping
(Cohen–Sutherland for lines, Sutherland–Hodgman for areas) and hands an
`IGraphicsDevice` clipped vector primitives in the normalized device unit square.
Shipped backends:
**SVG** (`arcade-basic run file.bas --svg out.svg`); the **browser IDE**'s
canvas; and a **console ANSI** backend (`AnsiGraphicsDevice` in Runtime) used by
`arcade-basic run` and standalone binaries on an interactive terminal — so
graphics programs run in a terminal too. The terminal backend draws on a
`CellSurface`, which draws
each primitive with the characters that suit it: horizontal/vertical lines as
box-drawing characters (`─ │ ┌ ┼ …`, with `┄ ┆` dashed and `┈ ┊` dotted styles),
filled areas and cell arrays as block elements at 2 × 2 per cell, other lines and points as Braille
dots (2 × 4 per cell), text as characters. **IMPLEMENTATION-DEFINED:** text goes in
the cell that holds the middle of its letters (the point is the baseline, as for
the default LEFT, BASE alignment); a cell shows one kind of drawing, so later
drawing of another kind replaces earlier, and filling with colour 0 erases. With
a window as wide and tall as the grid in cells (`ASK DEVICE SIZE` reports dots:
2 per column, 4 per row), each unit is one cell — draw text on whole rows and
lines through row middles (row + 0.3) and they never collide.

**IMPLEMENTATION-DEFINED:** the device transform (DEVICE WINDOW → DEVICE
VIEWPORT) is a plain linear remap within the unit square; physical aspect-ratio
preservation is delegated to the backend, which knows its real pixel geometry.
`ASK DEVICE SIZE` / `MAX COLOR` / `MAX … STYLE` report the active backend's
capabilities (the null backend used by a plain `run` reports a 256-colour, 3-style
device).

**DEVIATION:** invalid `SET` bounds (zero/negative size, or out of `[0,1]` where
required) are treated as the spec's nonfatal "continue with current values" by
leaving the current value unchanged; no catchable exception is raised for them in
this phase. The `^`-style picture exponent is unrelated; see PRINT USING.

## CLI / tooling

**IMPLEMENTATION-DEFINED:** Diagnostics use stable codes (`FB0001`...) with Rust-style snippets and a caret. Colour goes through ANSI when stderr is a TTY.

**IMPLEMENTATION-DEFINED:** The `build` subcommand produces a self-extracting native binary by appending a serialised bytecode payload to the running CLI binary. The binary runs the same VM as everything else, so it handles every Arcade BASIC feature (arrays/DIM, `INPUT`, `LINE INPUT`, MAT operations, `READ`/`DATA`/`RESTORE`, `PRINT USING`, `PRINT TAB(n)`, DISPLAY-mode file I/O, `WHEN`/`USE`/`CAUSE`/`RETRY`/`CONTINUE` with inline or named `HANDLER` bodies, forward `GOTO`/`GOSUB`, single-line and multi-line `DEF`, nested MAT constants, modules with PUBLIC re-export).

## Known gaps vs `examples/`

| Example | Spec-aligned? | Notes |
|---|---|---|
| `hello.bas`–`pi.bas` | Yes | Pure spec-derived |
| `startrek.bas` | Mostly | Translated from MS BASIC; deviations annotated in the file header (ON GOTO expanded, `+` → `&`, etc.) |
| `lunar.bas` | Mostly | Same translation conventions as startrek; deviations called out at the top of the file |

## Reporting a conformance bug

Open an issue with:

- The minimal `.bas` snippet.
- The ISO 10279 section (or ANSI X3.113 section) the program relies on.
- Observed output from `dotnet run --project src/ArcadeBasic.Cli -- run <file>`.
- Expected output per the spec, ideally with the relevant sentence quoted.

Conformance fixes that change observable behaviour land with both a regression test under `test/ArcadeBasic.Vm.Tests/` and an update to this document if a new deviation is introduced or an old one resolved.
