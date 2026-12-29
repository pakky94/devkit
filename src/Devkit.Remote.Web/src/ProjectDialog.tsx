import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, errorMessage, requireSuccess } from './api';
import type { ProjectAction } from './ProjectsPage';

type Props = {
  action: ProjectAction;
  onClose: () => void;
  onSaved: (workspacePath?: string) => void;
  onRemove: (path: string) => Promise<boolean>;
};

export function ProjectDialog({ action, onClose, onSaved, onRemove }: Props) {
  const project = action.kind === 'add' ? null : action.project;
  const [path, setPath] = useState(action.kind === 'add' ? action.path ?? '' : '');
  const [name, setName] = useState(action.kind === 'edit' ? action.project.name : '');
  const [branch, setBranch] = useState('');
  const [createBranch, setCreateBranch] = useState(true);
  const [parentPath, setParentPath] = useState('');
  const [browse, setBrowse] = useState(false);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  const dialog = useRef<HTMLDialogElement>(null);

  useEffect(() => { dialog.current?.showModal(); }, []);

  async function run(operation: () => Promise<void>, fallback: string) {
    if (pending) return;
    setPending(true);
    setError('');
    try { await operation(); }
    catch (failure) { setError(errorMessage(failure, fallback)); }
    finally { setPending(false); }
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (browse) return;
    void run(async () => {
      if (action.kind === 'add') {
        const response = await sendProjectRequest('registered-projects', 'POST', { path }, 'Could not add project');
        const registered = await response.json() as { path: string };
        onSaved(registered.path);
      } else if (action.kind === 'edit') {
        await sendProjectRequest('registered-projects', 'PATCH', {
          path: action.project.path, name: name.trim(),
        }, 'Could not save project name');
        onSaved();
      } else {
        const response = await sendProjectRequest('worktrees', 'POST', {
          projectPath: action.project.path, name: name.trim(), branch: branch.trim(), createBranch,
          ...(parentPath.trim() ? { parentPath: parentPath.trim() } : {}),
        }, 'Could not create worktree');
        const created = await response.json() as { path: string };
        onSaved(created.path);
      }
    }, 'Could not save changes.');
  }

  function remove() {
    if (!project || !window.confirm(`Remove ${project.name || project.path} from Devkit Remote? Its files and worktrees will stay on disk.`)) return;
    void run(async () => {
      if (await onRemove(project.path)) onClose();
    }, 'Could not remove project.');
  }

  const title = action.kind === 'add' ? 'Add project' : action.kind === 'edit' ? 'Edit project' : 'New worktree';
  return <dialog ref={dialog} className="pair-dialog project-dialog" aria-labelledby="project-dialog-title" onCancel={event => {
    event.preventDefault();
    if (!pending) onClose();
  }}>
    <h2 id="project-dialog-title">{title}</h2>
    {project && <p className="project-dialog-path"><strong>{project.name || project.path}</strong><code>{project.path}</code></p>}
    {action.kind === 'add' && <p className="pair-dialog-copy">Choose an existing folder on this host. If it’s inside a Git repository, Devkit Remote registers the checkout root.</p>}
    <form id="project-form" onSubmit={submit}>
      <fieldset className="project-fields" disabled={pending}>
        {action.kind === 'add' && <>
          <label>Folder path<input value={path} onChange={event => setPath(event.target.value)} required autoFocus /></label>
          <button type="button" className="outline-button" aria-expanded={browse} onClick={() => setBrowse(value => !value)}>
            {browse ? 'Hide folders' : 'Browse folders'}
          </button>
        </>}
        {action.kind === 'edit' && <>
          <label>Display name<input value={name} onChange={event => setName(event.target.value)} maxLength={120} required autoFocus /></label>
          <p className="pair-dialog-copy">This name only appears in Devkit Remote. The folder path stays the same.</p>
        </>}
        {action.kind === 'worktree' && <>
          <label>Worktree folder name<input value={name} onChange={event => setName(event.target.value)} maxLength={100} placeholder="feature-search" required autoFocus /></label>
          <label>Branch name<input value={branch} onChange={event => setBranch(event.target.value)} maxLength={200} placeholder="feature/search" required /></label>
          <label className="checkbox-label"><input type="checkbox" checked={createBranch} onChange={event => setCreateBranch(event.target.checked)} /> Create a new branch</label>
          <label>Parent folder (optional)<input value={parentPath} onChange={event => setParentPath(event.target.value)} placeholder="Defaults to the project folder" /></label>
        </>}
      </fieldset>
    </form>
    {browse && !pending && <FolderPicker onChoose={folder => { setPath(folder); setBrowse(false); setError(''); }} />}
    {error && <p className="pair-dialog-error" role="alert">{error}</p>}
    <div className="pair-dialog-actions">
      {action.kind === 'edit' && <button type="button" className="quiet-button remove-project" disabled={pending} onClick={remove}>Remove project</button>}
      <button type="button" className="quiet-button" disabled={pending} onClick={onClose}>Cancel</button>
      <button className="primary-button" form="project-form" disabled={pending || browse || (action.kind === 'add' ? !path.trim() : !name.trim()) || (action.kind === 'worktree' && !branch.trim())}>
        {pending ? 'Working…' : action.kind === 'add' ? 'Add project' : action.kind === 'edit' ? 'Save name' : 'Create worktree'}
      </button>
    </div>
  </dialog>;
}

async function sendProjectRequest(endpoint: string, method: string, body: object, failure: string) {
  const response = await fetch(`${api}/${endpoint}`, {
    method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
  });
  await requireSuccess(response, failure);
  return response;
}

type FolderListing = {
  path: string;
  parentPath: string | null;
  folders: { name: string; path: string }[];
};

function FolderPicker({ onChoose }: { onChoose: (path: string) => void }) {
  const [path, setPath] = useState<string | null>(null);
  const [listing, setListing] = useState<FolderListing | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [folderName, setFolderName] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError('');
    const url = new URL(`${api}/projects`, location.href);
    url.searchParams.set('browse', 'true');
    if (path !== null) url.searchParams.set('path', path);
    void (async () => {
      try {
        const response = await fetch(url, { signal: controller.signal });
        await requireSuccess(response, 'Could not browse folders');
        const data = await response.json() as FolderListing;
        if (!controller.signal.aborted) setListing(data);
      } catch (failure) {
        if (!controller.signal.aborted) setError(errorMessage(failure, 'Could not browse folders.'));
      } finally {
        if (!controller.signal.aborted) setLoading(false);
      }
    })();
    return () => controller.abort();
  }, [path]);

  async function createFolder(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const name = folderName?.trim();
    if (!listing || !name || creating) return;
    setCreating(true);
    setCreateError('');
    try {
      const response = await sendProjectRequest('projects', 'POST', { parentPath: listing.path, name }, 'Could not create folder');
      const created = await response.json() as { path: string };
      onChoose(created.path);
    } catch (failure) { setCreateError(errorMessage(failure, 'Could not create folder.')); }
    finally { setCreating(false); }
  }

  function goTo(next: string | null) {
    setFolderName(null);
    setCreateError('');
    setPath(next);
  }

  return <section className="folder-picker" aria-label="Host folders">
    <div className="folder-picker-actions">
      <button type="button" className="outline-button" disabled={loading || creating || path === null} onClick={() => goTo(null)}>Home</button>
      {error && listing
        ? <button type="button" className="outline-button" onClick={() => goTo(listing.path)}>Back</button>
        : <button type="button" className="outline-button" disabled={loading || creating || !listing?.parentPath} onClick={() => goTo(listing?.parentPath ?? null)}>Parent folder</button>}
    </div>
    {loading ? <p role="status">Loading folders…</p> : error ? <p className="pair-dialog-error" role="alert">{error}</p> : listing && <>
      <code className="folder-picker-path">{listing.path}</code>
      {listing.folders.length ? <ul>
        {listing.folders.map(folder => <li key={folder.path}>
          <button type="button" className="quiet-button" disabled={creating} onClick={() => goTo(folder.path)}>{folder.name}</button>
        </li>)}
      </ul> : <p>No subfolders.</p>}
      <div className="folder-picker-actions">
        <button type="button" className="outline-button" disabled={creating} onClick={() => onChoose(listing.path)}>Use this folder</button>
        <button type="button" className="outline-button" disabled={creating} aria-expanded={folderName !== null} onClick={() => {
          setFolderName(folderName === null ? '' : null);
          setCreateError('');
        }}>New folder</button>
      </div>
      {folderName !== null && <form className="project-fields" onSubmit={createFolder}>
        <label>Folder name<input value={folderName} onChange={event => setFolderName(event.target.value)} maxLength={100} required disabled={creating} /></label>
        <button className="outline-button" disabled={creating || !folderName.trim()}>{creating ? 'Creating…' : 'Create folder'}</button>
        {createError && <p className="pair-dialog-error" role="alert">{createError}</p>}
      </form>}
    </>}
  </section>;
}
