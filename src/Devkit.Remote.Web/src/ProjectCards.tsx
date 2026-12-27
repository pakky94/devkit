import { useEffect, useState, type FormEvent } from 'react';
import { api, errorMessage } from './api';
import { Icon } from './components/Icon';
import type { ProjectEntry, WorktreeEntry } from './types';

export function DirectoryCard({ directory, registered, onOpen, onRegister }: { directory: ProjectEntry; registered: boolean; onOpen: () => void; onRegister: () => void }) {
  return <article className="project-card directory-card"><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag">{registered ? 'PROJECT' : 'FOLDER'}</span></div><h3>{directory.name}</h3><p>{directory.path}</p><div className="project-meta"><button onClick={onOpen}>Browse <Icon name="arrow" /></button>{!registered && <button className="project-open" onClick={onRegister}>Add project</button>}</div></article>;
}

export function ProjectCard({ project, selected, onOpen, onRegister, onSelect, onTerminal }: { project: ProjectEntry; selected: boolean; onOpen: () => void; onRegister: () => void; onSelect: () => void; onTerminal: () => void }) {
  return <article className={`project-card ${selected ? 'selected-project' : ''}`}><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag git-tag">{selected ? 'PROJECT' : 'GIT REPOSITORY'}</span></div><h3>{project.name}</h3><p>{project.path}</p><div className="project-meta"><button onClick={onOpen}>Browse <Icon name="arrow" /></button>{selected ? <button className="project-open" onClick={onSelect}>Workspaces <Icon name="branch" /></button> : <button className="project-open" onClick={onRegister}>Add project</button>}</div>{selected && <button className="card-terminal-button" onClick={onTerminal}><Icon name="terminal" /> Open terminal</button>}</article>;
}

export function WorktreeSection({ project, onOpenTerminal, onWorkspaceCreated }: { project: ProjectEntry | null; onOpenTerminal: (path: string) => void; onWorkspaceCreated?: (path: string) => void }) {
  const [worktrees, setWorktrees] = useState<{ items: WorktreeEntry[] | null; error: string; loading: boolean }>({ items: null, error: '', loading: false });
  const [showForm, setShowForm] = useState(false);
  const [name, setName] = useState('');
  const [branch, setBranch] = useState('');
  const [createBranch, setCreateBranch] = useState(true);
  const [parentPath, setParentPath] = useState('');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    if (!project) { setWorktrees({ items: null, error: '', loading: false }); return () => { active = false; }; }
    setWorktrees({ items: null, error: '', loading: true });
    const url = new URL(`${api}/worktrees`, location.href); url.searchParams.set('projectPath', project.path);
    fetch(url).then(async response => {
      if (!response.ok) throw new Error(`Worktrees endpoint returned ${response.status}.`);
      const data = await response.json(); if (!Array.isArray(data)) throw new Error('Worktrees endpoint returned an unexpected response.');
      if (active) setWorktrees({ items: data as WorktreeEntry[], error: '', loading: false });
    }).catch(failure => { if (active) setWorktrees({ items: null, error: failure instanceof Error ? failure.message : 'Could not load worktrees.', loading: false }); });
    return () => { active = false; };
  }, [project?.path]);
  async function createWorktree(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!project || pending || !name.trim() || !branch.trim()) return;
    setPending(true); setError('');
    try {
      const response = await fetch(`${api}/worktrees`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ projectPath: project.path, name: name.trim(), branch: branch.trim(), createBranch, ...(parentPath.trim() ? { parentPath: parentPath.trim() } : {}) }) });
      if (!response.ok) throw new Error(`Could not create worktree (${response.status}).`);
      const created = await response.json() as { path: string };
      setName(''); setBranch(''); setShowForm(false);
      const url = new URL(`${api}/worktrees`, location.href); url.searchParams.set('projectPath', project.path);
      const refreshed = await fetch(url); if (!refreshed.ok) throw new Error(`Worktree created, but the list could not be refreshed (${refreshed.status}).`);
      const data = await refreshed.json(); if (!Array.isArray(data)) throw new Error('Worktree created, but the list response was unexpected.');
      setWorktrees({ items: data as WorktreeEntry[], error: '', loading: false });
      onWorkspaceCreated?.(created.path);
    } catch (failure) { setError(errorMessage(failure, 'Could not create worktree.')); }
    finally { setPending(false); }
  }
  return <section className="section-block" id="worktrees"><div className="section-heading"><div><span className="section-kicker">CHECKOUTS</span><h2>Worktrees <span className="muted-count">{worktrees.items?.length ?? (project ? '—' : '0')}</span></h2></div>{project && <button className="outline-button" onClick={() => { setShowForm(value => !value); setError(''); }}><Icon name="plus" /> New worktree</button>}</div>
    {!project ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Choose a Git repository first</h3><p>Select a repository above to load its worktrees.</p></div></div>
      : <>{showForm && <form className="inline-create worktree-form" onSubmit={createWorktree}><label>Worktree name<input value={name} onChange={event => setName(event.target.value)} required placeholder="feature-search" disabled={pending} /></label><label>Branch<input value={branch} onChange={event => setBranch(event.target.value)} required placeholder="feature/search" disabled={pending} /></label><label className="checkbox-label"><input type="checkbox" checked={createBranch} onChange={event => setCreateBranch(event.target.checked)} disabled={pending} /> Create a new branch</label><label>Parent directory <span className="optional">(optional)</span><input value={parentPath} onChange={event => setParentPath(event.target.value)} placeholder="Defaults to host behavior" disabled={pending} /></label><button className="primary-button" disabled={pending || !name.trim() || !branch.trim()}>{pending ? 'Creating…' : 'Create worktree'}</button>{error && <p className="action-error" role="alert">{error}</p>}</form>}
        {worktrees.loading ? <div className="compact-empty"><span className="loading-spinner small" />Loading worktrees…</div> : worktrees.error ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Worktrees could not be loaded</h3><p>{worktrees.error}</p></div></div> : worktrees.items?.length ? <div className="worktree-list">{worktrees.items.map(item => <article className="worktree-item" key={item.path}><span className="mini-icon"><Icon name="branch" /></span><div><strong>{item.branch || 'Detached worktree'}</strong><code>{item.path}</code></div><button onClick={() => onOpenTerminal(item.path)}><Icon name="terminal" /> Open terminal</button></article>)}</div> : <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>No worktrees found</h3><p>Create a worktree for {project.name} when you’re ready.</p></div></div>}</>}
  </section>;
}

