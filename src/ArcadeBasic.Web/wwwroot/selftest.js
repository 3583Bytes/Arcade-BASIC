// ?selftest=ide: use the editor the way a person would and post what happened to
// /results (for the local test server). Headless Firefox has no File System Access
// API, so this covers Open and Save's fallbacks: a downloaded file, here caught
// before it reaches the disk.
import { findPictures } from './pictures.js';
import { windowsIconImages } from './icons.js';

export async function ideSelftest({ P, editor, documents, pack, openAddress, $, audio }) {
  const pause = (ms = 300) => new Promise(r => setTimeout(r, ms));
  /** Until `test()` holds (checking every 50 ms, at most `tries` times): whether it does. */
  const waitUntil = async (test, tries = 200) => { for (let i = 0; i < tries && !test(); i++) await pause(50); return test(); };
  const view = editor.view;
  const result = {};
  const step = async (name, fn) => {
    document.querySelector('#views [data-view="code"]').click();   // (each step starts in the code, as a person would)
    try { result[name] = await fn(); } catch (e) { result[name] = { error: String(e), stack: e.stack }; }
  };
  const setText = text => view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: text }, selection: { anchor: text.length } });
  const type = text => view.dispatch({ ...view.state.replaceSelection(text), userEvent: 'input.type' });
  const lineAtCursor = () => view.state.doc.lineAt(view.state.selection.main.head).text;
  const dialog = $('dialog');
  async function answer(value, text) {               // answer the next question asked
    for (let i = 0; i < 100 && !dialog.open; i++) await pause(20);
    if (!dialog.open) throw new Error('no question was asked');
    const asked = dialog.querySelector('h2').textContent;
    if (text != null) dialog.querySelector('input').value = text;
    dialog.close(value);
    await pause(50);
    return asked;
  }
  const downloads = [];
  const click = HTMLAnchorElement.prototype.click;
  HTMLAnchorElement.prototype.click = function () {
    if (this.download) downloads.push({ name: this.download, href: this.href }); else click.call(this);
  };
  const downloaded = async d => (await fetch(d.href)).text();

  await step('startup', () => ({ tabs: documents.all.map(d => d.name), active: documents.active?.name, title: document.title, hash: location.hash }));

  await step('highlighting', async () => {
    documents.newProgram();
    setText('10 LET X = INT(RND * 6) ! a die\n20 IF X > 3 THEN 10\n30 PRINT "X is"; X\nREM done\nDATA red apple, 12: PRINT red\n');
    await pause(300);
    const spans = [...view.contentDOM.querySelectorAll('.cm-line span')];
    const colourOf = (word, last = false) => { const s = spans[last ? 'findLast' : 'find'](x => x.textContent === word); return s && getComputedStyle(s).color; };
    const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
    return {
      spans: spans.length, colours: new Set(spans.map(s => getComputedStyle(s).color)).size,
      LET: colourOf('LET'), keyword: css('--syn-kw'), INT: colourOf('INT'), builtin: css('--syn-fn'),
      jumpTo: colourOf('10'), label: css('--syn-label'), comment: colourOf('! a die'), commentColour: css('--syn-com'),
      string: colourOf('"X is"'), stringColour: css('--syn-str'),
      // DATA's unquoted items are strings; after the ':' it's code again.
      unquoted: colourOf('red apple'), dataNumber: colourOf('12'), numberColour: css('--syn-num'),
      afterColon: colourOf('red', true), variableColour: css('--syn-var'),
    };
  });

  await step('themes', () => {
    const select = $('theme'), out = {};
    for (const option of select.options) {
      select.value = option.value;
      select.dispatchEvent(new Event('change'));
      out[option.value] = { editor: getComputedStyle(view.dom).backgroundColor, page: getComputedStyle(document.body).backgroundColor };
    }
    out.saved = localStorage.getItem('arcade-basic.theme');
    select.value = 'midnight';
    select.dispatchEvent(new Event('change'));
    return out;
  });

  await step('errorAsYouType', async () => {
    documents.newProgram();
    setText('PRINT (1\n');
    await pause(800);
    return { underlined: [...document.querySelectorAll('.cm-lintRange-error')].map(e => e.textContent), status: $('problems').textContent };
  });

  await step('warningAsYouType', async () => {
    setText('PRINT SCORE\nEND\n');
    await pause(800);
    return { underlined: document.querySelectorAll('.cm-lintRange-warning').length, status: $('problems').textContent };
  });

  await step('problemsPanel', async () => {
    $('problems').click();                             // the problems, in the Console
    await pause(100);
    return { view: document.documentElement.dataset.view, badge: $('consoleBadge').textContent,
             items: [...document.querySelectorAll('#problemList li')].map(li => li.textContent) };
  });

  await step('runtimeError', async () => {
    setText('10 PRINT "hi"\n20 LET A = 1 / 0\n30 END\n');
    $('run').click();
    await pause(600);
    return { marked: document.querySelector('.cm-runtimeError')?.textContent, cursorLine: lineAtCursor(), output: $('output').textContent.trim(),
             view: document.documentElement.dataset.view, logged: document.querySelector('#log li:last-child .text')?.textContent };
  });

  await step('compileErrorOnRun', async () => {
    setText('PRINT "fine"\nPRINT (1\n');
    $('run').click();
    await pause(400);
    return { logged: document.querySelector('#log li:last-child .text')?.textContent.split('\n').slice(0, 2).join(' / '),
             view: document.documentElement.dataset.view, cursorLine: lineAtCursor() };
  });

  await step('completion', async () => {
    setText('LET SCORE = 1\n');
    type('PRI');
    await pause(400);
    const keywords = [...document.querySelectorAll('.cm-tooltip-autocomplete li')].map(li => li.textContent).slice(0, 4);
    setText('LET SCORE = 1\nPRINT S');
    type('C');
    await pause(400);
    const names = [...document.querySelectorAll('.cm-tooltip-autocomplete li')].map(li => li.textContent).slice(0, 4);
    setText('PRINT "PRI');
    type('N');
    await pause(400);
    return { keywords, names, insideString: document.querySelectorAll('.cm-tooltip-autocomplete li').length };
  });

  await step('goToDefinition', async () => {
    documents.openExample('maze3d.bas');
    const text = view.state.doc.toString(), at = text.indexOf('GOSUB 2000') + 7;
    view.dispatch({ selection: { anchor: at } });
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'F12', code: 'F12', bubbles: true, cancelable: true }));
    const lineNumber = lineAtCursor();
    documents.openExample('kanban.bas');
    const call = view.state.doc.toString().indexOf('& LANENAME$(') + 4;
    view.dispatch({ selection: { anchor: call } });
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'F12', code: 'F12', bubbles: true, cancelable: true }));
    return { lineNumber, func: lineAtCursor() };
  });

  await step('examplesMenu', async () => {
    const select = $('examples');
    select.value = 'snake.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    return { active: documents.active.name, hash: location.hash, groups: [...select.querySelectorAll('optgroup')].map(g => `${g.label} ${g.children.length}`) };
  });

  await step('closeWithChanges', async () => {
    const doc = documents.newProgram();
    type('PRINT 2\n');
    const dirty = doc.dirty;
    const closing = documents.close(doc);
    const asked = await answer('');                 // Cancel
    await closing;
    const keptAfterCancel = documents.all.includes(doc);
    const again = documents.close(doc);
    await answer('close');
    await again;
    return { dirty, asked, keptAfterCancel, closedAfterClose: !documents.all.includes(doc) };
  });

  await step('saveDownloads', async () => {
    const doc = documents.newProgram();
    setText('PRINT "mine"\n');
    const saving = documents.save();
    const asked = await answer('save', 'mine');
    const saved = await saving;
    const file = downloads.at(-1);
    return { asked, saved, name: file?.name, text: file && await downloaded(file), tab: doc.name, kind: doc.kind, dirty: doc.dirty, title: document.title };
  });

  await step('crlfKept', async () => {
    const doc = await documents.openFile(new File(['10 PRINT 1\r\n20 END\r\n'], 'windows.bas'));
    const inEditor = view.state.doc.toString();
    view.dispatch({ changes: { from: view.state.doc.length, insert: '30 REM edited\n' } });
    const dirty = doc.dirty;
    const before = downloads.length;
    await documents.save();
    const file = downloads[before];
    return { inEditorHasCR: inEditor.includes('\r'), dirty, name: file?.name, saved: JSON.stringify(file && await downloaded(file)), dirtyAfter: doc.dirty };
  });

  await step('projectView', async () => {
    // A folder is a project beside the editor: its program opens in a tab, the other
    // files wait there; clicking one opens it, closing it leaves it in the project,
    // and LIBRARY finds a file that isn't open.
    const main = 'LIBRARY "demo-lib.bas"\nCALL GREET\n';
    const lib = '! demo-lib.bas — a library in the project.  @library\nSUB GREET\n  PRINT "from the project"\nEND SUB\n';
    const before = documents.all.length;
    await documents.openProject('Demo project', [
      { name: 'demo-main.bas', text: main },
      { name: 'demo-lib.bas', text: lib },
    ]);
    const listed = [...document.querySelectorAll('#project .file')].map(row => row.dataset.name);
    const opened = documents.all.length - before;
    const active = documents.active.name;
    // Opening the same folder again (as Firefox and Safari do: no file handles)
    // finds the open program by name, rather than adding a second tab.
    const reopenBefore = documents.all.length;
    await documents.openProject('Demo project', [
      { name: 'demo-main.bas', text: main },
      { name: 'demo-lib.bas', text: lib },
    ]);
    const reopenedTabs = documents.all.length - reopenBefore;
    document.querySelector('#project .file[data-name="demo-lib.bas"]').click();
    const inTab = { active: documents.active.name, tabs: documents.all.length - before };
    await documents.close(documents.active);                  // (no changes: closes at once)
    const stillListed = !!document.querySelector('#project .file[data-name="demo-lib.bas"]');
    documents.show(documents.all.find(d => d.name === 'demo-main.bas'));
    $('run').click();
    await waitUntil(() => $('stop').disabled && $('output').textContent.includes('from the project'));
    const output = $('output').textContent.trim();
    const reopened = documents.openProjectFile(documents.projectFile('demo-lib.bas'));
    const source = documents.source('demo-lib.bas');
    documents.persist();
    const session = JSON.parse(localStorage.getItem('arcade-basic.session'));
    // Save as leaves the project: the folder's file stays listed, the copy is a
    // tab of its own (the fallback: the browser downloads it).
    const mainDoc = documents.all.find(d => d.name === 'demo-main.bas');
    documents.show(mainDoc);
    const saving = documents.save(mainDoc, true);
    const asked = await answer('save', 'demo-copy');
    const savedAs = await saving;
    const detached = mainDoc.name === 'demo-copy.bas' && !documents.projectFile('demo-copy.bas') &&
                     !!documents.projectFile('demo-main.bas');
    documents.persist();
    const savedSession = JSON.parse(localStorage.getItem('arcade-basic.session'));
    // A bundled example, opened from the menu, is a project too: its program and
    // libraries are listed, the libraries don't take tabs, and one opened from the
    // panel is a tab of that project (closing it puts it back in the list).
    const exampleLibs = ['maze3d-level.bas', 'maze3d-textures.bas'];
    const exampleBefore = documents.all.length;
    const hadExampleTabs = exampleLibs.filter(n => documents.all.some(d => d.name === n));
    const select = $('examples');
    select.value = 'maze3d.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    const exampleListed = [...document.querySelectorAll('#project .file')].map(row => row.dataset.name);
    const exampleNewTabs = documents.all.slice(exampleBefore).map(d => d.name);
    const exampleTag = !document.querySelector('#project .projectKind')?.hidden;
    const exampleLibTabs = exampleLibs.filter(n => documents.all.some(d => d.name === n));
    document.querySelector('#project .file[data-name="maze3d-level.bas"]').click();
    const exampleOpen = { active: documents.active.name, kind: documents.active.kind };
    await documents.close(documents.active);
    const exampleKept = !!document.querySelector('#project .file[data-name="maze3d-level.bas"]');
    // A library shared by two examples belongs to the example whose project is showing.
    select.value = 'ui-gallery.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    select.value = 'kanban.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    document.querySelector('#project .file[data-name="ui.bas"]').click();
    $('run').click();
    await pause(150);
    const sharedOwner = { project: documents.project?.name, active: documents.active.name, hash: location.hash,
                          log: document.querySelector('#log li:last-child .text')?.textContent };
    $('stop').click();
    return { listed, opened, active, inTab, stillListed, output, reopenedTabs, reopened: reopened.name,
             source: source.text === lib, sourceKind: source.kind, kept: session.project?.files.map(f => f.name),
             asked, savedAs, detached, projectKept: savedSession.project?.files.map(f => f.name),
             exampleListed, exampleNewTabs, hadExampleTabs, exampleTag, exampleLibTabs, exampleOpen, exampleKept,
             sharedOwner };
  });

  await step('sharedLink', async () => {
    const text = 'PRINT "from a link"\nEND\n';
    const code = await pack(text);
    await openAddress('#code=' + code);
    return { codeLength: code.length, active: documents.active.name, same: view.state.doc.toString() === text };
  });

  /** A zip's files, name → contents (an export's). */
  async function unzip(bytes) {
    const at = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), files = new Map();
    let end = bytes.length - 22;
    while (end > 0 && at.getUint32(end, true) !== 0x06054b50) end--;
    for (let i = 0, entry = at.getUint32(end + 16, true); i < at.getUint16(end + 10, true); i++) {
      const method = at.getUint16(entry + 10, true), size = at.getUint32(entry + 20, true);
      const nameLength = at.getUint16(entry + 28, true), local = at.getUint32(entry + 42, true);
      const name = new TextDecoder().decode(bytes.subarray(entry + 46, entry + 46 + nameLength));
      const start = local + 30 + at.getUint16(local + 26, true) + at.getUint16(local + 28, true);
      let data = bytes.subarray(start, start + size);
      if (method === 8)
        data = new Uint8Array(await new Response(new Blob([data]).stream().pipeThrough(new DecompressionStream('deflate-raw'))).arrayBuffer());
      data.mode = (at.getUint32(entry + 38, true) >>> 16) & 0o7777;   // (its Unix permissions)
      files.set(name, data);
      entry += 46 + nameLength + at.getUint16(entry + 30, true) + at.getUint16(entry + 32, true);
    }
    return files;
  }

  await step('export', async () => {
    // File → Export: maze3d (and its two libraries) compiled and packed, as each kind this
    // site offers — a web page titled with the name given; a Mac app with the program in its
    // Resources; Windows and Linux players with it appended — each with one of its pictures
    // as its icon; and a program with an error isn't exported.
    const dialog = $('exportDialog'), nameInput = dialog.querySelector('input[name="name"]');
    const iconSelect = dialog.querySelector('select[name="icon"]'), preview = dialog.querySelector('.icon canvas');
    const same = (a, b) => !!a && !!b && a.length === b.length && a.every((x, i) => x === b[i]);
    /** A PNG's width and height, or null for something else. */
    const pngSize = data => data && data[1] === 0x50 && data[2] === 0x4E && data[3] === 0x47
      ? [new DataView(data.buffer, data.byteOffset).getUint32(16), new DataView(data.buffer, data.byteOffset).getUint32(20)] : null;
    const drawn = () => preview.getContext('2d').getImageData(0, 0, preview.width, preview.height).data.some(v => v);
    const before = downloads.length;
    documents.openExample('maze3d.bas');
    document.querySelector('[data-action="export"]').click();
    await waitUntil(() => dialog.querySelector('.kinds input'));
    await waitUntil(drawn);
    const result = {
      opened: { open: dialog.open, heading: dialog.querySelector('h2').textContent, name: nameInput.value,
                kinds: [...dialog.querySelectorAll('.kinds input')].map(i => i.value + (i.checked ? ' (chosen)' : '')),
                icons: [...iconSelect.options].map(o => o.text + (o.selected ? ' (chosen)' : '')),
                hint: !dialog.querySelector('.icon .hint').hidden, previewDrawn: drawn() },
    };
    // Its first picture as its icon (and the choice is kept for the next export).
    const blank = preview.getContext('2d').getImageData(0, 0, preview.width, preview.height).data.join();
    iconSelect.value = iconSelect.options[1].value;
    iconSelect.dispatchEvent(new Event('change'));
    await waitUntil(() => preview.getContext('2d').getImageData(0, 0, preview.width, preview.height).data.join() !== blank);
    result.opened.iconChosen = iconSelect.selectedOptions[0].text;
    for (const kind of [...dialog.querySelectorAll('.kinds input')].map(i => i.value)) {
      if (!dialog.open) { document.querySelector('[data-action="export"]').click(); await waitUntil(() => dialog.querySelector('.kinds input')); }
      if (iconSelect.selectedOptions[0].text !== result.opened.iconChosen) return { ...result, iconForgotten: iconSelect.selectedOptions[0].text };
      dialog.querySelector(`.kinds input[value="${kind}"]`).checked = true;
      nameInput.value = 'Maze 3D';
      const count = downloads.length;
      dialog.querySelector('[value="export"]').click();
      await waitUntil(() => downloads.length > count, 600);
      const exported = downloads[count];
      const bytes = new Uint8Array(await (await fetch(exported.href)).arrayBuffer());
      const files = await unzip(bytes), bytecode = P.ExportedBytecode();
      const out = { file: exported.name, megabytes: +(bytes.length / 1048576).toFixed(2), entries: [...files.keys()].length,
                    after: !dialog.querySelector('.after').hidden && [...dialog.querySelectorAll('.after [data-kind]')].find(d => !d.hidden)?.dataset.kind };
      if (kind === 'web') {
        out.has = ['index.html', 'player.js', 'screen.js', '_framework/dotnet.js', 'game.bin', 'icon.png'].filter(n => files.has(n));
        const page = new TextDecoder().decode(files.get('index.html'));
        out.title = /<title>(.*?)<\/title>/.exec(page)?.[1];
        out.iconLinked = page.includes('<link rel="icon" href="icon.png">');
        out.icon = pngSize(files.get('icon.png'));
        out.gameIsTheProgram = same(files.get('game.bin'), bytecode);
      } else if (kind === 'macos') {
        const app = 'Maze 3D.app/Contents/';
        out.has = ['Info.plist', 'MacOS/Maze 3D', 'Resources/game.bin', 'Resources/icon.icns', '_CodeSignature/CodeResources'].filter(n => files.has(app + n));
        out.executableMode = files.get(app + 'MacOS/Maze 3D')?.mode.toString(8);
        const plist = new TextDecoder().decode(files.get(app + 'Info.plist'));
        out.named = plist.includes('<key>CFBundleExecutable</key><string>Maze 3D</string>');
        out.iconNamed = plist.includes('<key>CFBundleIconFile</key><string>icon</string>');
        const icns = files.get(app + 'Resources/icon.icns');
        out.icns = icns && new TextDecoder().decode(icns.subarray(0, 4)) === 'icns' && new DataView(icns.buffer, icns.byteOffset).getUint32(4) === icns.length;
        out.sealed = ['game.bin', 'icon.icns'].filter(n => new TextDecoder().decode(files.get(app + '_CodeSignature/CodeResources')).includes(`<key>Resources/${n}</key>`));
        out.gameIsTheProgram = same(files.get(app + 'Resources/game.bin'), bytecode);
      } else {
        const name = kind === 'windows' ? 'Maze 3D.exe' : 'Maze 3D', exe = files.get(name);
        const n = exe?.length ?? 0, trailer = exe && new TextDecoder().decode(exe.subarray(n - 8));
        const at = exe && new DataView(exe.buffer, exe.byteOffset), length = exe ? at.getUint32(n - 12, true) : 0;
        out.has = [name, `${name}.png`].filter(f => files.has(f));
        out.mode = exe?.mode.toString(8);
        out.appended = trailer === 'FB-BCEND' && same(exe.subarray(n - 12 - length, n - 12), bytecode);
        if (kind === 'windows') {
          out.icon = windowsIconImages(exe).map(({ size, data }) => `${size}: ${pngSize(data)?.join('×') ?? 'not a PNG'}`);
          out.iconNote = dialog.querySelector('.status').textContent;
        } else {
          const end = n - 12 - length, iconLength = exe ? at.getUint32(end - 12, true) : 0;
          const icon = exe && new TextDecoder().decode(exe.subarray(end - 8, end)) === 'FB-ICEND' && exe.subarray(end - 12 - iconLength, end - 12);
          out.icon = pngSize(icon);
          out.iconBeside = same(icon, files.get(`${name}.png`));
        }
      }
      if (location.search.includes('keepzip')) {     // (for a test server to unpack and run)
        let binary = '';
        for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
        out.zip = btoa(binary);
      }
      result[kind] = out;
      dialog.close();
    }
    result.logged = document.querySelector('#log li:last-child .text')?.textContent;
    documents.newProgram();
    setText('PRINT "fine"\nPRINT (1\n');
    document.querySelector('[data-action="export"]').click();
    await waitUntil(() => dialog.querySelector('.kinds input'));
    dialog.querySelector('[value="export"]').click();
    await pause(300);
    result.withAnError = { dialogOpen: dialog.open, view: document.documentElement.dataset.view, cursorLine: lineAtCursor(),
                           logged: document.querySelector('#log li:last-child .text')?.textContent.split('\n')[0], downloads: downloads.length - before };
    return result;
  });

  await step('views', async () => {
    // Running shows the Output view (its screen once it draws, what it prints); when it
    // ends the Console says so; Alt+1, 2, 3 choose a view.
    const root = document.documentElement;
    const alt = digit => window.dispatchEvent(new KeyboardEvent('keydown', { key: String(digit), code: `Digit${digit}`, altKey: true, bubbles: true, cancelable: true }));
    documents.newProgram();
    setText('SET WINDOW 0, 1, 0, 1\nGRAPH AREA: 0.2, 0.2; 0.8, 0.2; 0.5, 0.8\nPRINT "drawn"\nSLEEP 0.5\n');
    const before = { view: root.dataset.view, hint: $('hint').offsetParent !== null };
    $('run').click();
    await pause(200);
    const running = { view: root.dataset.view, running: root.classList.contains('running'), screen: $('screen').offsetParent !== null,
                      output: $('output').textContent.trim(), focus: document.activeElement?.id };
    await pause(700);
    const ended = { running: root.classList.contains('running'), view: root.dataset.view,
                    log: [...document.querySelectorAll('#log li .text')].slice(-2).map(e => e.textContent) };
    alt(3); const consoleView = root.dataset.view;
    alt(1); const codeView = root.dataset.view;
    alt(2); const outputView = root.dataset.view;
    return { before, running, ended, keys: [consoleView, codeView, outputView] };
  });

  await step('playLink', async () => {
    // A play link shows a Play button and no editor; playing draws and prints, and opens no tab;
    // "Open in the editor" goes back, with the program in a tab.
    const root = document.documentElement, tabs = documents.all.length;
    const text = 'SET WINDOW 0, 1, 0, 1\nGRAPH AREA: 0.1, 0.1; 0.9, 0.1; 0.5, 0.9\nPRINT "played"\n';
    await openAddress('#play=' + await pack(JSON.stringify({ main: ['triangle.bas', text], libraries: [] })));
    const before = { player: root.classList.contains('player'), button: $('playButton').textContent,
                     editorHidden: $('editorPane').offsetParent === null, title: document.title };
    $('playButton').click();
    for (let i = 0; i < 200 && !$('output').textContent.includes('played'); i++) await pause(10);
    await pause(50);
    const played = { drawn: root.classList.contains('drawn'), screenShown: $('screen').offsetParent !== null,
                     output: $('output').textContent.trim(), status: $('playerStatus').textContent,
                     tabsAdded: documents.all.length - tabs };
    $('playerEdit').click();
    await pause(50);
    return { ...before, ...played, backInEditor: !root.classList.contains('player'), opened: documents.active.name,
             same: view.state.doc.toString() === text };
  });

  await step('soundTiming', async () => {
    // How long until the program PRINTs "after": a foreground tune holds it up, background music doesn't.
    const timeTo = async program => {
      documents.newProgram();
      setText(program);
      const t0 = performance.now();
      $('run').click();
      for (let i = 0; i < 400 && !$('output').textContent.includes('after'); i++) await pause(10);
      return Math.round(performance.now() - t0);
    };
    return {
      foregroundPlay500: await timeTo('PLAY "T240 L8 CDEC"\nPRINT "after"\n'),             // 4 eighths at T240
      backgroundPlay0: await timeTo('PLAY "MB T240 L8 CDEC"\nPRINT "after"\n'),
      sound500: await timeTo('SOUND 440, 9.1\nPRINT "after"\n'),                          // 9.1 ticks of 18.2/s
      fullQueue470: await timeTo('FOR I = 1 TO 40\nPLAY "MB T255 L16 C"\nNEXT I\nPRINT "after"\n'),   // 8 of 40 notes must play first
      twoPlaysInARow1000: await timeTo('PLAY "T240 L8 CDEC"\nPLAY "T240 L8 CDEC"\nPRINT "after"\n'),
    };
  });

  await step('webAudio', async () => {
    // With autoplay allowed (the test profile's setting), Run's click starts audio:
    // count the square waves actually started for four notes and a rest.
    let started = 0;
    const start = OscillatorNode.prototype.start;
    OscillatorNode.prototype.start = function (...args) { started++; return start.apply(this, args); };
    documents.newProgram();
    setText('PLAY "T240 L8 C D P8 E C"\nPRINT "after"\n');
    $('run').click();
    for (let i = 0; i < 200 && !$('output').textContent.includes('after'); i++) await pause(10);
    OscillatorNode.prototype.start = start;
    return { state: audio.state, oscillators: started };
  });

  await step('debugger', async () => {
    documents.newProgram();
    setText(['LET T = 0', '! add them up', 'FOR I = 1 TO 3', '  LET T = T + I', 'NEXT I', 'CALL SHOW(T)', 'END',
             'SUB SHOW(X)', '  PRINT X', 'END SUB'].join('\n') + '\n');
    await pause(700);                                  // checked: it knows where statements are
    const at = n => view.state.doc.line(n).from;
    const press = (key, shiftKey = false) =>
      window.dispatchEvent(new KeyboardEvent('keydown', { key, code: key, shiftKey, bubbles: true, cancelable: true }));
    const pausedAt = async () => {                     // the next pause: its line and variables
      for (let i = 0; i < 200 && !document.querySelector('.cm-pausedLine') && !$('stop').disabled; i++) await pause(10);
      const line = document.querySelector('.cm-pausedLine');
      if (!line) return 'ended';
      const frames = [...document.querySelectorAll('#variables .frame')].map(f => {
        const vars = [...f.querySelectorAll(':scope > table tr')].map(tr =>
          `${tr.cells[0].textContent}=${tr.cells[1]?.textContent}${tr.className === 'changed' ? '*' : ''}`);
        return `${f.querySelector('summary').textContent}: ${vars.join(' ')}`;
      });
      return { line: line.textContent.trim(), frames };
    };
    const result = {};

    // F9 on the comment: the breakpoint goes on the next statement (line 3).
    view.dispatch({ selection: { anchor: at(2) } });
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'F9', code: 'F9', bubbles: true, cancelable: true }));
    // A click beside line 9 (in the SUB).
    const gutter = document.querySelector('.cm-breakpoints').getBoundingClientRect();
    const y = view.coordsAtPos(at(9)).top + 4;
    document.elementFromPoint(gutter.left + gutter.width / 2, y)
      ?.dispatchEvent(new MouseEvent('mousedown', { clientX: gutter.left + gutter.width / 2, clientY: y, button: 0, bubbles: true }));
    result.breakpoints = editor.breakpointLines();
    result.dots = document.querySelectorAll('.cm-bp').length;

    press('F5');
    result.first = await pausedAt();
    result.panel = $('variables').hidden ? 'output' : 'variables';
    result.view = document.documentElement.dataset.view;
    result.runButton = $('run').textContent;
    press('F10');
    result.stepOver = await pausedAt();
    press('F10');
    result.stepOverAgain = await pausedAt();
    press('F5');
    result.continued = await pausedAt();
    // Hold on to the breakpoints until the SUB.
    for (let i = 0; i < 6 && result.continued?.line?.startsWith?.('FOR'); i++) { press('F5'); result.continued = await pausedAt(); }
    while (result.continued !== 'ended' && !result.continued.line.startsWith('PRINT X') && Object.keys(result).length < 40) {
      press('F5');
      result.continued = await pausedAt();
    }
    // Point at X in the SUB.
    const x = view.state.doc.line(9).from + view.state.doc.line(9).text.indexOf('X');
    const where = view.coordsAtPos(x);
    view.contentDOM.dispatchEvent(new MouseEvent('mousemove', { clientX: where.left + 2, clientY: where.top + 4, bubbles: true }));
    await pause(500);
    result.hover = document.querySelector('.cm-valueTip')?.textContent;
    press('F11', true);                                 // step out
    result.stepOut = await pausedAt();
    press('F5');
    result.end = await pausedAt();
    result.output = $('output').textContent;
    press('F11');                                       // nothing running: start, stopped at the first line
    result.startPaused = await pausedAt();
    press('F5', true);                                  // stop
    await pause(50);
    result.stoppedClean = !document.querySelector('.cm-pausedLine') && $('run').textContent === '▶ Run';
    return result;
  });

  await step('pictureEditor', async () => {
    documents.openExample('resources/maze3d.pic');
    const result = { pictures: findPictures(view.state.doc).map(p => `${p.name || '(unnamed)'} ${p.width}x${p.height} @${p.firstLine}`) };
    const stone = findPictures(view.state.doc).find(p => p.name === 'stone');
    const colourLine = view.state.doc.lineAt(view.state.doc.toString().indexOf('DATA 0.10, 0.10, 0.16')).number;
    result.before = { row: view.state.doc.line(stone.firstLine).text, colours: view.state.doc.line(colourLine).text };
    editor.goToLine(stone.firstLine);
    await pause(150);
    const lens = [...document.querySelectorAll('.cm-pictureLens')].find(l => l.textContent.includes('stone'));
    lens?.querySelector('button').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
    await pause(150);
    const dialog = $('pictureDialog');
    result.open = dialog.open;
    result.title = $('pictureTitle').textContent;
    result.source = $('pictureSource').textContent;
    result.swatches = [...document.querySelectorAll('#pictureColours .swatch')].map(s =>
      `${s.textContent}=${s.querySelector('.chip').style.background || 'clear'}`);
    // Paint the top-left pixel with "3", then fill the 0 at (4, 0)'s area... with "3" too.
    [...document.querySelectorAll('#pictureColours .swatch')].find(s => s.textContent === '3').click();
    const canvas = $('pictureCanvas'), r = canvas.getBoundingClientRect(), z = r.width / stone.width;
    const at = (x, y) => ({ clientX: r.left + (x + 0.5) * z, clientY: r.top + (y + 0.5) * z, button: 0, buttons: 1, pointerId: 1, bubbles: true });
    canvas.dispatchEvent(new PointerEvent('pointerdown', at(0, 0)));
    canvas.dispatchEvent(new PointerEvent('pointermove', at(2, 0)));     // a stroke across three pixels
    canvas.dispatchEvent(new PointerEvent('pointerup', at(2, 0)));
    // Colour 0 becomes red.
    [...document.querySelectorAll('#pictureColours .swatch')].find(s => s.textContent === '0').click();
    $('pictureInk').click();
    $('pictureInk').value = '#ff0000';
    $('pictureInk').dispatchEvent(new Event('input'));
    $('pictureUndo').click();                                            // undo the colour ...
    $('pictureRedo').click();                                            // ... and redo it
    $('pictureApply').click();
    await pause(50);
    result.closed = !dialog.open;
    result.after = { row: view.state.doc.line(stone.firstLine).text, colours: view.state.doc.line(colourLine).text };
    // One undo in the editor takes it all back.
    const mac = /Mac/.test(navigator.platform);
    view.focus();
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'z', code: 'KeyZ', metaKey: mac, ctrlKey: !mac, bubbles: true, cancelable: true }));
    result.undone = view.state.doc.line(stone.firstLine).text === result.before.row && view.state.doc.line(colourLine).text === result.before.colours;

    // A new picture from the File menu: 8 x 4, draw a row of 1s with Fill, apply.
    documents.newProgram();
    setText('PRINT "pictures"\n');
    view.dispatch({ selection: { anchor: 0 } });
    document.querySelector('[data-action="picture"]').click();
    await answer('insert', 'ship 8 x 4');
    await pause(100);
    result.newTitle = $('pictureTitle').textContent;
    result.newSwatches = [...document.querySelectorAll('#pictureColours .swatch')].map(s => s.textContent);
    [...document.querySelectorAll('#pictureColours .swatch')].find(s => s.textContent === '1').click();
    $('pictureFill').click();
    const c2 = $('pictureCanvas').getBoundingClientRect(), z2 = c2.width / 8;
    $('pictureCanvas').dispatchEvent(new PointerEvent('pointerdown', { clientX: c2.left + z2 / 2, clientY: c2.top + z2 / 2, button: 0, buttons: 1, pointerId: 2, bubbles: true }));
    $('pictureApply').click();
    await pause(50);
    result.newText = view.state.doc.toString();
    return result;
  });

  await step('colours', async () => {
    documents.newProgram();
    setText('SET LINE COLOR 2\nSET COLOR MIX (40) 0.10, 0.50, 0.90\nSET AREA COLOR 40\n');
    await pause(150);
    const swatches = () => [...view.contentDOM.querySelectorAll('.cm-swatch')];
    const result = { swatches: swatches().map(s => getComputedStyle(s).backgroundColor) };
    // Colour 2 → pick 9 from the palette.
    swatches()[0].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
    await pause(50);
    result.paletteOpen = $('paletteDialog').open;
    result.paletteCells = $('paletteGrid').children.length;
    result.paletteSelected = $('paletteGrid').querySelector('.selected')?.dataset.index;
    $('paletteGrid').children[9].click();
    $('paletteUse').click();
    await pause(50);
    result.line1 = view.state.doc.line(1).text;
    // The mix's swatch → the colour picker → red.
    swatches()[1].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
    const picker = document.querySelector('.swatchPicker');
    picker.value = '#ff0000';
    picker.dispatchEvent(new Event('input'));
    await pause(50);
    result.line2 = view.state.doc.line(2).text;
    result.mixSwatchNow = getComputedStyle(swatches()[2]).backgroundColor;   // colour 40 follows the mix
    // Tools → Colours…, then insert a SET COLOR MIX for colour 200.
    view.dispatch({ selection: { anchor: view.state.doc.length } });
    document.querySelector('[data-action="palette"]').click();
    await pause(50);
    result.toolsSource = $('paletteSource').textContent.slice(0, 40);
    $('paletteGrid').children[200].click();
    $('paletteInsert').click();
    result.inserted = view.state.doc.toString().split('\n').find(l => l.includes('(200)'));
    // maze3d's colour DATA (in its texture resource): a swatch per colour.
    documents.openExample('resources/maze3d.pic');
    editor.goToLine(view.state.doc.lineAt(view.state.doc.toString().indexOf('DATA 0.10, 0.10, 0.16')).number);
    await pause(150);
    const line92 = [...view.contentDOM.querySelectorAll('.cm-line')].find(l => l.textContent.trim().startsWith('DATA 0.10, 0.10, 0.16'));
    result.dataSwatches = line92 ? line92.querySelectorAll('.cm-swatch').length : 'no line';
    return result;
  });

  await step('tunes', async () => {
    documents.newProgram();
    setText('PLAY "T240 L8 CDEC"\nPLAY "MB T255 L32 N" & STR$(5)\nEND ! PLAY "C" here is in a comment\n');
    await pause(150);
    const result = { buttons: view.contentDOM.querySelectorAll('.cm-tune').length };
    let started = 0;
    const start = OscillatorNode.prototype.start;
    OscillatorNode.prototype.start = function (...args) { started++; return start.apply(this, args); };
    view.contentDOM.querySelector('.cm-tune button').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
    await pause(200);
    result.previewOscillators = started;
    OscillatorNode.prototype.start = start;
    // ♫: the tune editor.
    view.contentDOM.querySelectorAll('.cm-tune button')[1].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
    await pause(100);
    result.open = $('tuneDialog').open;
    result.text = $('tuneText').value;
    result.summary = $('tuneLength').textContent;
    const keys = [...$('tunePiano').children];
    keys.find(k => k.title === 'G4').click();                     // L8 in force, new notes quarters: G4
    $('tuneDialog').focus();
    $('tuneDialog').dispatchEvent(new KeyboardEvent('keydown', { key: 'k', bubbles: true, cancelable: true }));   // C5
    $('tuneRest').click();
    $('tuneTempo').value = '120';
    $('tuneTempo').dispatchEvent(new Event('change'));
    result.edited = $('tuneText').value;
    result.editedSummary = $('tuneLength').textContent;
    $('tuneText').value = 'T240 X';
    $('tuneText').dispatchEvent(new Event('input'));
    result.error = $('tuneError').textContent;
    $('tuneText').value = result.edited;
    $('tuneText').dispatchEvent(new Event('input'));
    $('tuneApply').click();
    await pause(50);
    result.line1 = view.state.doc.line(1).text;
    // Tools → Insert a tune.
    view.dispatch({ selection: { anchor: view.state.doc.line(3).from } });
    document.querySelector('[data-action="tune"]').click();
    await pause(100);
    result.newTune = $('tuneDialog').open && $('tuneText').value;
    $('tuneApply').click();
    result.line3 = view.state.doc.line(3).text;
    return result;
  });

  await step('outline', async () => {
    documents.openExample('maze3d.bas');
    if ($('outline').hidden) $('outlineToggle').click();
    await pause(100);
    const items = [...document.querySelectorAll('#outline .item')];
    const result = {
      count: items.length,
      first: items.slice(0, 8).map(b => `${b.querySelector('i').textContent} ${b.textContent.slice(1)}`),
      kinds: [...new Set(items.map(b => b.className.split(' ')[1]))],
    };
    items.find(b => b.textContent.includes('RENDER'))?.click();
    await pause(50);
    result.clicked = view.state.doc.lineAt(view.state.selection.main.head).text;
    result.current = document.querySelector('#outline .item.current')?.textContent;
    editor.foldAll();
    await pause(50);
    result.foldedPlaceholders = view.dom.querySelectorAll('.cm-foldPlaceholder').length;
    result.visibleLinesFolded = view.dom.querySelectorAll('.cm-line').length;
    editor.unfoldAll();
    await pause(50);
    result.unfolded = view.dom.querySelectorAll('.cm-foldPlaceholder').length;
    // Go to (Mod+Shift+O): by name, then by line.
    const mac = /Mac/.test(navigator.platform);
    const goTo = text => {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'O', code: 'KeyO', shiftKey: true, metaKey: mac, ctrlKey: !mac, bubbles: true, cancelable: true }));
      const input = $('goToDialog').querySelector('input');
      input.value = text;
      input.dispatchEvent(new Event('input'));
      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
      return view.state.doc.lineAt(view.state.selection.main.head);
    };
    result.goToName = goTo('door').text;
    result.goToLine = goTo('400').number;
    // A classic program: its GOSUB targets are its outline.
    documents.newProgram();
    setText('10 GOSUB 100\n20 GOSUB 200\n30 END\n100 REM draw the board\n110 RETURN\n200 PRINT "score"\n210 RETURN\n');
    await pause(400);
    result.classic = [...document.querySelectorAll('#outline .item')].map(b => b.textContent.slice(1));
    return result;
  });

  await step('projects', async () => {
    const result = {};
    const press = (key, shiftKey = false) =>
      window.dispatchEvent(new KeyboardEvent('keydown', { key, code: key, shiftKey, bubbles: true, cancelable: true }));
    const waitFor = async test => { for (let i = 0; i < 200 && !test(); i++) await pause(10); return test(); };
    // A breakpoint in maze3d's textures library, hit as the module starts up — F5 from its tab runs the game.
    const textures = documents.openExample('maze3d-textures.bas');
    const mixLine = view.state.doc.lineAt(view.state.doc.toString().search(/^\s*SET COLOR MIX/m)).number;
    view.dispatch({ selection: { anchor: view.state.doc.line(mixLine).from } });
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'F9', code: 'F9', bubbles: true, cancelable: true }));
    press('F5');
    await waitFor(() => document.querySelector('.cm-pausedLine'));
    result.ranProgram = documents.all.find(d => d.name === 'maze3d.bas') && document.querySelector('.tab .mark')?.textContent;
    result.pausedIn = documents.active.name;
    result.pausedLine = document.querySelector('.cm-pausedLine')?.textContent.trim();
    result.frame = document.querySelector('#variables .frame summary')?.textContent;
    result.status = $('stats').textContent.split(' · ')[0];
    press('F5', true);                                   // stop
    view.dispatch({ selection: { anchor: view.state.doc.line(mixLine).from } });
    view.contentDOM.dispatchEvent(new KeyboardEvent('keydown', { key: 'F9', code: 'F9', bubbles: true, cancelable: true }));
    // A program and a library of its own, in two tabs.
    documents.openShared('SUB HI\n  PRINT "hi from the helper"\nEND SUB\nSUB OOPS\n  PRINT 1 / 0\nEND SUB\n', 'helper.bas', false);
    documents.openShared('LIBRARY "helper.bas"\nCALL HI\n', 'proj.bas');
    $('run').click();
    await waitFor(() => $('stop').disabled && $('output').textContent);
    result.output = $('output').textContent.trim();
    // A mistake in the library shows on the LIBRARY line.
    const helper = documents.all.find(d => d.name === 'helper.bas');
    helper.state = helper.state.update({ changes: { from: 0, insert: 'PRINT (\n' } }).state;
    setText('LIBRARY "helper.bas"\nCALL HI\n ');
    await pause(700);
    result.libraryProblem = document.querySelector('.cm-lintRange-error')?.textContent;
    result.libraryProblemText = [...document.querySelectorAll('#problemList li')].map(li => li.textContent)[0];
    helper.state = helper.state.update({ changes: { from: 0, to: 8 } }).state;
    // A runtime error in the library: its tab, its line.
    setText('LIBRARY "helper.bas"\nCALL OOPS\n');
    $('run').click();
    await waitFor(() => $('stop').disabled && document.querySelector('.cm-runtimeError'));
    result.errorTab = documents.active.name;
    result.errorLine = document.querySelector('.cm-runtimeError')?.textContent.trim();
    result.errorText = document.querySelector('#log li:last-child .text')?.textContent;   // (errors go to the Console)
    // A shared link carries a program's own libraries.
    const code = await pack(JSON.stringify({ main: ['linked.bas', 'LIBRARY "lib2.bas"\nCALL TWO\n'], libraries: [['lib2.bas', 'SUB TWO\n  PRINT "two"\nEND SUB\n']] }));
    await openAddress('#code=' + code);
    result.linkTabs = documents.all.filter(d => ['linked.bas', 'lib2.bas'].includes(d.name)).map(d => d.name);
    $('run').click();
    await waitFor(() => $('stop').disabled && $('output').textContent);
    result.linkOutput = $('output').textContent.trim();
    return result;
  });

  await step('keptInBrowser', async () => {
    documents.persist();
    const session = JSON.parse(localStorage.getItem('arcade-basic.session'));
    return { tabs: session.docs.map(d => `${d.name}${d.saved != null ? ' (changed)' : ''}`), active: session.docs.find(d => d.id === session.active)?.name };
  });

  await step('saveExample', async () => {
    // File → Save Project As: maze3d's program, both libraries and its
    // texture resource are written, a program already in the folder comes too, and
    // the folder becomes the project. A browser without a folder picker gets a zip
    // instead; a fake folder handle stands in for the picker, so both halves are checked.
    const select = $('examples');
    select.value = 'maze3d.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    const sources = documents.projectSources();
    const picker = window.showDirectoryPicker;
    const restorePicker = () => { window.showDirectoryPicker = picker; };
    const before = downloads.length;
    let zipped;
    try {
      window.showDirectoryPicker = undefined;
      const downloaded = await documents.saveExample();
      const file = downloads[before];
      const packed = file ? await unzip(new Uint8Array(await (await fetch(file.href)).arrayBuffer())) : new Map();
      const folder = documents.project.name;
      const text = name => packed.has(`${folder}/${name}`) ? new TextDecoder().decode(packed.get(`${folder}/${name}`)) : null;
      zipped = { downloaded, name: file?.name, folder, entries: [...packed.keys()].sort(),
                 insideFolder: [...packed.keys()].every(name => name.startsWith(folder + '/')),
                 same: sources.every(source => text(source.name) === source.text) };
    } finally {
      restorePicker();
    }

    // A folder with a program of its own already in it. Its handles know their
    // folders, so resources/maze3d.pic is written and adopted like a real folder.
    const written = new Map([['handy.bas', '! handy.bas — already in the folder\n']]);
    const handles = new Map();
    const handle = name => {
      if (!handles.has(name)) handles.set(name, {
        name: name.split('/').pop(), kind: 'file',
        async getFile() { return new File([written.get(name) ?? ''], name); },
        async createWritable() { return { write: async data => written.set(name, data), close: async () => {} }; },
        async isSameEntry(other) { return other === handles.get(name); },
      });
      return handles.get(name);
    };
    const makeDir = (prefix, name) => ({
      name, kind: 'directory',
      async getFileHandle(fileName, options = {}) {
        const full = prefix ? `${prefix}/${fileName}` : fileName;
        if (!written.has(full) && !options.create) {
          const missing = new Error(`${full} is not there`); missing.name = 'NotFoundError'; throw missing;
        }
        if (!written.has(full)) written.set(full, '');
        return handle(full);
      },
      async getDirectoryHandle(dirName, options = {}) {
        const full = prefix ? `${prefix}/${dirName}` : dirName;
        if (![...written.keys()].some(key => key.startsWith(full + '/')) && !options.create) {
          const missing = new Error(`${full} is not there`); missing.name = 'NotFoundError'; throw missing;
        }
        return makeDir(full, dirName);
      },
      async *values() {
        const dirs = new Set();
        for (const key of [...written.keys()].sort()) {
          const rest = prefix ? (key.startsWith(prefix + '/') ? key.slice(prefix.length + 1) : null) : key;
          if (!rest) continue;
          const slash = rest.indexOf('/');
          if (slash >= 0) dirs.add(rest.slice(0, slash));
          else yield handle(key);
        }
        for (const dir of dirs) yield makeDir(prefix ? `${prefix}/${dir}` : dir, dir);
      },
    });
    const folder = makeDir('', 'maze3d-folder');
    const item = document.querySelector('[data-action="saveExample"]');
    try {
      window.showDirectoryPicker = async () => folder;
      const display = () => getComputedStyle(item).display;
      item.click();                       // through the File menu's action
      const savedToFolder = await waitUntil(() => documents.project?.kind === 'folder');
      const projectFiles = () => documents.project.files.map(f => [f.name, f.kind]);
      const first = { files: projectFiles(), kind: documents.project.kind, name: documents.project.name,
                      exampleTag: !document.querySelector('#project .projectKind').hidden,
                      label: item.textContent.trim(), hidden: item.hidden, display: display() };
      // It's a folder project now, so the example action is refused (and hidden).
      const againWithoutExample = await documents.saveExample();
      const disabledAfter = item.disabled, hiddenAfter = item.hidden, displayAfter = display();
      // Open the example again (as the Examples menu does), and save over those files.
      select.value = 'maze3d.bas';
      select.dispatchEvent(new Event('change'));
      await pause(50);
      const enabledAgain = !item.disabled, visibleAgain = !item.hidden, displayAgain = display();
      const again = documents.saveExample();
      const askedReplace = await answer('replace');
      const replaced = await again;
      const active = documents.active, name = active.name;
      // Saving the program writes through the folder's handle.
      setText('! changed after saving the example\n' + view.state.doc.toString());
      const saved = await documents.save();
      const throughHandle = written.get(name)?.startsWith('! changed after saving');
      // Open that folder again: its resources come back as project files, and a
      // resource saves through its own handle.
      window.showDirectoryPicker = async () => folder;
      const reopened = await documents.openFolder();
      const reopenedResource = documents.project.files.find(f => f.name === 'resources/maze3d.pic');
      if (reopenedResource) {
        documents.openProjectFile(reopenedResource);
        setText('! resource saved in place\n' + view.state.doc.toString());
      }
      const resourceSaved = reopenedResource ? await documents.save() : null;
      const resourceThroughHandle = written.get('resources/maze3d.pic')?.startsWith('! resource saved in place');
      return { zipped, writtenNames: [...written.keys()].sort(), savedToFolder, first,
               againWithoutExample, disabledAfter, hiddenAfter, displayAfter,
               enabledAgain, visibleAgain, displayAgain, askedReplace, replaced,
               fileLinked: active.handle === handle(name), saveLinked: saved && throughHandle,
               dirty: active.dirty, activeKind: active.kind,
               reopened, reopenedFiles: projectFiles(), resourceSaved, resourceThroughHandle,
               hiddenAfterReopen: item.hidden, displayAfterReopen: display(),
               project: { kind: documents.project.kind, name: documents.project.name, files: projectFiles() } };
    } finally {
      restorePicker();
    }
  });

  await step('saveExampleMenu', async () => {
    // Choosing a bundled example from the menu must enable the action even when its
    // program tab was already open (single-file and multi-file examples).
    const item = document.querySelector('[data-action="saveExample"]');
    const select = $('examples');
    const source = name => P.ExampleSource(name);
    const single = P.Examples().find(name =>
      !/@library/i.test(source(name).split('\n', 1)[0]) &&
      !/^\s*(?:\d+\s+)?LIBRARY\s/mi.test(source(name)));

    await documents.openProject('menu-test-folder', [{ name: 'only.bas', text: '10 END\n' }]);
    const display = () => getComputedStyle(item).display;
    const folderBefore = { disabled: item.disabled, hidden: item.hidden, display: display(), kind: documents.project.kind };
    let singleState = null;
    if (single) {
      documents.openExample(single);                       // a tab, not the project
      const before = item.disabled, beforeHidden = item.hidden;
      select.value = single;
      select.dispatchEvent(new Event('change'));
      await pause(50);
      singleState = { before, beforeHidden, disabled: item.disabled, hidden: item.hidden,
                      display: display(), label: item.textContent.trim(), kind: documents.project.kind,
                      files: documents.project.files.length, active: documents.active.name };
    }

    await documents.openProject('menu-test-folder-2', [{ name: 'only.bas', text: '10 END\n' }]);
    documents.openExample('maze3d.bas');
    const multiBefore = item.disabled, multiBeforeHidden = item.hidden;
    select.value = 'maze3d.bas';
    select.dispatchEvent(new Event('change'));
    await pause(50);
    return { single, folderBefore, singleState,
             multi: { before: multiBefore, beforeHidden: multiBeforeHidden,
                      disabled: item.disabled, hidden: item.hidden, display: display(),
                      label: item.textContent.trim(), kind: documents.project.kind,
                      files: documents.project.files.length, active: documents.active.name } };
  });

  HTMLAnchorElement.prototype.click = click;
  await fetch('/results', { method: 'POST', body: JSON.stringify(result, null, 2) });
}
