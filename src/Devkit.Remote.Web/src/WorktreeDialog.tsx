import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { api, errorMessage, requireSuccess, sendJson } from './api';
import type { ProjectTreeItem } from './types';

type Branch = { name: string; ref: string; local: boolean };
type Options = { branches: Branch[]; currentBranchRef: string | null };
type Destination = { path: string; occupied: boolean };
type Preview = { query: string; revision: number } & ({ destination: Destination } | { error: string });

export function WorktreeDialog({ project, onClose, onCreated }: {
  project: ProjectTreeItem; onClose: () => void; onCreated: (path: string) => void;
}) {
  const [options, setOptions] = useState<Options | null>(null);
  const [optionsError, setOptionsError] = useState('');
  const [newBranch, setNewBranch] = useState('');
  const [startFrom, setStartFrom] = useState('');
  const [useExistingBranch, setUseExistingBranch] = useState(false);
  const [existingBranch, setExistingBranch] = useState('');
  const [override, setOverride] = useState('');
  const [preview, setPreview] = useState<Preview | null>(null);
  const [revision, setRevision] = useState(0);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  const branch = useExistingBranch ? existingBranch : newBranch.trim();
  const destinationOverride = override.trim() ? override : null;
  const query = branch ? new URLSearchParams({
    projectPath: project.path, branch, ...(destinationOverride ? { destination: destinationOverride } : {}),
  }).toString() : '';
  const currentPreview = query && preview?.query === query && preview.revision === revision ? preview : null;
  const destination = currentPreview && 'destination' in currentPreview ? currentPreview.destination : null;

  useEffect(() => {
    const controller = new AbortController();
    void (async () => {
      try {
        const query = new URLSearchParams({ projectPath: project.path });
        const response = await fetch(`${api}/worktrees/options?${query}`, { signal: controller.signal });
        await requireSuccess(response, 'Could not load branches');
        const data = await response.json() as Options;
        if (!controller.signal.aborted) {
          setOptions(data);
          setStartFrom(data.currentBranchRef ?? '');
        }
      } catch (failure) {
        if (!controller.signal.aborted) setOptionsError(errorMessage(failure, 'Could not load branches.'));
      }
    })();
    return () => controller.abort();
  }, [project.path]);

  useEffect(() => {
    if (!query) return;
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        const response = await fetch(`${api}/worktrees/destination?${query}`, { signal: controller.signal });
        await requireSuccess(response, 'Could not preview worktree destination');
        const destination = await response.json() as Destination;
        if (!controller.signal.aborted) setPreview({ query, revision, destination });
      } catch (failure) {
        if (!controller.signal.aborted) setPreview({ query, revision, error: errorMessage(failure, 'Could not preview worktree destination.') });
      }
    }, 180);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [query, revision]);

  const canCreate = !!(options && branch && (useExistingBranch || startFrom) && destination && !destination.occupied);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending || !canCreate || !destination) return;
    setPending(true);
    setError('');
    try {
      const response = await sendJson('worktrees/create', 'POST', {
        projectPath: project.path, branch, startFrom: useExistingBranch ? null : startFrom,
        useExistingBranch, destination: destinationOverride, previewPath: destination.path,
      }, 'Could not create worktree');
      const created = await response.json() as { path: string };
      onCreated(created.path);
    } catch (failure) {
      setError(errorMessage(failure, 'Could not create worktree.'));
      setRevision(value => value + 1);
    } finally { setPending(false); }
  }

  return <WorktreeModal title="New worktree" pending={pending} onClose={onClose}>
    <p className="project-dialog-path"><strong>{project.name || project.path}</strong><code>{project.path}</code></p>
    <form onSubmit={submit}>
      <fieldset className="project-fields" disabled={pending} onChange={() => setError('')}>
        {useExistingBranch
          ? <label>Existing branch<select value={existingBranch} disabled={!options} required onChange={event => setExistingBranch(event.target.value)}>
            <option value="">Choose a local branch</option>
            {options?.branches.filter(branch => branch.local).map(branch => <option key={branch.ref} value={branch.name}>{branch.name}</option>)}
          </select></label>
          : <>
            <label>New branch name<input value={newBranch} onChange={event => setNewBranch(event.target.value)}
              placeholder="feature/search" maxLength={200} required autoFocus /></label>
            <label>Start from<select value={startFrom} disabled={!options} required onChange={event => setStartFrom(event.target.value)}>
              <option value="">Choose a starting branch</option>
              {options && <BranchChoices branches={options.branches} />}
            </select></label>
          </>}
        {!options && !optionsError && <p role="status">Loading branches…</p>}
        {optionsError && <p className="pair-dialog-error" role="alert">{optionsError}</p>}
        {options?.branches.length === 0 && <p>No branches are available in this checkout.</p>}
        <div className="worktree-preview" aria-live="polite">
          <strong>Destination</strong>
          {destination ? <code>{destination.path}</code>
            : currentPreview && 'error' in currentPreview ? <p className="pair-dialog-error">{currentPreview.error}</p>
            : <p>{query ? 'Checking destination…' : 'Choose a branch name to see the destination.'}</p>}
          {destination?.occupied && <p className="pair-dialog-error">This path already exists. Enter a different destination under Advanced.</p>}
        </div>
        <details className="worktree-advanced">
          <summary>Advanced</summary>
          <div className="project-fields">
            <label className="checkbox-label"><input type="checkbox" checked={useExistingBranch} onChange={event => setUseExistingBranch(event.target.checked)} /> Use existing branch</label>
            <label>Destination override <input value={override} onChange={event => setOverride(event.target.value)} placeholder="Absolute path to the new folder" /></label>
            <p className="pair-dialog-copy">The parent folder must already exist on this host.</p>
          </div>
        </details>
      </fieldset>
      {error && <p className="pair-dialog-error" role="alert">{error}</p>}
      <div className="pair-dialog-actions">
        <button type="button" className="quiet-button" disabled={pending} onClick={onClose}>Cancel</button>
        <button className="primary-button" disabled={pending || !canCreate}>{pending ? 'Creating…' : 'Create worktree'}</button>
      </div>
    </form>
  </WorktreeModal>;
}

function BranchChoices({ branches }: { branches: Branch[] }) {
  const local = branches.filter(branch => branch.local);
  const remote = branches.filter(branch => !branch.local);
  return <>
    {local.length > 0 && <optgroup label="Local branches">
      {local.map(branch => <option key={branch.ref} value={branch.ref}>{branch.name}</option>)}
    </optgroup>}
    {remote.length > 0 && <optgroup label="Remote-tracking branches">
      {remote.map(branch => <option key={branch.ref} value={branch.ref}>{branch.name} (remote)</option>)}
    </optgroup>}
  </>;
}

type Settings = { defaultBasePath: string; basePath: string | null };

export function WorktreeSettingsDialog({ onClose }: { onClose: () => void }) {
  const [settings, setSettings] = useState<Settings | null>(null);
  const [custom, setCustom] = useState(false);
  const [path, setPath] = useState('');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    void (async () => {
      try {
        const response = await fetch(`${api}/worktree-settings`, { signal: controller.signal });
        await requireSuccess(response, 'Could not load worktree settings');
        const data = await response.json() as Settings;
        if (!controller.signal.aborted) {
          setSettings(data);
          setCustom(data.basePath !== null);
          setPath(data.basePath ?? '');
        }
      } catch (failure) {
        if (!controller.signal.aborted) setError(errorMessage(failure, 'Could not load worktree settings.'));
      }
    })();
    return () => controller.abort();
  }, []);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || pending || (custom && !path.trim())) return;
    setPending(true);
    setError('');
    try {
      await sendJson('worktree-settings', 'PUT', { basePath: custom ? path : null }, 'Could not save worktree settings');
      onClose();
    } catch (failure) { setError(errorMessage(failure, 'Could not save worktree settings.')); }
    finally { setPending(false); }
  }

  return <WorktreeModal title="Worktree settings" pending={pending} onClose={onClose}>
    <p className="pair-dialog-copy">Set the base folder for new worktrees on this host. Existing worktrees stay where they are.</p>
    <form onSubmit={save}>
      {settings ? <fieldset className="project-fields" disabled={pending}>
        <p>Default base folder: <code className="worktree-setting-path">{settings.defaultBasePath}</code></p>
        <label className="checkbox-label"><input type="checkbox" checked={custom} onChange={event => setCustom(event.target.checked)} /> Use a custom base folder</label>
        {custom && <label>Base folder<input value={path} onChange={event => setPath(event.target.value)} placeholder="Absolute path to an existing folder" required /></label>}
      </fieldset> : !error && <p role="status">Loading worktree settings…</p>}
      {error && <p className="pair-dialog-error" role="alert">{error}</p>}
      <div className="pair-dialog-actions">
        <button type="button" className="quiet-button" disabled={pending} onClick={onClose}>Cancel</button>
        <button className="primary-button" disabled={!settings || pending || (custom && !path.trim())}>{pending ? 'Saving…' : 'Save settings'}</button>
      </div>
    </form>
  </WorktreeModal>;
}

function WorktreeModal({ title, pending, onClose, children }: {
  title: string; pending: boolean; onClose: () => void; children: ReactNode;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => { dialog.current?.showModal(); }, []);
  return <dialog ref={dialog} className="pair-dialog project-dialog" aria-labelledby="worktree-dialog-title" onCancel={event => {
    event.preventDefault();
    if (!pending) onClose();
  }}>
    <h2 id="worktree-dialog-title">{title}</h2>
    {children}
  </dialog>;
}
