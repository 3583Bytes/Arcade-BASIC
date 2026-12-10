// The programs open in the editor, one tab each, and getting them in and out of
// files. Each remembers where it came from (an example, a file, a new program, a
// shared link) and its text as last saved, so its tab shows ● while it has changes.
//
// A project is a folder opened as one (File → Open a folder…), or a bundled example
// with its library files: the Files panel beside the editor lists them all, and only
// the ones opened are tabs. Each project file keeps its text and handle, so closing
// its tab leaves it in the project, ready to open again.
//
// Everything open is kept in this browser as you type (localStorage), so a reload
// brings it all back. In browsers with the File System Access API (Chrome, Edge) a
// file you open or save stays linked to the file on disk (IndexedDB keeps the
// link across reloads) and Save writes straight back to it; elsewhere Open is a
// file picker and Save downloads the file.
//
// A bundled example can go onto disk as a project folder (File → Save Project As…):
// every file is written, and that folder then is the project, its files linked.

import { zip } from './zip.js';

const SESSION = 'arcade-basic.session';
const TYPES = [
  { description: 'BASIC programs', accept: { 'text/plain': ['.bas', '.txt'] } },
  { description: 'Picture resources', accept: { 'text/plain': ['.pic', '.dat', '.txt'] } },
];
const saveTypes = name => /\.[^.]+$/.test(name) && !/\.(bas|txt)$/i.test(name)
  ? [TYPES[1]] : TYPES;
const canPick = 'showOpenFilePicker' in window && 'showSaveFilePicker' in window;
const canPickFolder = () => typeof window.showDirectoryPicker === 'function';
const STARTER = '! A new program\nPRINT "Hello, world!"\nEND\n';

const newId = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 8);
const isLibrary = text => /@library/i.test(text.split('\n', 1)[0]);
const isProgram = name => /\.bas$/i.test(String(name));
/** A project's data file, under resources/ or images/: text only (a picture is DATA). */
const isResourcePath = name => /^(?:resources|images)\//i.test(String(name));
const isResourceDir = name => /^(?:resources|images)$/i.test(String(name));

/**
 * editor: from createEditor. tabs: the tab strip element. project: the Files panel.
 * ask(question): a dialog (main.js). exampleSource(name): an example's text.
 * onShow(doc): a different program is showing, or the one showing changed name or
 * saved state. onProject(name, kind, showFiles): a folder or a bundled example
 * became the project (showFiles: whether a bundled example should show the Files
 * panel). notify(text): a short message for the status line.
 */
export function createDocuments({ editor, tabs, project: projectPanel, ask, exampleSource, onShow, onProject, notify }) {
  const docs = [];
  let active = null, running = null;
  let project = null;   // { name, kind: 'folder' | 'example', files: [{ id, name, text, crlf, handle, kind }] }
  const projectName = projectPanel?.querySelector('.projectName');
  const projectKind = projectPanel?.querySelector('.projectKind');
  const projectItems = projectPanel?.querySelector('.items');
  const projectEmpty = projectPanel?.querySelector('.empty');

  function make({ id = newId(), name, kind, text, saved = text, crlf = false, handle = null, cursor = 0, breakpoints = [] }) {
    return { id, name, kind, state: editor.create(text, cursor, breakpoints), saved, crlf, handle, dirty: text !== saved };
  }

  /** The project's entry for a file id (an open doc and its project file share the id). */
  function fileOf(id) { return project?.files.find(f => f.id === id) ?? null; }

  /** A new tab, shown — or, with showIt false, opened behind the one showing (a library). */
  function add(doc, showIt = true) {
    if (!showIt) {
      docs.push(doc);
      render();
      persist();
      return doc;
    }
    // An untouched new program makes way for the first thing opened after it.
    const replace = active && active.kind === 'new' && !active.dirty && active.saved === STARTER ? active : null;
    docs.push(doc);
    show(doc);
    if (replace) remove(replace);
    return doc;
  }

  function show(doc) {
    active = doc;
    editor.show(doc.state);
    render();
    onShow?.(doc);
    persist();
  }

  function remove(doc) {
    docs.splice(docs.indexOf(doc), 1);
    if (!fileOf(doc.id)) forgetHandle(doc.id);   // (a project's handle is kept for reopening)
    render();
    persist();
  }

  /** Every editor change: keep the program's state and whether it has changes. */
  function update(u) {
    if (!active) return;
    active.state = u.state;
    if (u.docChanged) {
      const dirty = u.state.doc.toString() !== active.saved;
      if (dirty !== active.dirty) {
        active.dirty = dirty;
        render();
        onShow?.(active);
      }
    }
    if (u.docChanged || u.selectionSet) persistSoon();
  }

  // -- The tab strip -----------------------------------------------------------

  function render() {
    const items = docs.map(doc => {
      const tab = document.createElement('div');
      const entry = fileOf(doc.id);
      tab.className = 'tab' + (doc === active ? ' active' : '') + (doc.dirty ? ' dirty' : '') +
        (entry ? ' inProject' : '');
      tab.title = entry
        ? `${describe(doc)} — ${project?.kind === 'example' ? 'bundled example' : 'project'} file`
        : describe(doc);
      tab.setAttribute('role', 'tab');
      tab.setAttribute('aria-selected', String(doc === active));
      const mark = document.createElement('span');
      mark.className = 'mark';
      mark.textContent = doc === running ? '▶' : '';
      const name = document.createElement('span');
      name.textContent = doc.name;
      const projectMark = entry ? document.createElement('span') : null;
      if (projectMark) {
        projectMark.className = 'projectMark';
        projectMark.textContent = '▤';
        projectMark.title = project?.kind === 'example' ? 'Bundled example file' : 'Folder project file';
      }
      const close = document.createElement('button');
      close.className = 'close';
      close.type = 'button';
      close.title = 'Close';
      close.setAttribute('aria-label', `Close ${doc.name}`);
      close.innerHTML = '<span>×</span>';
      close.addEventListener('click', e => { e.stopPropagation(); closeDoc(doc); });
      tab.addEventListener('click', () => { if (doc !== active) show(doc); editor.focus(); });
      tab.addEventListener('auxclick', e => { if (e.button === 1) closeDoc(doc); });
      tab.append(...[mark, projectMark, name, close].filter(Boolean));
      return tab;
    });
    const plus = document.createElement('button');
    plus.id = 'newTab';
    plus.type = 'button';
    plus.title = 'New program (Alt+N)';
    plus.textContent = '+';
    plus.addEventListener('click', () => newProgram());
    tabs.replaceChildren(...items, plus);
    tabs.querySelector('.tab.active')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    renderProject();
  }

  /** Where a program lives, for its tab's tooltip and the status line. */
  function describe(doc) {
    switch (doc.kind) {
      case 'example': return doc.dirty ? 'An example you\'ve changed: kept in this browser until you save it to a file' : 'An example';
      case 'shared': return 'From a shared link: kept in this browser until you save it to a file';
      case 'new': return 'A new program: kept in this browser until you save it to a file';
      default:
        if (doc.handle) return doc.dirty ? `Changes not saved to the file ${doc.name} yet` : `Saved in the file ${doc.name}`;
        return doc.dirty ? 'Changes kept in this browser; Save downloads the file' : `From the file ${doc.name}`;
    }
  }

  // -- The project: a folder's or an example's files, listed beside the editor ------

  /** The project's file with this name (any case), or null. */
  function projectFile(name) {
    return project?.files.find(f => f.name.toLowerCase() === String(name).toLowerCase()) ?? null;
  }

  /** The project's files as sources a program can name (LIBRARY or DATA FILE), with an
   *  open project tab's current text. A tab opened outside the project with the same
   *  name is a different source and is not substituted here. */
  function projectSources(exceptName = null) {
    const skip = exceptName == null ? null : String(exceptName).toLowerCase();
    return (project?.files ?? [])
      .filter(f => !skip || f.name.toLowerCase() !== skip)
      .map(f => {
        const doc = docs.find(d => d.id === f.id);
        return { name: f.name, kind: f.kind ?? 'file',
                 text: doc ? (doc === active ? editor.state : doc.state).doc.toString() : f.text };
      });
  }

  /** A file's current text: the project's copy when the project has one, else an open tab. */
  function source(name) {
    const key = String(name).toLowerCase();
    const file = projectFile(key);
    if (file) {
      const doc = docs.find(d => d.id === file.id);
      return { name: file.name, kind: file.kind ?? 'file',
               text: doc ? (doc === active ? editor.state : doc.state).doc.toString() : file.text };
    }
    const doc = docs.find(d => d.name.toLowerCase() === key);
    return doc ? { name: doc.name, kind: doc.kind, text: (doc === active ? editor.state : doc.state).doc.toString() } : null;
  }

  /** An open tab for a program file: the project's own tab when it has one, else a
   *  same-name tab opened outside the project. */
  function docForName(name) {
    const key = String(name).toLowerCase();
    const file = projectFile(key);
    if (file) return docs.find(d => d.id === file.id) ?? null;
    return docs.find(d => d.name.toLowerCase() === key) ?? null;
  }

  /** A project file in a tab: its open tab, or a new one from its kept text. A
   *  project entry keeps its own identity: a tab of the same name opened outside the
   *  project is a different source, not this file. */
  function openProjectFile(file, showIt = true) {
    if (!file) return null;
    const open = docs.find(d => d.id === file.id);
    if (open) { if (showIt && open !== active) show(open); return open; }
    const doc = make({ id: file.id, name: file.name, kind: file.kind ?? 'file', text: file.text, saved: file.text, crlf: file.crlf, handle: file.handle });
    return add(doc, showIt);
  }

  /** Make a folder's files the project, and open its program; returns the project's name. */
  async function openProject(name, files) {
    const entries = [];
    for (const file of [...(files ?? [])].filter(f => isProgram(f.name) || isResourcePath(f.name))
                                     .sort((a, b) => a.name.localeCompare(b.name))) {
      const raw = String(file.text ?? '');
      if (raw.includes('\0')) {
        if (!isResourcePath(file.name)) notify(`${file.name} isn't a text file`);
        continue;
      }
      entries.push({
        id: newId(), name: file.name, kind: isResourcePath(file.name) ? 'resource' : 'file',
        text: raw.replace(/\r\n?/g, '\n'), crlf: file.crlf ?? raw.includes('\r\n'),
        handle: file.handle ?? null,
      });
    }
    if (!entries.length) { notify('No .bas files in that folder'); return null; }

    // A file already open keeps its tab: the project entry takes that tab's id (and
    // its name, if the tab was saved as another name), so re-opening a folder is harmless.
    const previous = project;
    for (const entry of entries) {
      if (entry.handle) {
        for (const doc of docs) {
          if ((doc.kind !== 'file' && doc.kind !== 'resource') || !doc.handle) continue;
          if (await doc.handle.isSameEntry(entry.handle).catch(() => false)) {
            entry.id = doc.id;
            entry.name = doc.name;
            break;
          }
        }
        continue;
      }
      // No handles (Firefox, Safari): the same folder opened again is known by its
      // name, and its open files by theirs.
      if (previous?.name !== (name || 'Project')) continue;
      const doc = docs.find(d => (d.kind === 'file' || d.kind === 'resource') && !d.handle && d.name === entry.name &&
                                 previous.files.some(f => f.id === d.id));
      if (doc) { entry.id = doc.id; entry.name = doc.name; }
    }

    project = { name: name || 'Project', kind: 'folder', files: entries };
    render();
    persist();
    keepHandles(entries);
    openProjectFile(entries.find(f => !isResourcePath(f.name) && !isLibrary(f.text)) ?? entries[0]);
    editor.focus();
    onProject?.(project.name, 'folder', true);
    return project.name;
  }

  /** Make a bundled example and its library files the project, and open its program.
   *  The libraries stay closed in the Files panel, so only the program takes a tab. */
  function openExampleProject(program, libraries = []) {
    const names = [program, ...libraries].filter((name, i, all) =>
      name && all.findIndex(n => n.toLowerCase() === name.toLowerCase()) === i);
    if (!names.length) return null;
    const openExamples = docs.filter(d => d.kind === 'example');
    const entries = names.map(name => {
      const open = openExamples.find(d => d.name.toLowerCase() === name.toLowerCase());
      return {
        id: open?.id ?? newId(), name, kind: 'example', handle: null, crlf: false,
        text: exampleSource(name).replace(/\r\n?/g, '\n'),
      };
    });
    project = { name: program.replace(/\.bas$/i, '') || 'Example', kind: 'example', files: entries };
    render();
    persist();
    const doc = openProjectFile(entries.find(f => f.name === program) ?? entries[0]);
    editor.focus();
    // The panel takes the place of the library tabs an example used to open: show it
    // the first time (main.js decides, so a hidden panel stays hidden afterwards).
    // Every project change is announced, even when the program's tab was already open.
    onProject?.(project.name, 'example', entries.length > 1);
    return doc;
  }

  function renderProject() {
    if (!projectItems) return;
    const files = [...(project?.files ?? [])].sort((a, b) => a.name.localeCompare(b.name));
    projectName.textContent = project?.name ?? 'Files';
    projectName.title = project?.kind === 'example' ? `${project.name} — a bundled example` : project?.name ?? '';
    if (projectKind) {
      projectKind.hidden = project?.kind !== 'example';
      projectKind.textContent = 'Example';
      projectKind.title = 'A bundled example: click a file to open it in a tab';
    }
    projectItems.hidden = files.length === 0;
    projectEmpty.hidden = files.length > 0;
    projectItems.replaceChildren(...files.map(file => {
      const doc = docs.find(d => d.id === file.id);
      const row = document.createElement('button');
      row.type = 'button';
      row.className = 'file' + (doc === active ? ' active' : '') + (doc?.dirty ? ' dirty' : '');
      row.dataset.name = file.name;
      const resource = isResourcePath(file.name);
      row.title = doc ? `${describe(doc)}${doc === running ? ' — running' : ''}` :
        resource ? `${file.name} — a resource file (pictures are DATA; click to edit it in a tab)` :
        file.kind === 'example' ? `${file.name} — a bundled example file; click to open it in a tab` :
        `${file.name} — click to open it in a tab`;
      if (doc === active) row.setAttribute('aria-current', 'true');
      const state = [doc?.dirty && 'unsaved changes', doc === running && 'running'].filter(Boolean).join(', ');
      if (state) row.setAttribute('aria-description', state);
      const glyph = document.createElement('span');
      glyph.className = 'glyph';
      glyph.setAttribute('aria-hidden', 'true');
      glyph.textContent = resource ? '▦' : '▤';
      const name = document.createElement('span');
      name.className = 'name';
      name.textContent = file.name;
      const mark = document.createElement('span');
      mark.className = 'mark';
      mark.setAttribute('aria-hidden', 'true');
      mark.textContent = `${doc === running ? '▶' : ''}${doc?.dirty ? '●' : ''}`;
      row.append(glyph, name, mark);
      row.addEventListener('click', () => { openProjectFile(file); editor.focus(); });
      return row;
    }));
    projectItems.querySelector('.file.active')?.scrollIntoView({ block: 'nearest' });
  }

  // -- Opening -----------------------------------------------------------------

  function uniqueName(name) {
    const taken = n => docs.some(d => d.name === n) || (project?.files ?? []).some(f => f.name === n);
    if (!taken(name)) return name;
    const [, stem, ext] = /^(.*?)(\.[^.]*)?$/.exec(name);
    for (let n = 2; ; n++) if (!taken(`${stem}-${n}${ext ?? ''}`)) return `${stem}-${n}${ext ?? ''}`;
  }

  function newProgram() {
    const doc = make({ name: uniqueName('untitled.bas'), kind: 'new', text: STARTER, cursor: STARTER.indexOf('\n') + 1 });
    docs.push(doc);
    show(doc);
    editor.focus();
    return doc;
  }

  /** An example: its tab if it's open, a closed file of the example project's, else
   *  a new one. */
  function openExample(name, showIt = true) {
    const file = project?.kind === 'example' ? projectFile(name) : null;
    if (file) return openProjectFile(file, showIt);
    const open = docs.find(d => d.kind === 'example' && d.name === name);
    if (open) { if (showIt && open !== active) show(open); return open; }
    return add(make({ name, kind: 'example', text: exampleSource(name) }), showIt);
  }

  /** A program from a shared link (named, if it came with its libraries). */
  function openShared(text, name = 'shared.bas', showIt = true) {
    const open = docs.find(d => d.kind === 'shared' && d.state.doc.toString() === text);
    if (open) { if (showIt && open !== active) show(open); return open; }
    return add(make({ name: docs.some(d => d.name === name) ? uniqueName(name) : name, kind: 'shared', text }), showIt);
  }

  /** Read a folder's files, ready for openProject (a name or text already known is kept). */
  async function readFiles(files) {
    return Promise.all(files.map(async ({ file, handle, name, text }) =>
      ({ name: name ?? file.name, text: text ?? await file.text(), handle })));
  }

  /** A resource folder's text files (resources/ or images/), as project files. */
  async function collectResources(dir, prefix, files) {
    for await (const handle of dir.values()) {
      if (handle.kind === 'directory') {
        await collectResources(handle, `${prefix}${handle.name}/`, files);
        continue;
      }
      if (handle.kind !== 'file') continue;
      const raw = await (await handle.getFile()).text();
      if (raw.includes('\0')) continue;              // (a binary file isn't a picture resource)
      files.push({ name: `${prefix}${handle.name}`, text: raw, handle });
    }
  }

  /** The folder as a project: its files in the Files panel, its program in a tab. In
   *  Chrome and Edge they stay linked to their files; elsewhere the browser asks for
   *  the folder's files, and Save downloads them. */
  async function openFolder() {
    if (!('showDirectoryPicker' in window)) {
      return new Promise(resolve => {
        const input = document.createElement('input');
        input.type = 'file';
        input.multiple = true;
        input.webkitdirectory = true;
        input.addEventListener('change', async () => {
          try {
            // The folder's own .bas files, and text resources under resources/ or images/.
            const relative = f => {
              const path = (f.webkitRelativePath ?? '').replace(/\\/g, '/');
              return path ? path.split('/').slice(1).join('/') : f.name;
            };
            const chosen = [...input.files].map(file => ({ file, name: relative(file) }))
              .filter(({ name }) => (isProgram(name) && !name.includes('/')) || isResourcePath(name));
            if (!chosen.some(({ name }) => isProgram(name) && !name.includes('/'))) {
              notify('No .bas files in that folder'); resolve(null); return;
            }
            const root = chosen.find(({ name }) => isProgram(name) && !name.includes('/'))
              .file.webkitRelativePath?.split('/')[0] || 'Project';
            resolve(await openProject(root, await readFiles(chosen.map(({ file, name }) => ({ file, name, handle: null })))));
          } catch (e) {
            notify(`Couldn't open the folder: ${e.message}`);
            resolve(null);
          }
        });
        input.addEventListener('cancel', () => resolve(null));
        input.click();
      });
    }
    let folder;
    try { folder = await window.showDirectoryPicker({ mode: 'readwrite' }); } catch (e) {
      if (e.name !== 'AbortError') notify(`Couldn't open the folder: ${e.message}`);
      return null;
    }
    try {
      const handles = [], resourceDirs = [];
      for await (const handle of folder.values()) {
        if (handle.kind === 'file' && isProgram(handle.name)) handles.push(handle);
        else if (handle.kind === 'directory' && isResourceDir(handle.name)) resourceDirs.push(handle);
      }
      if (!handles.length) { notify(`No .bas files in ${folder.name}`); return null; }
      const files = await readFiles(await Promise.all(handles.map(async handle =>
        ({ file: await handle.getFile(), handle, name: handle.name }))));
      for (const dir of resourceDirs) await collectResources(dir, `${dir.name}/`, files);
      return await openProject(folder.name, files);
    } catch (e) {
      notify(`Couldn't open the folder: ${e.message}`);
      return null;
    }
  }

  async function openFiles() {
    if (!canPick) { pickWithInput(); return; }
    let handles;
    try {
      handles = await window.showOpenFilePicker({ types: TYPES, multiple: true });
    } catch (e) {
      if (e.name !== 'AbortError') notify(`Couldn't open: ${e.message}`);
      return;
    }
    for (const handle of handles) await openFile(await handle.getFile(), handle);
  }

  // Browsers without the File System Access API: a plain file input.
  let input = null;
  function pickWithInput() {
    if (!input) {
      input = document.createElement('input');
      input.type = 'file';
      input.accept = '.bas,.txt,.pic,.dat,text/plain';
      input.multiple = true;
      input.addEventListener('change', async () => {
        for (const file of input.files) await openFile(file);
        input.value = '';
      });
    }
    input.click();
  }

  /** A file (and its handle, where the browser gives one) in a tab. A file that's
   *  already open just gets shown. Line endings are kept as the file has them. */
  async function openFile(file, handle = null, showIt = true) {
    if (handle) {
      for (const d of docs) {
        if (d.handle && await d.handle.isSameEntry(handle).catch(() => false)) { if (showIt) show(d); return d; }
      }
    }
    const raw = await file.text();
    if (raw.includes('\0')) { notify(`${file.name} isn't a text file`); return null; }
    const text = raw.replace(/\r\n?/g, '\n');
    const doc = add(make({ name: file.name, kind: 'file', text, crlf: raw.includes('\r\n'), handle }), showIt);
    keepHandle(doc);
    return doc;
  }

  /** Files dropped on the page. (The items have to be read before anything waits.) */
  async function openDropped(dataTransfer) {
    const items = [...dataTransfer.items].filter(i => i.kind === 'file');
    const dropped = items.map(i => ({ file: i.getAsFile(), handle: canPick ? i.getAsFileSystemHandle?.() : null }));
    for (const { file, handle } of dropped) {
      const h = await handle?.catch(() => null);
      if (h && h.kind !== 'file') continue;
      if (file) await openFile(file, h ?? null);
    }
  }

  // -- Saving ------------------------------------------------------------------

  /** Save the program: to its file if it has one, else ask where (Save as). */
  async function save(doc = active, saveAs = false) {
    if (!doc) return false;
    // A folder resource keeps its project path (resources/maze3d.pic), even if the
    // browser's save dialog offers only its file name: DATA FILE names that path.
    // Save As makes a copy outside the project instead, under the name picked.
    const entry = fileOf(doc.id);
    const keepResourceName = entry?.kind === 'resource' && !saveAs ? entry.name : null;
    const text = (doc === active ? editor.state : doc.state).doc.toString();
    const data = doc.crlf ? text.replace(/\n/g, '\r\n') : text;
    try {
      if (!saveAs && doc.handle) {
        await write(doc.handle, data);
      } else if (canPick) {
        const handle = await window.showSaveFilePicker({
          suggestedName: doc.name.split('/').pop(), types: saveTypes(doc.name),
        });
        await write(handle, data);
        doc.handle = handle;
        doc.name = keepResourceName ?? handle.name;
      } else {
        let name = doc.name;
        if (!keepResourceName && (saveAs || doc.kind !== 'file')) {
          name = await ask({
            title: 'Save as', message: 'Your browser saves the file in your downloads.', input: doc.name,
            buttons: [{ label: 'Cancel' }, { label: 'Save', value: 'save', kind: 'primary' }],
          });
          if (!name) return false;
          if (!/\.[a-z0-9]+$/i.test(name)) name += '.bas';
        }
        download(data, keepResourceName ? keepResourceName.split('/').pop() : name);
        if (!keepResourceName) doc.name = name;
      }
    } catch (e) {
      if (e.name !== 'AbortError') notify(`Couldn't save: ${e.message}`);
      return false;
    }
    doc.kind = keepResourceName ? 'resource' : 'file';
    doc.saved = text;
    doc.dirty = (doc === active ? editor.state : doc.state).doc.toString() !== text;   // typed while saving?
    const file = fileOf(doc.id);
    const sameFile = !!(file && file.handle && doc.handle && await doc.handle.isSameEntry(file.handle).catch(() => false));
    if (file?.kind === 'example') {
      // Saving an example writes a copy (a download, or a new file): the bundled
      // example stays in the project, with its own text, and this tab leaves it.
      doc.id = newId();
    } else if (file && saveAs && !sameFile) {
      // A copy saved elsewhere is a tab of its own: the folder's file stays in the
      // project, with its own text and handle, and this tab leaves it.
      doc.id = newId();
    } else if (file) {
      if (!keepResourceName) file.name = doc.name;
      file.text = text;
      file.crlf = doc.crlf;
      file.handle = doc.handle;
    }
    keepHandle(doc);
    render();
    onShow?.(doc);
    persist();
    notify(doc.handle ? `Saved ${doc.name}` : `Downloaded ${doc.name}`);
    return true;
  }

  async function write(handle, data) {
    const mode = { mode: 'readwrite' };
    if (handle.queryPermission && await handle.queryPermission(mode) !== 'granted' &&
        await handle.requestPermission(mode) !== 'granted')
      throw new Error('the browser wasn\'t allowed to write the file');
    const writable = await handle.createWritable();
    await writable.write(data);
    await writable.close();
  }

  /** A name a file system accepts, for a project's zip. */
  const safeName = name => String(name).replace(/[\\/:*?"<>|\x00-\x1f]/g, '').replace(/^[.\s]+|[.\s]+$/g, '') || 'project';
  /** A project file's path in a zip, each part made safe (resources/maze3d.pic stays a folder). */
  const zipPath = name => String(name).split('/').map(safeName).join('/');
  const diskText = file => file.crlf ? file.text.replace(/\n/g, '\r\n') : file.text;

  /** The example's files, with the text in their open tabs. */
  function exampleContents() {
    return project.files.map(file => {
      const doc = docs.find(d => d.id === file.id);
      const text = doc ? (doc === active ? editor.state : doc.state).doc.toString() : file.text;
      return { id: file.id, name: file.name, text, crlf: !!file.crlf };
    });
  }

  /** A project file name's parts (resources/maze3d.pic → resources, maze3d.pic). */
  const pathParts = name => String(name).split('/').filter(part => part && part !== '.');

  /** The handle for a project file, making its folders when create is set. */
  async function fileHandleAt(folder, name, create = false) {
    const parts = pathParts(name);
    let dir = folder;
    for (const part of parts.slice(0, -1)) dir = await dir.getDirectoryHandle(part, { create });
    return dir.getFileHandle(parts[parts.length - 1], { create });
  }

  async function existsAt(folder, name) {
    try { await fileHandleAt(folder, name); return true; }
    catch (e) { if (e.name !== 'NotFoundError') throw e; return false; }
  }

  /** A file found in the folder, as a project entry — reusing an open tab's id and name. */
  async function adoptFile(handle, name, kind) {
    const raw = await (await handle.getFile()).text();
    if (raw.includes('\0')) return null;
    let id = newId(), knownName = name;
    for (const doc of docs) {
      if ((doc.kind !== 'file' && doc.kind !== 'resource') || !doc.handle ||
          typeof doc.handle.isSameEntry !== 'function') continue;
      if (await doc.handle.isSameEntry(handle).catch(() => false)) { id = doc.id; knownName = doc.name; break; }
    }
    return { id, name: knownName, kind, text: raw.replace(/\r\n?/g, '\n'), crlf: raw.includes('\r\n'), handle };
  }

  /** Write `files` into `folder` — after asking, if it already has any — and return
   *  the folder's files: the written ones, and any it already had (top-level .bas
   *  files and text files under resources/ or images/), as Open a folder would list
   *  them (so the project and the folder agree). */
  async function writeFolder(folder, files) {
    const existing = [];
    for (const file of files) if (await existsAt(folder, file.name)) existing.push(file.name);
    if (existing.length) {
      const choice = await ask({
        title: `Replace ${existing.length === 1 ? existing[0] : `${existing.length} files`}?`,
        message: `${existing.join(', ')} ${existing.length === 1 ? 'is' : 'are'} already in ${folder.name}.`,
        buttons: [{ label: 'Cancel' }, { label: 'Replace', value: 'replace', kind: 'primary' }],
      });
      if (choice !== 'replace') return null;
    }
    const entries = [];
    for (const file of files) {
      const handle = await fileHandleAt(folder, file.name, true);
      await write(handle, diskText(file));
      entries.push({ id: file.id, name: file.name, kind: isResourcePath(file.name) ? 'resource' : 'file',
                     text: file.text, crlf: file.crlf, handle });
    }
    const seen = new Set(entries.map(f => f.name));
    if (typeof folder.values === 'function') {
      try {
        const resourceDirs = [];
        for await (const handle of folder.values()) {
          if (handle.kind === 'file' && isProgram(handle.name) && !seen.has(handle.name)) {
            try {
              const entry = await adoptFile(handle, handle.name, 'file');
              if (entry) { entries.push(entry); seen.add(entry.name); }
            } catch { /* (a file it can't read isn't part of the project) */ }
          } else if (handle.kind === 'directory' && isResourceDir(handle.name)) {
            resourceDirs.push(handle);
          }
        }
        const adoptResources = async (dir, prefix) => {
          for await (const handle of dir.values()) {
            if (handle.kind === 'directory') {
              await adoptResources(handle, `${prefix}${handle.name}/`);
            } else if (handle.kind === 'file') {
              const name = `${prefix}${handle.name}`;
              if (seen.has(name)) continue;
              try {
                const entry = await adoptFile(handle, name, 'resource');
                if (entry) { entries.push(entry); seen.add(entry.name); }
              } catch { /* (a file it can't read isn't part of the project) */ }
            }
          }
        };
        for (const dir of resourceDirs) await adoptResources(dir, `${dir.name}/`);
      } catch { /* (a folder it can't list keeps the files just written) */ }
    }
    return entries;
  }

  /** Save Project As — the example's program, libraries and resources, with the changes
   *  in their open tabs — as a project folder on the computer, and make that folder the
   *  project, its files linked so Save writes to them. Without the File System Access API
   *  (Firefox, Safari) it downloads a zip to unzip, then open with File → Open a folder… */
  async function saveExample() {
    if (project?.kind !== 'example') {
      notify(active?.kind === 'example'
        ? 'Open the example from the Examples menu to save all its files'
        : project ? 'This project is already a folder on your computer' : 'Open an example from the menu first');
      return false;
    }
    const files = exampleContents();

    if (!canPickFolder()) {
      // No folder picker: a zip of a folder to make, which Open a folder opens.
      try {
        const zipFolder = safeName(project.name);
        const name = zipFolder + '.zip';
        // The zip holds a folder, so unzipping it makes the folder to open.
        download(await zip(files.map(file => ({ name: `${zipFolder}/${zipPath(file.name)}`, data: diskText(file) }))), name);
        notify(`Downloaded ${name} — unzip it, then File → Open a folder…`);
        return true;
      } catch (e) {
        notify(`Couldn't save the project: ${e.message}`);
        return false;
      }
    }

    let folder;
    try {
      folder = await window.showDirectoryPicker({ mode: 'readwrite', id: 'arcade-basic-example' });
    } catch (e) {
      if (e.name !== 'AbortError')         notify(`Couldn't save the project: ${e.message}`);
      return false;
    }
    let entries;
    try {
      entries = await writeFolder(folder, files);
    } catch (e) {
              notify(`Couldn't save the project: ${e.message}`);
      return false;
    }
    if (!entries) return false;   // (Cancel at the replace question)

    // The folder is the project now: its files stay linked, so Save writes to them.
    project = { name: folder.name, kind: 'folder', files: entries };
    for (const file of entries) {
      const doc = docs.find(d => d.id === file.id);
      if (!doc) continue;
      doc.kind = file.kind ?? 'file';
      doc.name = file.name;
      doc.handle = file.handle;
      doc.saved = file.text;
      doc.dirty = (doc === active ? editor.state : doc.state).doc.toString() !== file.text;   // typed while saving?
    }
    await keepHandles(entries);
    render();
    persist();
    onProject?.(project.name, 'folder', true);
    // A tab that belongs to the saved project stays active (and its address clears,
    // since it's a folder file now); a tab opened outside it gives way to the program,
    // so the next reload keeps this folder as the project.
    const program = entries.find(f => !isResourcePath(f.name) && !isLibrary(f.text)) ?? entries[0];
    if (active && entries.some(entry => entry.id === active.id)) onShow?.(active);
    else openProjectFile(program);
    const extra = entries.length - files.length;
    notify(`Saved ${files.length} file${files.length === 1 ? '' : 's'} to ${folder.name}${extra ? `, and ${extra} already there` : ''}`);
    return true;
  }

  function download(data, name) {
    const a = document.createElement('a');
    a.href = URL.createObjectURL(data instanceof Blob ? data : new Blob([data], { type: 'text/plain' }));
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 10_000);
  }

  // -- Closing -----------------------------------------------------------------

  async function closeDoc(doc = active) {
    if (!doc) return;
    if (doc.dirty) {
      const choice = await ask({
        title: `Close ${doc.name}?`,
        message: 'Its changes haven\'t been saved to a file.',
        buttons: [{ label: 'Cancel' }, { label: 'Close without saving', value: 'close', kind: 'danger' }, { label: 'Save', value: 'save', kind: 'primary' }],
      });
      if (choice === 'save' && !(await save(doc))) return;
      if (!choice) return;
    }
    const i = docs.indexOf(doc);
    if (i < 0) return;
    if (doc === running) running = null;
    if (doc === active) {
      active = null;
      docs.splice(i, 1);
      if (!fileOf(doc.id)) forgetHandle(doc.id);   // (its project file keeps its handle)
      if (docs.length) show(docs[Math.min(i, docs.length - 1)]);
      else newProgram();
    } else {
      remove(doc);
    }
  }

  // -- Kept in this browser ----------------------------------------------------

  let persistTimer = 0;
  function persistSoon() {
    clearTimeout(persistTimer);
    persistTimer = setTimeout(persist, 400);
  }

  function persist() {
    clearTimeout(persistTimer);
    const openIds = new Set(docs.map(d => d.id));
    const session = {
      active: active?.id,
      project: project ? {
        name: project.name, kind: project.kind,
        // An open file's text is in its doc (and its saved text too); only a closed
        // file needs its copy here, so a project isn't kept twice.
        files: project.files.map(f => ({ id: f.id, name: f.name, kind: f.kind ?? 'file',
                                         text: openIds.has(f.id) ? null : f.text, crlf: f.crlf })),
      } : null,
      docs: docs.map(d => {
        const text = d.state.doc.toString();
        return { id: d.id, name: d.name, kind: d.kind, text, saved: d.saved === text ? null : d.saved, crlf: d.crlf,
                 cursor: d.state.selection.main.head, breakpoints: editor.breakpointLines(d.state) };
      }),
    };
    try {
      localStorage.setItem(SESSION, JSON.stringify(session));
    } catch {
      /* storage full or blocked: everything still works, it just won't survive a reload */
    }
  }

  /** Bring back what was open last time; false if nothing was. */
  function restore() {
    let session = null;
    try { session = JSON.parse(localStorage.getItem(SESSION)); } catch { /* none */ }
    if (!session?.docs?.length) return false;
    const restored = session.docs.map(s => make({ ...s, saved: s.saved ?? s.text }));
    const byId = new Map(restored.map(d => [d.id, d]));
    project = session.project?.files?.length ? {
      name: session.project.name || 'Project',
      kind: session.project.kind === 'example' ? 'example' : 'folder',
      files: session.project.files.map(f => ({
        id: f.id, name: f.name, kind: f.kind === 'example' ? 'example' : f.kind === 'resource' ? 'resource' : 'file',
        crlf: !!f.crlf, handle: null,
        // An open file's saved text is in its doc; older sessions stored it here.
        text: f.text ?? byId.get(f.id)?.saved ?? '',
      })),
    } : null;
    docs.push(...restored);
    show(docs.find(d => d.id === session.active) ?? docs[0]);
    loadHandles();
    return true;
  }

  // File handles, by program id, in IndexedDB (they can't go in localStorage).
  function handles(mode, request) {
    return new Promise((resolve, reject) => {
      const open = indexedDB.open('arcade-basic', 1);
      open.onupgradeneeded = () => open.result.createObjectStore('handles');
      open.onerror = () => reject(open.error);
      open.onsuccess = () => {
        let tx, req;
        try {
          tx = open.result.transaction('handles', mode);
          req = request(tx.objectStore('handles'));
        } catch (e) {
          open.result.close();
          reject(e);   // (e.g. a handle this browser can't store: no link to keep)
          return;
        }
        tx.oncomplete = () => {
          open.result.close();
          resolve(Array.isArray(req) ? req.map(r => r.result) : req.result);
        };
        tx.onerror = () => { open.result.close(); reject(tx.error); };
      };
    });
  }
  function keepHandle(doc) {
    if (canPick && doc.handle) handles('readwrite', s => s.put(doc.handle, doc.id)).catch(() => {});
  }
  function keepHandles(files) {
    if (!canPick) return;
    const withHandle = files.filter(f => f.handle);
    if (withHandle.length) return handles('readwrite', s => withHandle.map(f => s.put(f.handle, f.id))).catch(() => {});
  }
  function forgetHandle(id) {
    if (canPick) handles('readwrite', s => s.delete(id)).catch(() => {});
  }
  async function loadHandles() {
    if (!canPick) return;
    const files = (project?.files ?? []).filter(f => (f.kind ?? 'file') !== 'example' && !f.handle);
    const waiting = docs.filter(d => (d.kind === 'file' || d.kind === 'resource') && !d.handle);
    const ids = [...new Set([...files.map(f => f.id), ...waiting.map(d => d.id)])];
    if (!ids.length) return;
    const found = await handles('readonly', s => ids.map(id => s.get(id))).catch(() => []);
    const byId = new Map(ids.map((id, i) => [id, found[i] ?? null]));
    for (const file of files) if (!file.handle) file.handle = byId.get(file.id) ?? null;
    for (const d of waiting) if (!d.handle) d.handle = byId.get(d.id) ?? null;
    render();
    if (active) onShow?.(active);
  }

  /** Refresh every program's editor state (when the engine's words arrive). */
  function refresh(update) {
    for (const d of docs) if (d !== active) d.state = update(d.state);
    if (active) active.state = editor.state;
  }

  window.addEventListener('pagehide', persist);

  return {
    get active() { return active; },
    get all() { return docs; },
    get project() { return project; },
    get canPick() { return canPick; },
    get canPickFolder() { return canPickFolder(); },
    describe, update, refresh, restore, persist, show,
    newProgram, openExample, openShared, openFiles, openFolder, openFile, openDropped, save, saveExample, close: closeDoc,
    openProject, openExampleProject, openProjectFile, projectFile, projectSources, docForName, source,
    setRunning(doc) { running = doc; render(); },
  };
}
