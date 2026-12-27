import React, { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { createPortal } from 'react-dom';
import './style.css';

const api = '/remote/v1';
const TerminalPanel = React.lazy(() => import('./TerminalPanel.jsx'));

function Icon({ name }) {
  const paths = {
    grid: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
    folder: <><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h5l2 2h8A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z" /></>,
    branch: <><circle cx="7" cy="5" r="2" /><circle cx="17" cy="19" r="2" /><circle cx="17" cy="5" r="2" /><path d="M7 7v5a7 7 0 0 0 7 7h1M17 7v4a4 4 0 0 1-4 4h-1" /></>,
    terminal: <><path d="m4 17 5-5-5-5M12 19h8" /></>,
    plus: <><path d="M12 5v14M5 12h14" /></>,
    search: <><circle cx="10.8" cy="10.8" r="6.8" /><path d="m16 16 4.5 4.5" /></>,
    arrow: <><path d="M5 12h14M13 6l6 6-6 6" /></>,
    dots: <><circle cx="5" cy="12" r="1" /><circle cx="12" cy="12" r="1" /><circle cx="19" cy="12" r="1" /></>,
  };
  return <svg className="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}

function App() {
  const [activeView, setActiveView] = useState('sessions');
  const [sidebarSessionsHost, setSidebarSessionsHost] = useState(null);

  return (
    <div className="app-shell">
      <aside className="sidebar" aria-label="Workspace navigation">
        <a className="brand" href="#" aria-label="Devkit Remote home"><span className="brand-mark">d<span>.</span></span><span className="brand-name">devkit<span>remote</span></span></a>
        <div className="host-card"><span className="host-dot" /><div><strong>Local host</strong><small>Loopback only</small></div></div>
        <nav className="primary-nav" aria-label="Main">
          <button className={`nav-item ${activeView === 'projects' ? 'active' : ''}`} aria-current={activeView === 'projects' ? 'page' : undefined} onClick={() => setActiveView('projects')}><Icon name="folder" />Projects</button>
          <button className={`nav-item ${activeView === 'worktrees' ? 'active' : ''}`} aria-current={activeView === 'worktrees' ? 'page' : undefined} onClick={() => setActiveView('worktrees')}><Icon name="branch" />Worktrees</button>
          <button className={`nav-item ${activeView === 'sessions' ? 'active' : ''}`} aria-current={activeView === 'sessions' ? 'page' : undefined} onClick={() => setActiveView('sessions')}><Icon name="terminal" />Sessions</button>
        </nav>
        <div className="sidebar-sessions" ref={setSidebarSessionsHost} />
        <div className="sidebar-bottom"><div className="secure-note"><span className="secure-icon">✳</span><p><strong>Local-only access.</strong><br />The host listens on loopback.</p></div><div className="profile"><div className="avatar">D</div><div className="profile-copy"><strong>Developer</strong><small>Personal workspace</small></div></div></div>
      </aside>
      <main className="main-content" id="overview">
        <header className="topbar"><div className="breadcrumb"><span>Workspace</span><span className="crumb-slash">/</span><strong>{activeView === 'sessions' ? 'Conversation' : activeView === 'worktrees' ? 'Worktrees' : 'Projects'}</strong></div><div className="top-actions"><span className="secure-label"><span />Local-only host</span></div></header>
        <div className={`page-wrap ${activeView === 'sessions' ? 'conversation-page' : ''}`}>
          {activeView !== 'sessions' && <div className="welcome-row"><div><p className="eyebrow">YOUR DEVELOPMENT SPACE</p><h1>{activeView === 'worktrees' ? 'Worktrees' : 'Projects'}<span>.</span></h1><p className="subhead">Manage your project directories and checkouts on this host.</p></div><span className="date-chip">REMOTE WORKSPACE</span></div>}
          <Workspace activeView={activeView} setActiveView={setActiveView} sidebarSessionsHost={sidebarSessionsHost} />
          {activeView !== 'sessions' && <footer className="page-footer"><span>DEVKIT REMOTE <i>·</i> BUILT FOR YOUR WORKFLOW</span><span>Private by design <b>✳</b></span></footer>}
        </div>
      </main>
    </div>
  );
}

function selectedFromUrl() { return new URLSearchParams(location.search).get('session'); }
function workspaceFromUrl() { return new URLSearchParams(location.search).get('workspace'); }

function Workspace({ activeView, setActiveView, sidebarSessionsHost }) {
  const [sessionId, setSessionId] = useState(selectedFromUrl);
  const [workspacePath, setWorkspacePath] = useState(workspaceFromUrl);
  const [connection, setConnection] = useState({ snapshot: null, message: 'Connecting to sessions…' });
  const [projects, setProjects] = useState({ items: null, message: 'Checking project availability…' });
  const [registeredProjects, setRegisteredProjects] = useState({ items: null, message: 'Loading projects…' });
  const [layout, setLayout] = useState(null);
  const [loadedLayoutPath, setLoadedLayoutPath] = useState(null);
  const [layoutError, setLayoutError] = useState('');
  const [currentPath, setCurrentPath] = useState(null);
  const [listingVersion, setListingVersion] = useState(0);
  const [rootError, setRootError] = useState('');
  const [selectedProject, setSelectedProject] = useState(null);
  const [showDirectoryForm, setShowDirectoryForm] = useState(false);
  const [directoryName, setDirectoryName] = useState('');
  const [directoryPending, setDirectoryPending] = useState(false);
  const [directoryError, setDirectoryError] = useState('');
  const [terminalCwd, setTerminalCwd] = useState('');
  async function refreshRegisteredProjects() {
    try {
      const response = await fetch(`${api}/registered-projects`);
      if (!response.ok) throw new Error(`Registered projects endpoint returned ${response.status}.`);
      const items = await response.json();
      if (!Array.isArray(items)) throw new Error('Registered projects endpoint returned an unexpected response.');
      setRegisteredProjects({ items, message: '' });
    } catch (error) {
      setRegisteredProjects({ items: null, message: error.message || 'Could not load registered projects.' });
    }
  }
  useEffect(() => { void refreshRegisteredProjects(); }, []);
  useEffect(() => {
    let active = true;
    setLayout(null);
    setLoadedLayoutPath(null);
    setLayoutError('');
    if (!workspacePath) return () => { active = false; };
    const url = new URL(`${api}/workspace-layout`, location.href);
    url.searchParams.set('workspacePath', workspacePath);
    fetch(url).then(async response => {
      if (!response.ok) {
        const detail = await response.json().catch(() => ({}));
        throw new Error(detail.error || `Workspace layout endpoint returned ${response.status}.`);
      }
      const saved = await response.json();
      if (active) { setLayout(saved); setLoadedLayoutPath(workspacePath); }
    }).catch(error => {
      if (active) { setLayout(null); setLayoutError(error.message || 'Could not load this workspace layout.'); setLoadedLayoutPath(workspacePath); }
    });
    return () => { active = false; };
  }, [workspacePath]);
  useEffect(() => {
    if (!layout || loadedLayoutPath !== workspacePath || !connection.snapshot || !workspacePath) return;
    const existing = new Set(layout.windows.filter(window => window.kind === 'session').map(window => window.sessionId));
    const closed = new Set(layout.closedSessionIds ?? []);
    const missing = connection.snapshot.sessions.filter(session => session.directory === workspacePath && !existing.has(session.id) && !closed.has(session.id));
    if (!missing.length) return;
    const windows = [...layout.windows];
    const panes = layout.panes.length ? [...layout.panes] : [{ id: 'pane-1', windowIds: [], activeWindowId: null }];
    const firstPane = panes[0];
    for (const session of missing) {
      const id = `session:${session.id}`;
      windows.push({ id, kind: 'session', sessionId: session.id, shellId: null, title: session.title });
      firstPane.windowIds = [...firstPane.windowIds, id];
      firstPane.activeWindowId = id;
    }
    setLayout({ ...layout, windows, panes, closedSessionIds: layout.closedSessionIds ?? [] });
  }, [connection.snapshot, layout, loadedLayoutPath, workspacePath]);
  useEffect(() => {
    if (!layout || loadedLayoutPath !== workspacePath || !workspacePath) return;
    const timer = setTimeout(() => {
      void fetch(`${api}/workspace-layout`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ workspacePath, ...layout }),
      });
    }, 120);
    return () => clearTimeout(timer);
  }, [layout, loadedLayoutPath, workspacePath]);
  useEffect(() => {
    let active = true;
    fetch(`${api}/projects/root`).then(async response => {
      if (!response.ok) throw new Error(`Root location endpoint returned ${response.status}.`);
      const data = await response.json();
      if (!data?.path || typeof data.path !== 'string') throw new Error('Root location endpoint returned an unexpected response.');
      if (active) { setCurrentPath(data.path); setRootError(''); }
    }).catch(failure => { if (active) setRootError(failure.message || 'Could not load a safe browse location.'); });
    return () => { active = false; };
  }, []);
  useEffect(() => {
    let active = true;
    if (currentPath === null) return () => { active = false; };
    const url = new URL(`${api}/projects`, location.href);
    if (currentPath) url.searchParams.set('path', currentPath);
    fetch(url).then(async response => {
      if (!response.ok) throw new Error(`Projects endpoint returned ${response.status}.`);
      const data = await response.json();
      if (!Array.isArray(data)) throw new Error('Projects endpoint returned an unexpected response.');
      if (active) setProjects({ items: data, message: '' });
    }).catch(error => { if (active) setProjects({ items: null, message: `${error.message || 'Projects are unavailable.'}` }); });
    return () => { active = false; };
  }, [currentPath, listingVersion]);
  async function createDirectory(event) {
    event.preventDefault();
    const name = directoryName.trim();
    if (!name || !currentPath || directoryPending) return;
    setDirectoryPending(true); setDirectoryError('');
    try {
      const response = await fetch(`${api}/projects`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ parentPath: currentPath, name }) });
      if (!response.ok) throw new Error(`Could not create directory (${response.status}).`);
      setDirectoryName(''); setShowDirectoryForm(false);
      setListingVersion(value => value + 1);
    } catch (failure) { setDirectoryError(failure.message || 'Could not create directory.'); }
    finally { setDirectoryPending(false); }
  }
  useEffect(() => {
    function restoreSelection() { setSessionId(selectedFromUrl()); setWorkspacePath(workspaceFromUrl()); }
    window.addEventListener('popstate', restoreSelection);
    return () => window.removeEventListener('popstate', restoreSelection);
  }, []);
  useEffect(() => {
    let active = true; let currentSocket; let retry; let attempt = 0;
    function connect() {
      const url = new URL(`${api}/sessions`, location.href); url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      const socket = new WebSocket(url, 'devkit.remote.v1'); currentSocket = socket;
      socket.onmessage = ({ data }) => {
        if (!active || socket !== currentSocket) return;
        try {
          const frame = JSON.parse(data); attempt = 0;
          setConnection(frame.type === 'snapshot' ? { snapshot: frame.snapshot, message: '' } : { snapshot: null, message: frame.message || 'Session data unavailable.' });
        } catch { setConnection({ snapshot: null, message: 'Received an unreadable response from the session service.' }); }
      };
      socket.onerror = () => { if (active && socket === currentSocket) setConnection(previous => ({ ...previous, message: 'Session connection interrupted. Reconnecting…' })); };
      socket.onclose = () => {
        if (!active || socket !== currentSocket) return;
        setConnection(previous => ({ ...previous, message: 'Disconnected. Reconnecting…' }));
        retry = setTimeout(connect, Math.min(500 * 2 ** attempt++, 8_000));
      };
    }
    function reconnectWhenVisible() {
      if (document.visibilityState !== 'visible') return;
      clearTimeout(retry); currentSocket?.close(); setConnection(previous => ({ ...previous, message: 'Reconnecting…' })); connect();
    }
    setConnection(previous => ({ ...previous, message: 'Connecting to sessions…' }));
    document.addEventListener('visibilitychange', reconnectWhenVisible); window.addEventListener('online', reconnectWhenVisible); connect();
    return () => { active = false; clearTimeout(retry); document.removeEventListener('visibilitychange', reconnectWhenVisible); window.removeEventListener('online', reconnectWhenVisible); currentSocket?.close(); };
  }, []);
  function writeSelection(nextWorkspacePath, nextSessionId = null) {
    const url = new URL(location.href);
    if (nextWorkspacePath) url.searchParams.set('workspace', nextWorkspacePath);
    else url.searchParams.delete('workspace');
    if (nextSessionId) url.searchParams.set('session', nextSessionId);
    else url.searchParams.delete('session');
    history.pushState(null, '', url);
    setWorkspacePath(nextWorkspacePath);
    setSessionId(nextSessionId);
    setActiveView('sessions');
  }
  function selectWorkspace(path) { writeSelection(path); }
  function openTerminalForPath(path) { writeSelection(path); setTerminalCwd(path); }
  function selectSession(session) {
    const registeredPaths = (registeredProjects.items ?? []).flatMap(project => project.workspaces.map(workspace => workspace.path));
    const matchingPath = registeredPaths.find(path => path === session.directory) ?? null;
    writeSelection(matchingPath, session.id);
  }
  async function registerProject(path) {
    try {
      const response = await fetch(`${api}/registered-projects`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ path }),
      });
      if (!response.ok) {
        const detail = await response.json().catch(() => ({}));
        throw new Error(detail.error || `Could not register project (${response.status}).`);
      }
      const project = await response.json();
      await refreshRegisteredProjects();
      writeSelection(project.path);
      return true;
    } catch (failure) {
      setRootError(failure.message || 'Could not register project.');
      return false;
    }
  }
  async function unregisterProject(path) {
    if (!window.confirm(`Remove ${path} from the project list? Files and worktrees will not be deleted.`)) return;
    const activeProject = (registeredProjects.items ?? []).find(project => project.path === path);
    const removeActiveWorkspace = activeProject?.workspaces.some(workspace => workspace.path === workspacePath);
    const url = new URL(`${api}/registered-projects`, location.href); url.searchParams.set('path', path);
    const response = await fetch(url, { method: 'DELETE' });
    if (response.ok) {
      await refreshRegisteredProjects();
      if (removeActiveWorkspace) writeSelection(null);
    }
  }
  const snapshot = connection.snapshot;
  const registeredPaths = new Set((registeredProjects.items ?? []).map(project => project.path));
  const sessionListProps = {
    snapshot, connection, sessionId, projects: registeredProjects.items ?? [], workspacePath, onSelectWorkspace: selectWorkspace,
    onSelectSession: selectSession, onRegisterProject: registerProject, onUnregisterProject: unregisterProject,
  };
  return <>
    {sidebarSessionsHost && createPortal(<ProjectWorkspaceNav {...sessionListProps} />, sidebarSessionsHost)}
    <div className={`workspace-content ${activeView === 'sessions' ? 'sessions-view' : 'management-view'}`}>
    {activeView !== 'sessions' && <div className="workspace-tools">
    {activeView === 'projects' && <section className="section-block" id="projects"><div className="section-heading"><div><span className="section-kicker">BROWSE HOST FOLDERS</span><h2>Projects <span className="muted-count">{projects.items?.length ?? '—'}</span></h2></div><button className="outline-button" onClick={() => { setShowDirectoryForm(value => !value); setDirectoryError(''); }} disabled={!currentPath}><Icon name="plus" /> New folder</button></div>
      <p className="section-description">Open folders to browse. New folder creates a directory only; Git repositories are labeled and can be selected to manage worktrees.</p>
      <div className="path-bar"><span className="path-label">CURRENT FOLDER</span><code>{currentPath ?? 'Loading safe location…'}</code>{currentPath && <button onClick={async () => { try { const response = await fetch(`${api}/projects/root`); if (!response.ok) throw new Error(`Root location endpoint returned ${response.status}.`); const root = await response.json(); setCurrentPath(root.path); setSelectedProject(null); setRootError(''); } catch (failure) { setRootError(failure.message || 'Could not return to the root location.'); } }}>Home</button>}{currentPath && currentPath !== '/' && <button onClick={() => setCurrentPath(currentPath.replace(/\/[^/]+\/?$/, '') || '/')}>Parent folder</button>}{currentPath && !registeredPaths.has(currentPath) && <button onClick={() => void registerProject(currentPath)}>Add current folder</button>}</div>
      {rootError && <p className="action-error" role="alert">{rootError}</p>}
      {showDirectoryForm && <form className="inline-create" onSubmit={createDirectory}><label htmlFor="directory-name">Folder name</label><input id="directory-name" value={directoryName} onChange={event => setDirectoryName(event.target.value)} required maxLength={120} placeholder="e.g. my-project" disabled={directoryPending} /><button className="primary-button" disabled={directoryPending || !directoryName.trim()}>{directoryPending ? 'Creating…' : 'Create folder'}</button>{directoryError && <p className="action-error" role="alert">{directoryError}</p>}</form>}
      {projects.items?.length ? <div className="project-grid">{projects.items.map(project => project.isGit
        ? <ProjectCard key={project.path} project={project} selected={registeredPaths.has(project.path)} onOpen={() => { setCurrentPath(project.path); setSelectedProject(project); }} onRegister={() => void registerProject(project.path)} onSelect={() => { setSelectedProject(project); setActiveView('worktrees'); }} onTerminal={() => openTerminalForPath(project.path)} />
        : <DirectoryCard key={project.path} directory={project} registered={registeredPaths.has(project.path)} onOpen={() => { setCurrentPath(project.path); setSelectedProject(null); }} onRegister={() => void registerProject(project.path)} />)}</div> : <div className="empty-panel"><div className="empty-graphic"><Icon name="folder" /><span>+</span></div><div><h3>{projects.items ? 'This folder is empty' : currentPath === null ? 'Finding a safe browse location' : 'Projects could not be loaded'}</h3><p>{projects.items ? 'Create a folder here or browse to an existing Git repository.' : projects.message || rootError || 'Loading the host-provided browse location…'}</p></div><button className="text-button" onClick={() => setListingVersion(value => value + 1)}>{projects.items ? 'Refresh listing' : 'Try again'} <Icon name="arrow" /></button></div>}
      {selectedProject && <div className="selected-repo"><span>SELECTED REPOSITORY</span><strong>{selectedProject.name}</strong><code>{selectedProject.path}</code></div>}
    </section>}
    {activeView === 'worktrees' && <div className="worktrees-view">
      <label className="worktree-project-picker">Repository
        <select value={selectedProject?.path ?? ''} onChange={event => setSelectedProject(registeredProjects.items?.find(project => project.path === event.target.value && project.isGit) ?? null)}>
          <option value="">Choose a Git repository</option>
          {registeredProjects.items?.filter(project => project.isGit).map(project => <option key={project.path} value={project.path}>{project.name}</option>)}
        </select>
      </label>
      <WorktreeSection project={selectedProject} onOpenTerminal={openTerminalForPath} onWorkspaceCreated={path => { void refreshRegisteredProjects(); writeSelection(path); }} />
    </div>}
    </div>}
    {activeView === 'sessions' && <div className="conversation-workspace">
      <div className="mobile-workspace-picker"><ProjectWorkspaceNav {...sessionListProps} /></div>
      <WorkspaceWindows
        connection={connection}
        sessions={snapshot?.sessions ?? []}
        workspacePath={workspacePath}
        layout={loadedLayoutPath === workspacePath ? layout : null}
        layoutError={layoutError}
        setLayout={setLayout}
        selectedSessionId={sessionId}
        onOpenSession={id => { setSessionId(id); const url = new URL(location.href); url.searchParams.set('workspace', workspacePath); url.searchParams.set('session', id); history.replaceState(null, '', url); }}
        terminalCwd={terminalCwd}
        onClearTerminal={setTerminalCwd}
      />
    </div>}
    </div>
  </>;
}

function ProjectWorkspaceNav({ snapshot, connection, sessionId, projects, workspacePath, onSelectWorkspace, onSelectSession, onRegisterProject, onUnregisterProject }) {
  const sessions = snapshot?.sessions ?? [];
  const workspaces = projects.flatMap(project => project.workspaces.map(workspace => ({ ...workspace, project })));
  const unassigned = sessions.filter(session => !workspaces.some(workspace => workspace.path === session.directory));
  return (
    <nav className="project-workspace-nav" aria-label="Projects and workspaces">
      <div className="list-heading"><span>PROJECT WORKSPACES</span><span>{projects.length}</span></div>
      {connection.message && <div className="session-state" role="status"><span className="loading-spinner small" />{connection.message}</div>}
      {projects.map(project => (
        <section className="project-tree" key={project.path}>
          <div className="project-tree-heading">
            <Icon name="folder" />
            <strong title={project.path}>{project.name}</strong>
            <button type="button" aria-label={`Unregister ${project.name}`} title="Remove from project list" onClick={() => onUnregisterProject(project.path)}>×</button>
          </div>
          <ul>{project.workspaces.map(workspace => (
            <li key={workspace.path}>
              <button className={`workspace-tree-button ${workspacePath === workspace.path ? 'active' : ''}`} aria-current={workspacePath === workspace.path ? 'page' : undefined} onClick={() => onSelectWorkspace(workspace.path)}>
                <span className={`workspace-tree-mark ${workspace.isMain ? 'main' : ''}`} />
                <span><strong>{workspace.isMain ? 'Main' : workspace.name}</strong><small>{workspace.isMain ? project.path : workspace.branch || workspace.path}</small></span>
                <span className="workspace-tree-count">{sessions.filter(session => session.directory === workspace.path).length || ''}</span>
              </button>
            </li>
          ))}</ul>
        </section>
      ))}
      {!projects.length && !connection.message && <div className="list-empty">No projects yet.<small>Open Projects to register a folder or repository.</small></div>}
      <section className="unassigned-tree">
        <div className="project-tree-heading"><Icon name="terminal" /><strong>Unassigned</strong><span>{snapshot ? unassigned.length : '—'}</span></div>
        {!snapshot && <div className="session-state"><span className="loading-spinner small" />Loading sessions…</div>}
        {snapshot && unassigned.length === 0 && <p className="unassigned-empty">Sessions outside registered workspaces will appear here.</p>}
        <ul>{unassigned.map(session => (
          <li key={session.id}>
            <div className="unassigned-session">
              <button className="workspace-tree-button" aria-current={session.id === sessionId ? 'true' : undefined} onClick={() => onSelectSession(session)}>
                <span className={`session-status ${session.status === 'running' ? 'running' : ''}`} />
                <span><strong>{session.title || 'Untitled session'}</strong><small>{session.directory}</small></span>
              </button>
              <button className="unassigned-register" title="Register this session's folder as a project" onClick={() => void onRegisterProject(session.directory)}>＋</button>
            </div>
          </li>
        ))}</ul>
      </section>
    </nav>
  );
}

function WorkspaceWindows({ connection, sessions, workspacePath, layout, setLayout, selectedSessionId, onOpenSession, terminalCwd, onClearTerminal }) {
  const missingWorkspace = !workspacePath;

  function updateLayout(update) {
    setLayout(current => current ? update(current) : current);
  }
  function openSession(paneId, session) {
    const id = `session:${session.id}`;
    updateLayout(current => {
      const currentPane = current.panes.find(pane => pane.windowIds.includes(id));
      const existingWindow = current.windows.find(window => window.id === id);
      const window = existingWindow ?? { id, kind: 'session', sessionId: session.id, shellId: null, title: session.title };
      return {
        ...current,
        closedSessionIds: (current.closedSessionIds ?? []).filter(closedId => closedId !== session.id),
        windows: existingWindow ? current.windows : [...current.windows, window],
        panes: current.panes.map(pane => {
          const windowIds = pane.windowIds.filter(windowId => windowId !== id);
          if (pane.id === paneId) return { ...pane, windowIds: [...windowIds, id], activeWindowId: id };
          if (pane.id === currentPane?.id) return { ...pane, windowIds, activeWindowId: pane.activeWindowId === id ? windowIds.at(-1) ?? null : pane.activeWindowId };
          return pane;
        }),
      };
    });
    onOpenSession(session.id);
  }
  function openTerminal(paneId) {
    const id = `terminal:${globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`}`;
    updateLayout(current => ({
      ...current,
      windows: [...current.windows, { id, kind: 'terminal', sessionId: null, shellId: null, title: 'Terminal' }],
      panes: current.panes.map(pane => pane.id === paneId
        ? { ...pane, windowIds: [...pane.windowIds, id], activeWindowId: id }
        : pane),
    }));
  }
  function closeWindow(id) {
    updateLayout(current => ({
      ...current,
      windows: current.windows.filter(window => window.id !== id),
      closedSessionIds: current.windows.find(window => window.id === id)?.kind === 'session'
        ? [...new Set([...(current.closedSessionIds ?? []), current.windows.find(window => window.id === id).sessionId])]
        : current.closedSessionIds ?? [],
      panes: current.panes.map(pane => {
        const windowIds = pane.windowIds.filter(windowId => windowId !== id);
        return { ...pane, windowIds, activeWindowId: pane.activeWindowId === id ? windowIds.at(-1) ?? null : pane.activeWindowId };
      }),
    }));
  }
  function split(direction) {
    updateLayout(current => current.panes.length > 1 ? current : ({
      ...current,
      splitDirection: direction,
      splitRatio: 0.5,
      panes: [...current.panes, { id: 'pane-2', windowIds: [], activeWindowId: null }],
    }));
  }
  function unsplit() {
    updateLayout(current => {
      if (current.panes.length < 2) return current;
      const [first, ...rest] = current.panes;
      const windowIds = [...first.windowIds, ...rest.flatMap(pane => pane.windowIds)];
      const activeWindowId = rest.find(pane => pane.activeWindowId)?.activeWindowId ?? first.activeWindowId;
      return { ...current, panes: [{ ...first, windowIds, activeWindowId }], splitDirection: null };
    });
  }

  useEffect(() => {
    if (!layout || !workspacePath || terminalCwd !== workspacePath) return;
    openTerminal(layout.panes[0]?.id ?? 'pane-1');
    onClearTerminal(null);
  }, [layout, onClearTerminal, terminalCwd, workspacePath]);

  if (missingWorkspace) {
    return <div className="conversation-workspace">
      {selectedSessionId
        ? <AgentWindow session={sessions.find(item => item.id === selectedSessionId)} sessionId={selectedSessionId} error={connection.message} />
        : <div className="workspace-empty"><div className="conversation-symbol"><Icon name="folder" /></div><h2>Choose a workspace</h2><p>Select a project workspace in the sidebar, or choose an unassigned session to open its conversation.</p></div>}
    </div>;
  }
  if (!layout) return <div className="workspace-loading"><span className="loading-spinner" />Restoring workspace…</div>;

  const workspaceSessions = sessions.filter(session => session.directory === workspacePath);
  const windowById = new Map(layout.windows.map(window => [window.id, window]));
  const splitStyle = layout.splitDirection === 'horizontal'
    ? { gridTemplateColumns: `${layout.splitRatio * 100}% minmax(0, 1fr)` }
    : layout.splitDirection === 'vertical'
      ? { gridTemplateRows: `${layout.splitRatio * 100}% minmax(0, 1fr)` }
      : undefined;
  return <section className="workspace-windows">
    <header className="workspace-window-heading">
      <div><span className="section-kicker">WORKSPACE</span><h2>{workspacePath.split('/').filter(Boolean).at(-1) || workspacePath}</h2><code>{workspacePath}</code></div>
      <div className="workspace-layout-actions">
        {layout.panes.length < 2
          ? <><button className="outline-button" onClick={() => split('horizontal')}>Split right</button><button className="outline-button" onClick={() => split('vertical')}>Split down</button></>
          : <button className="outline-button" onClick={unsplit}>Close split</button>}
        {layout.panes.length === 2 && <input aria-label="Resize split panes" className="split-ratio" type="range" min="25" max="75" value={Math.round(layout.splitRatio * 100)} onChange={event => updateLayout(current => ({ ...current, splitRatio: Number(event.target.value) / 100 }))} />}
      </div>
    </header>
    <div className={`workspace-pane-grid ${layout.splitDirection ? `split-${layout.splitDirection}` : ''}`} style={splitStyle}>
      {layout.panes.map(pane => {
        const windows = pane.windowIds.map(id => windowById.get(id)).filter(Boolean);
        const activeWindow = windowById.get(pane.activeWindowId);
        return <section className="workspace-pane" key={pane.id} aria-label="Workspace pane">
          <div className="workspace-pane-tabs">
            {windows.map(window => {
              const session = sessions.find(item => item.id === window.sessionId);
              const title = window.kind === 'terminal' ? window.title || 'Terminal' : session?.title || window.title || 'OpenCode';
              return <div className={`workspace-tab-wrap ${activeWindow?.id === window.id ? 'active' : ''}`} key={window.id}>
                <button className="workspace-tab" onClick={() => updateLayout(current => ({ ...current, panes: current.panes.map(item => item.id === pane.id ? { ...item, activeWindowId: window.id } : item) }))} title={title}>
                  <Icon name={window.kind === 'terminal' ? 'terminal' : 'grid'} />{title}
                </button>
                <button className="workspace-tab-close" aria-label={`Close ${title}`} onClick={() => closeWindow(window.id)}>×</button>
              </div>;
            })}
            <label className="workspace-add-session"><span className="sr-only">Open existing session in this pane</span>
              <select value="" onChange={event => { const session = workspaceSessions.find(item => item.id === event.target.value); if (session) openSession(pane.id, session); }} aria-label="Open session in pane">
                <option value="">＋ Session</option>
                {workspaceSessions.map(session => <option value={session.id} key={session.id}>{session.title || 'Untitled session'}</option>)}
              </select>
            </label>
            <button className="workspace-add-terminal" onClick={() => openTerminal(pane.id)} title="Open terminal">＋ Terminal</button>
          </div>
          <div className="workspace-window-content">
            {!activeWindow && <div className="workspace-empty-pane"><Icon name="plus" /><strong>Empty pane</strong><span>Open a session or terminal in this workspace.</span></div>}
            {activeWindow?.kind === 'session' && <AgentWindow session={sessions.find(item => item.id === activeWindow.sessionId)} sessionId={activeWindow.sessionId} />}
            {activeWindow?.kind === 'terminal' && <React.Suspense fallback={<div className="terminal-loading" role="status">Loading terminal…</div>}>
              <TerminalPanel cwd={workspacePath} shellId={activeWindow.shellId} onShellId={shellId => updateLayout(current => ({
                ...current,
                windows: current.windows.map(window => window.id === activeWindow.id ? { ...window, shellId } : window),
              }))} onClose={() => closeWindow(activeWindow.id)} />
            </React.Suspense>}
          </div>
        </section>;
      })}
    </div>
  </section>;
}

function AgentWindow({ session, sessionId, error }) {
  const [detail, setDetail] = useState(null);
  const [detailError, setDetailError] = useState('');
  useEffect(() => {
    let active = true;
    let socket;
    let retry;
    let attempt = 0;
    if (!sessionId) return () => { active = false; };
    function connect() {
      const url = new URL(`${api}/sessions`, location.href);
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      url.searchParams.set('session', sessionId);
      socket = new WebSocket(url, 'devkit.remote.v1');
      socket.onmessage = ({ data }) => {
        if (!active) return;
        try {
          const frame = JSON.parse(data);
          if (frame.type === 'snapshot') {
            setDetail(frame.snapshot?.selected ?? null);
            setDetailError(frame.snapshot?.selectionUnavailable ? 'This session is unavailable.' : '');
          } else {
            setDetail(null);
            setDetailError(frame.message || 'Session data unavailable.');
          }
          attempt = 0;
        } catch { setDetailError('Received an unreadable response from the session service.'); }
      };
      socket.onclose = () => {
        if (active) retry = setTimeout(connect, Math.min(500 * 2 ** attempt++, 8_000));
      };
      socket.onerror = () => { if (active) setDetailError('Session connection interrupted. Reconnecting…'); };
    }
    setDetail(null);
    connect();
    return () => { active = false; clearTimeout(retry); socket?.close(); };
  }, [sessionId]);
  const activeSession = detail?.session ?? session;
  if (!detail) return <div className="conversation-placeholder"><div className="conversation-symbol"><Icon name="terminal" /></div><h3>{detailError || error || 'Loading session…'}</h3><p>{activeSession?.title || 'Waiting for OpenCode session data.'}</p></div>;
  return <div className="agent-window">
    <header className="conversation-head"><div className="conversation-title"><span className="terminal-badge"><Icon name="terminal" /></span><div><h3>{detail.session.title}</h3><p>{detail.session.directory}</p></div></div><span className={`run-pill ${detail.session.status === 'running' ? 'is-running' : ''}`}><i />{detail.session.status}</span></header>
    <div className="conversation-body">{detail.requests?.map(request => <RequestAction key={request.id} request={request} sessionId={detail.session.id} />)}{detail.messages.filter(message => message.text).map(message => <article className={`message ${message.role === 'user' ? 'from-user' : ''}`} key={message.id}><div className="message-avatar">{message.role === 'user' ? 'Y' : 'O'}</div><div><h3>{message.role === 'user' ? 'You' : 'OpenCode'}</h3><p>{message.text}</p></div></article>)}</div>
    <SessionComposer session={detail.session} />
  </div>;
}

function RequestAction({ request, sessionId }) {
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  const [answer, setAnswer] = useState({});
  const fields = Array.isArray(request.fields) ? request.fields : [];
  const isQuestion = String(request.kind).toLowerCase().includes('question') || Array.isArray(request.fields);
  async function sendReply(reply, message) {
    setPending(reply); setError('');
    const url = isQuestion
      ? `${api}/sessions/${encodeURIComponent(sessionId)}/question/${encodeURIComponent(request.id)}/reply`
      : `${api}/sessions/${encodeURIComponent(sessionId)}/permission/${encodeURIComponent(request.id)}/reply`;
    const body = isQuestion ? { answer } : { reply, ...(message ? { message } : {}) };
    try {
      const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!response.ok) {
        let detail = '';
        try { const result = await response.json(); detail = result.message || result.error || ''; } catch {}
        throw new Error(detail || `Request failed (${response.status}).`);
      }
    } catch (failure) { setError(failure.message || 'Could not send this response.'); }
    finally { setPending(''); }
  }
  function setField(key, value) { setAnswer(current => ({ ...current, [key]: value })); }
  const missingRequired = fields.some(field => field.required && (answer[field.key] === undefined || answer[field.key] === null || answer[field.key] === '' || Array.isArray(answer[field.key]) && answer[field.key].length === 0));
  const unsupportedField = fields.some(field => field.hidden || field.when || field.condition || field.dependsOn || field.visibleWhen);
  return <section className="action-request"><div className="action-request-title"><span className="request-mark">!</span><div><span className="action-kind">{isQuestion ? 'QUESTION' : 'PERMISSION REQUEST'}</span><h3>{request.title || request.kind}</h3></div></div>{request.resources?.map((resource, index) => <p className="request-resource" key={index}>{resource}</p>)}{isQuestion ? <div className="question-inputs">{unsupportedField ? <p className="question-help" role="status">This form contains conditional or hidden fields that this client cannot safely answer yet.</p> : fields.length ? fields.map((field, index) => <QuestionField key={field.key || index} field={field} value={answer[field.key]} disabled={Boolean(pending)} onChange={value => setField(field.key, value)} />) : <p className="question-help">This question has no answer fields.</p>}{fields.length > 0 && !unsupportedField && <button className="request-submit" disabled={Boolean(pending) || missingRequired} onClick={() => sendReply('answer')}>{pending ? 'Sending…' : 'Send answer'}</button>}</div> : <div className="permission-actions"><button disabled={Boolean(pending)} onClick={() => sendReply('once')}>{pending === 'once' ? 'Sending…' : 'Allow once'}</button><button disabled={Boolean(pending)} onClick={() => sendReply('always')}>{pending === 'always' ? 'Sending…' : 'Always allow'}</button><button className="reject-button" disabled={Boolean(pending)} onClick={() => sendReply('reject')}>{pending === 'reject' ? 'Sending…' : 'Reject'}</button></div>}{error && <p className="action-error" role="alert">{error}</p>}</section>;
}

function QuestionField({ field, value, disabled, onChange }) {
  const [customSelected, setCustomSelected] = useState(false);
  const [customText, setCustomText] = useState('');
  const options = Array.isArray(field.options) ? field.options : [];
  const type = String(field.type || 'text').toLowerCase();
  const multi = field.multiple || type.includes('multi');
  const choice = options.length > 0;
  const customValues = Array.isArray(value) ? value.filter(item => !options.some(option => option.value === item)) : [];
  const isCustomValue = customSelected || (multi ? customValues.length > 0 : value !== undefined && value !== '' && !options.some(option => option.value === value));
  function toggleOption(optionValue) {
    if (!multi) { setCustomSelected(false); onChange(optionValue); return; }
    const current = Array.isArray(value) ? value : [];
    onChange(current.includes(optionValue) ? current.filter(item => item !== optionValue) : [...current, optionValue]);
  }
  function chooseCustom() {
    setCustomSelected(true);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(customText ? [customText] : [])]);
    else onChange(customText);
  }
  function updateCustom(text) {
    setCustomText(text);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(text ? [text] : [])]);
    else onChange(text);
  }
  const textType = type === 'number' || type === 'integer' ? 'number' : type === 'external' ? 'url' : 'text';
  return <fieldset className="question-field" disabled={disabled}><legend>{field.title || field.key}{field.required && <span className="required-mark"> *</span>}</legend>{field.description && <p>{field.description}</p>}{type === 'boolean' ? <label className="boolean-field"><input type="checkbox" checked={Boolean(value)} onChange={event => onChange(event.target.checked)} />{field.title || 'Yes'}</label> : choice ? <div className="choice-options">{options.map(option => <label className="choice-option" key={option.value}><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={multi ? Array.isArray(value) && value.includes(option.value) : value === option.value} onChange={() => toggleOption(option.value)} /><span><strong>{option.label}</strong>{option.description && <small>{option.description}</small>}</span></label>)}{field.custom && <label className="choice-option"><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={isCustomValue} onChange={() => { if (multi && isCustomValue) { setCustomSelected(false); setCustomText(''); onChange((Array.isArray(value) ? value : []).filter(item => options.some(option => option.value === item))); } else chooseCustom(); }} /><span><strong>Other</strong><small>Enter a custom answer</small></span></label>}</div> : <input className="question-text-input" type={textType} inputMode={type === 'integer' ? 'numeric' : type === 'number' ? 'decimal' : undefined} step={type === 'integer' ? '1' : type === 'number' ? 'any' : undefined} value={value ?? ''} required={Boolean(field.required)} onChange={event => onChange(type === 'integer' || type === 'number' ? (event.target.value === '' ? '' : Number(event.target.value)) : event.target.value)} placeholder={field.custom ? 'Enter a custom answer' : 'Your answer'} />}{choice && field.custom && isCustomValue && <input className="question-text-input custom-answer-input" type="text" value={customText} onChange={event => updateCustom(event.target.value)} placeholder="Write your answer" />}</fieldset>;
}

function SessionComposer({ session }) {
  const [text, setText] = useState('');
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  async function sendPrompt(event) {
    event.preventDefault();
    const prompt = text.trim(); if (!prompt || pending) return;
    setPending('prompt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/prompt`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: prompt }) });
      if (!response.ok) throw new Error(`Could not send prompt (${response.status}).`);
      setText('');
    } catch (failure) { setError(failure.message || 'Could not send prompt.'); }
    finally { setPending(''); }
  }
  async function interrupt() {
    setPending('interrupt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/interrupt`, { method: 'POST' });
      if (!response.ok) throw new Error(`Could not interrupt session (${response.status}).`);
    } catch (failure) { setError(failure.message || 'Could not interrupt session.'); }
    finally { setPending(''); }
  }
  const running = String(session.status).toLowerCase() === 'running';
  return <div className="composer-wrap"><form className="composer" onSubmit={sendPrompt}><label className="sr-only" htmlFor={`prompt-${session.id}`}>Send a prompt to this session</label><textarea id={`prompt-${session.id}`} value={text} onChange={event => setText(event.target.value)} placeholder="Send a prompt to this session…" rows="2" disabled={Boolean(pending)} onKeyDown={event => { if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); event.currentTarget.form.requestSubmit(); } }} /><div className="composer-actions"><span>Enter to send <kbd>shift ↵</kbd> for a new line</span><div>{running && <button className="interrupt-button" type="button" onClick={interrupt} disabled={Boolean(pending)}>{pending === 'interrupt' ? 'Interrupting…' : 'Interrupt'}</button>}<button className="send-button" type="submit" disabled={!text.trim() || Boolean(pending)}>{pending === 'prompt' ? 'Sending…' : 'Send'} <Icon name="arrow" /></button></div></div></form>{error && <p className="action-error composer-error" role="alert">{error}</p>}</div>;
}

function DirectoryCard({ directory, registered, onOpen, onRegister }) {
  return <article className="project-card directory-card"><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag">{registered ? 'PROJECT' : 'FOLDER'}</span></div><h3>{directory.name}</h3><p>{directory.path}</p><div className="project-meta"><button onClick={onOpen}>Browse <Icon name="arrow" /></button>{!registered && <button className="project-open" onClick={onRegister}>Add project</button>}</div></article>;
}

function ProjectCard({ project, selected, onOpen, onRegister, onSelect, onTerminal }) {
  return <article className={`project-card ${selected ? 'selected-project' : ''}`}><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag git-tag">{selected ? 'PROJECT' : 'GIT REPOSITORY'}</span></div><h3>{project.name}</h3><p>{project.path}</p><div className="project-meta"><button onClick={onOpen}>Browse <Icon name="arrow" /></button>{selected ? <button className="project-open" onClick={onSelect}>Workspaces <Icon name="branch" /></button> : <button className="project-open" onClick={onRegister}>Add project</button>}</div>{selected && <button className="card-terminal-button" onClick={onTerminal}><Icon name="terminal" /> Open terminal</button>}</article>;
}

function WorktreeSection({ project, onOpenTerminal, onWorkspaceCreated }) {
  const [worktrees, setWorktrees] = useState({ items: null, error: '', loading: false });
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
      if (active) setWorktrees({ items: data, error: '', loading: false });
    }).catch(failure => { if (active) setWorktrees({ items: null, error: failure.message || 'Could not load worktrees.', loading: false }); });
    return () => { active = false; };
  }, [project?.path]);
  async function createWorktree(event) {
    event.preventDefault();
    if (!project || pending || !name.trim() || !branch.trim()) return;
    setPending(true); setError('');
    try {
      const response = await fetch(`${api}/worktrees`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ projectPath: project.path, name: name.trim(), branch: branch.trim(), createBranch, ...(parentPath.trim() ? { parentPath: parentPath.trim() } : {}) }) });
      if (!response.ok) throw new Error(`Could not create worktree (${response.status}).`);
      const created = await response.json();
      setName(''); setBranch(''); setShowForm(false);
      const url = new URL(`${api}/worktrees`, location.href); url.searchParams.set('projectPath', project.path);
      const refreshed = await fetch(url); if (!refreshed.ok) throw new Error(`Worktree created, but the list could not be refreshed (${refreshed.status}).`);
      const data = await refreshed.json(); if (!Array.isArray(data)) throw new Error('Worktree created, but the list response was unexpected.');
      setWorktrees({ items: data, error: '', loading: false });
      onWorkspaceCreated?.(created.path);
    } catch (failure) { setError(failure.message || 'Could not create worktree.'); }
    finally { setPending(false); }
  }
  return <section className="section-block" id="worktrees"><div className="section-heading"><div><span className="section-kicker">CHECKOUTS</span><h2>Worktrees <span className="muted-count">{worktrees.items?.length ?? (project ? '—' : '0')}</span></h2></div>{project && <button className="outline-button" onClick={() => { setShowForm(value => !value); setError(''); }}><Icon name="plus" /> New worktree</button>}</div>
    {!project ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Choose a Git repository first</h3><p>Select a repository above to load its worktrees.</p></div></div>
      : <>{showForm && <form className="inline-create worktree-form" onSubmit={createWorktree}><label>Worktree name<input value={name} onChange={event => setName(event.target.value)} required placeholder="feature-search" disabled={pending} /></label><label>Branch<input value={branch} onChange={event => setBranch(event.target.value)} required placeholder="feature/search" disabled={pending} /></label><label className="checkbox-label"><input type="checkbox" checked={createBranch} onChange={event => setCreateBranch(event.target.checked)} disabled={pending} /> Create a new branch</label><label>Parent directory <span className="optional">(optional)</span><input value={parentPath} onChange={event => setParentPath(event.target.value)} placeholder="Defaults to host behavior" disabled={pending} /></label><button className="primary-button" disabled={pending || !name.trim() || !branch.trim()}>{pending ? 'Creating…' : 'Create worktree'}</button>{error && <p className="action-error" role="alert">{error}</p>}</form>}
        {worktrees.loading ? <div className="compact-empty"><span className="loading-spinner small" />Loading worktrees…</div> : worktrees.error ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Worktrees could not be loaded</h3><p>{worktrees.error}</p></div></div> : worktrees.items?.length ? <div className="worktree-list">{worktrees.items.map(item => <article className="worktree-item" key={item.path}><span className="mini-icon"><Icon name="branch" /></span><div><strong>{item.branch || 'Detached worktree'}</strong><code>{item.path}</code></div><button onClick={() => onOpenTerminal(item.path)}><Icon name="terminal" /> Open terminal</button></article>)}</div> : <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>No worktrees found</h3><p>Create a worktree for {project.name} when you’re ready.</p></div></div>}</>}
  </section>;
}

createRoot(document.getElementById('root')).render(<App />);
