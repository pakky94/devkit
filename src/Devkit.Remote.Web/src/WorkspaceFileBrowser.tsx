import React from 'react';
import { api } from './api';

type Entry = { name: string; isDirectory: boolean; readable: boolean };
const baseUrl = () => window.location.href.startsWith('http') ? window.location.href : 'http://localhost/';
export function WorkspaceFileBrowser({ workspacePath, onClose, onCancelWorkspaceChange }: {
  workspacePath: string;
  onClose: () => void;
  onCancelWorkspaceChange?: (workspacePath: string) => void;
}) {
  const [activeWorkspacePath, setActiveWorkspacePath] = React.useState(workspacePath);
  const [directory, setDirectory] = React.useState('');
  const [entries, setEntries] = React.useState<Entry[]>([]);
  const [selected, setSelected] = React.useState('');
  const [content, setContent] = React.useState('');
  const [dirty, setDirty] = React.useState(false);
  const [error, setError] = React.useState('');
  const [loading, setLoading] = React.useState(false);
  const [saving, setSaving] = React.useState(false);
  const [pendingNavigation, setPendingNavigation] = React.useState<{ proceed: () => void; cancel?: () => void } | null>(null);
  const [confirming, setConfirming] = React.useState(false);
  async function browse(path = directory, targetWorkspace = activeWorkspacePath) {
    setLoading(true); setError('');
    try {
      const url = new URL(`${api}/workspace-files`, baseUrl());
      url.searchParams.set('workspacePath', targetWorkspace); url.searchParams.set('directory', path);
      const response = await fetch(url); const body = await response.json();
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not list directory.');
      setDirectory(path); setEntries(body.entries ?? []); setSelected(''); setContent(''); setDirty(false);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not list directory.'); }
    finally { setLoading(false); }
  }
  async function openFile(name: string) {
    const file = directory ? `${directory}/${name}` : name;
    setError(''); setLoading(true);
    try {
      const url = new URL(`${api}/workspace-file`, baseUrl());
      url.searchParams.set('workspacePath', activeWorkspacePath); url.searchParams.set('file', file);
      const response = await fetch(url); const body = await response.json();
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not open file.');
      setSelected(file); setContent(body.content); setDirty(false);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not open file.'); }
    finally { setLoading(false); }
  }
  async function save() {
    setSaving(true); setError('');
    try {
      const response = await fetch(`${api}/workspace-file`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ workspacePath: activeWorkspacePath, file: selected, content }) });
      if (!response.ok) { const body = await response.json(); throw new Error(body.error ?? body.title ?? 'Could not save file.'); }
      setDirty(false); return true;
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not save file.'); }
    finally { setSaving(false); }
    return false;
  }
  function navigate(action: () => void, cancel?: () => void) {
    if (dirty) { setPendingNavigation({ proceed: action, cancel }); setConfirming(true); }
    else action();
  }
  async function saveAndContinue() {
    if (await save()) { const action = pendingNavigation?.proceed; setConfirming(false); setPendingNavigation(null); action?.(); }
  }
  React.useEffect(() => { void browse(''); }, []);
  React.useEffect(() => {
    if (workspacePath === activeWorkspacePath) return;
    const previousPath = activeWorkspacePath;
    navigate(() => {
      setActiveWorkspacePath(workspacePath);
      void browse('', workspacePath);
    }, () => onCancelWorkspaceChange?.(previousPath));
  }, [workspacePath]);
  const parent = directory.includes('/') ? directory.slice(0, directory.lastIndexOf('/')) : '';
  return <section className="workspace-diff" aria-label="Workspace files">
    <header className="workspace-diff-header"><div><strong>Workspace files</strong><small>{activeWorkspacePath}{directory ? ` / ${directory}` : ''}</small></div>
      <button className="outline-button" disabled={!directory} onClick={() => navigate(() => void browse(parent))}>Up</button>
      {selected && <button className="outline-button" disabled={!dirty || saving} onClick={() => void save()}>{saving ? 'Saving…' : 'Save'}</button>}
      <button className="outline-button" onClick={() => navigate(onClose)}>Back to workspace</button>
    </header>
    {error && <p className="action-error" role="alert">{error}</p>}
    <div className="workspace-diff-body"><nav className="workspace-diff-files" aria-label="Workspace entries">
      {entries.map(entry => <button key={entry.name} disabled={!entry.isDirectory && !entry.readable} onClick={() => navigate(() => entry.isDirectory ? void browse(directory ? `${directory}/${entry.name}` : entry.name) : void openFile(entry.name))}>{entry.name}{entry.isDirectory ? '/' : ''}</button>)}
      {!entries.length && !loading && <p>Empty directory.</p>}
    </nav>
    <textarea className="workspace-diff-text" aria-label="File contents" value={content} readOnly={!selected} onChange={event => { setContent(event.target.value); setDirty(true); }} />
    </div>
    {confirming && <div className="dialog-backdrop"><section className="confirm-dialog" role="dialog" aria-modal="true" aria-labelledby="unsaved-title">
      <h2 id="unsaved-title">Unsaved changes</h2><p>Save changes to {selected} before leaving?</p>
      <button className="primary-button" disabled={saving} onClick={() => void saveAndContinue()}>{saving ? 'Saving…' : 'Save'}</button>
      <button className="outline-button" onClick={() => { const action = pendingNavigation?.proceed; setConfirming(false); setPendingNavigation(null); setDirty(false); action?.(); }}>Discard</button>
      <button className="outline-button" onClick={() => { const cancel = pendingNavigation?.cancel; setConfirming(false); setPendingNavigation(null); cancel?.(); }}>Cancel</button>
    </section></div>}
  </section>;
}
