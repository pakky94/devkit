import React from 'react';
import { createPortal } from 'react-dom';
import { api } from './api';
import { Icon } from './components/Icon';
import { MarkdownContent } from './MarkdownContent';
import { SyntaxHighlightedEditor } from './SyntaxHighlightedEditor';
import { sourceLanguageForPath } from './syntaxLanguages';

type Entry = { name: string; isDirectory: boolean; readable: boolean };
export type FileBrowserHandle = { navigate: (proceed: () => void, cancel?: () => void) => void };

export function WorkspaceFileBrowser({ workspacePath, ref }: {
  workspacePath: string;
  ref?: React.Ref<FileBrowserHandle>;
}) {
  const [directory, setDirectory] = React.useState('');
  const [entries, setEntries] = React.useState<Entry[]>([]);
  const [expanded, setExpanded] = React.useState<Set<string>>(() => new Set());
  const [children, setChildren] = React.useState<Record<string, Entry[]>>({});
  const [selected, setSelected] = React.useState('');
  const [content, setContent] = React.useState('');
  const [savedContent, setSavedContent] = React.useState('');
  const [wrapLines, setWrapLines] = React.useState(false);
  const [markdownPreview, setMarkdownPreview] = React.useState(false);
  const dirty = content !== savedContent;
  const [error, setError] = React.useState('');
  const [loading, setLoading] = React.useState(true);
  const [saving, setSaving] = React.useState(false);
  const [pendingNavigation, setPendingNavigation] = React.useState<{ proceed: () => void; cancel?: () => void } | null>(null);
  const unsavedTitle = React.useId();
  const confirmDialog = React.useRef<HTMLDialogElement>(null);
  async function browse(path: string) {
    setLoading(true); setError('');
    try {
      const url = new URL(`${api}/workspace-files`, location.href);
      url.searchParams.set('workspacePath', workspacePath); url.searchParams.set('directory', path);
      const response = await fetch(url); const body = await response.json();
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not list directory.');
      setDirectory(path); setEntries(body.entries ?? []); setChildren({}); setExpanded(new Set()); setSelected(''); setContent(''); setSavedContent('');
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not list directory.'); }
    finally { setLoading(false); }
  }
  async function openFile(file: string) {
    setError(''); setLoading(true);
    try {
      const url = new URL(`${api}/workspace-file`, location.href);
      url.searchParams.set('workspacePath', workspacePath); url.searchParams.set('file', file);
      const response = await fetch(url); const body = await response.json();
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not open file.');
      setSelected(file); setContent(body.content); setSavedContent(body.content);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not open file.'); }
    finally { setLoading(false); }
  }
  async function toggleFolder(path: string) {
    if (expanded.has(path)) {
      setExpanded(current => { const next = new Set(current); next.delete(path); return next; });
      return;
    }
    if (!children[path]) {
      setLoading(true); setError('');
      try {
        const url = new URL(`${api}/workspace-files`, location.href);
        url.searchParams.set('workspacePath', workspacePath); url.searchParams.set('directory', path);
        const response = await fetch(url); const body = await response.json();
        if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not list directory.');
        setChildren(current => ({ ...current, [path]: body.entries ?? [] }));
      } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not list directory.'); }
      finally { setLoading(false); }
    }
    setExpanded(current => new Set(current).add(path));
  }
  async function save() {
    setSaving(true); setError('');
    try {
      const response = await fetch(`${api}/workspace-file`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ workspacePath, file: selected, content }) });
      if (!response.ok) { const body = await response.json(); throw new Error(body.error ?? body.title ?? 'Could not save file.'); }
      setSavedContent(content); return true;
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not save file.'); }
    finally { setSaving(false); }
    return false;
  }
  function navigate(action: () => void, cancel?: () => void) {
    if (dirty) setPendingNavigation({ proceed: action, cancel });
    else action();
  }
  async function saveAndContinue() {
    if (await save()) { setPendingNavigation(null); pendingNavigation?.proceed(); }
  }
  function cancelNavigation() {
    setPendingNavigation(null);
    pendingNavigation?.cancel?.();
  }
  React.useEffect(() => { if (pendingNavigation) confirmDialog.current?.showModal(); }, [pendingNavigation]);
  React.useImperativeHandle(ref, () => ({ navigate }));
  React.useEffect(() => { void browse(''); }, [workspacePath]);
  React.useEffect(() => {
    if (!dirty) return;
    function warn(event: BeforeUnloadEvent) { event.preventDefault(); event.returnValue = ''; }
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [dirty]);

  const folders = directory ? directory.split('/') : [];
  const busy = loading || saving;
  const isMarkdown = selected.toLowerCase().endsWith('.md');
  const showingMarkdownPreview = isMarkdown && markdownPreview;
  const highlightable = !isMarkdown && !!sourceLanguageForPath(selected);
  return <section className="workspace-tool" aria-label="Workspace files">
    <div className="workspace-tool-body">
      <aside className="workspace-tool-sidebar">
        <header className="workspace-tool-heading">
          <strong>Browse files</strong>
          <nav className="workspace-file-path" aria-label="Directory path">
            <button type="button" className="text-button" title={workspacePath} disabled={busy || !directory} onClick={() => navigate(() => void browse(''))}>Root</button>
            {folders.map((name, index) => <React.Fragment key={index}><span aria-hidden="true">/</span>
              <button type="button" className="text-button" disabled={busy || index === folders.length - 1} onClick={() => navigate(() => void browse(folders.slice(0, index + 1).join('/')))}>{name}</button>
            </React.Fragment>)}
          </nav>
        </header>
        <nav className="workspace-tool-list" aria-label="Workspace entries">
          {(() => {
            const renderEntries = (items: Entry[], parent: string, depth = 0): React.ReactNode => items.map(entry => {
              const path = parent ? `${parent}/${entry.name}` : entry.name;
              const unavailable = !entry.isDirectory && !entry.readable;
              const open = expanded.has(path);
              return <div key={path}>
                <div className="workspace-browser-row" style={{ paddingLeft: 8 + depth * 14 }}>
                  {entry.isDirectory && <button type="button" className="workspace-tree-toggle" aria-label={`${open ? 'Collapse' : 'Expand'} ${entry.name}`} aria-expanded={open} disabled={busy}
                    onClick={() => navigate(() => void toggleFolder(path))}>{open ? '⌄' : '›'}</button>}
                  <button type="button" className="workspace-entry-button" disabled={busy || unavailable} aria-current={!entry.isDirectory && path === selected ? 'true' : undefined}
                    onClick={() => entry.isDirectory ? void toggleFolder(path) : navigate(() => void openFile(path))}>
                    <Icon name={entry.isDirectory ? 'folder' : 'file'} /><span>{entry.name}</span>{unavailable && <small>Unavailable</small>}
                  </button>
                </div>
                {entry.isDirectory && open && children[path] && renderEntries(children[path], path, depth + 1)}
              </div>;
            });
            return renderEntries(entries, directory);
          })()}
          {!entries.length && <p role="status">{loading ? 'Loading directory…' : !error && 'Empty directory.'}</p>}
        </nav>
      </aside>
      <div className="workspace-tool-preview">
        {selected && <header className="workspace-tool-heading"><div className="workspace-tool-filename"><Icon name="file" /><strong title={selected}>{selected}</strong>{dirty && <small className="workspace-file-unsaved">Unsaved</small>}</div>
          <div className="workspace-tool-actions">
            {!showingMarkdownPreview && <button type="button" className="text-button" aria-pressed={wrapLines} onClick={() => setWrapLines(value => !value)}>Wrap lines</button>}
            {isMarkdown && <button type="button" className="text-button" aria-pressed={showingMarkdownPreview} onClick={() => setMarkdownPreview(value => !value)}>{showingMarkdownPreview ? 'Edit Markdown' : 'Preview Markdown'}</button>}
            {!showingMarkdownPreview && <button type="button" className="outline-button" disabled={!dirty || busy} onClick={() => void save()}>{saving ? 'Saving…' : 'Save'}</button>}
          </div>
        </header>}
        {error && <p className="action-error" role="alert">{error}</p>}
        {selected ? showingMarkdownPreview
          ? <div className="workspace-tool-code workspace-file-markdown wrap-lines" aria-label="Markdown preview"><MarkdownContent text={content} /></div>
          : highlightable
            ? <SyntaxHighlightedEditor file={selected} value={content} wrapLines={wrapLines} readOnly={busy} onChange={setContent} />
            : <textarea className={`workspace-tool-code${wrapLines ? ' wrap-lines' : ''}`} aria-label="File contents" value={content} readOnly={busy} spellCheck={false} onChange={event => setContent(event.target.value)} />
          : <div className="workspace-tool-empty"><Icon name="file" /><strong>{loading && entries.length ? 'Opening file…' : 'Select a file'}</strong><p>Choose a text file to view or edit it.</p></div>}
      </div>
    </div>
    {pendingNavigation && createPortal(<dialog className="workspace-unsaved-dialog" ref={confirmDialog} aria-labelledby={unsavedTitle}
      onCancel={event => { event.preventDefault(); if (!saving) cancelNavigation(); }}>
      <h2 id={unsavedTitle}>Unsaved changes</h2><p>Save changes to {selected} before leaving?</p>
      {error && <p role="alert">{error}</p>}
      <div className="workspace-unsaved-actions">
        <button className="outline-button" autoFocus disabled={saving} onClick={cancelNavigation}>Cancel</button>
        <button className="outline-button" disabled={saving} onClick={() => { setPendingNavigation(null); setContent(savedContent); pendingNavigation.proceed(); }}>Discard</button>
        <button className="primary-button" disabled={saving} onClick={() => void saveAndContinue()}>{saving ? 'Saving…' : 'Save'}</button>
      </div>
    </dialog>, document.body)}
  </section>;
}
