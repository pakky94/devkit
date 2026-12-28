import React, { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { api, clientApi, clientMode, selectedHostId } from './api';
import { Icon } from './components/Icon';
import { ProjectWorkspaceNav } from './ProjectWorkspaceNav';
import { WorkspaceWindows } from './WorkspaceWindows';
import type { FileBrowserHandle } from './WorkspaceFileBrowser';
import { DirectoryCard, ProjectCard, WorktreeSection } from './ProjectCards';
import type { ConnectionState, ProjectEntry, ProjectTreeItem, SessionEntry, WorkspaceLayout } from './types';
import { errorMessage } from './api';
import { PairClientDialog } from './PairClientDialog';
import { ClientHostsPage } from './ClientHostsPage';
import { removeImplicitSessionWindows } from './workspaceLayout';

type View = 'projects' | 'worktrees' | 'sessions';

export function App() {
  if (clientMode && !selectedHostId) return <ClientHostsPage />;
  return <RemoteWorkspaceApp clientMode={clientMode} selectedHostId={selectedHostId} />;
}

function RemoteWorkspaceApp({ clientMode, selectedHostId }: { clientMode: boolean; selectedHostId: string | null }) {
  const [activeView, setActiveView] = useState<View>('sessions');
  const fileBrowser = useRef<FileBrowserHandle>(null);
  const [sidebarSessionsHost, setSidebarSessionsHost] = useState<HTMLDivElement | null>(null);
  const [showPairClient, setShowPairClient] = useState(false);
  const [selectedHostName, setSelectedHostName] = useState('Remote host');
  const [selectedHostStatus, setSelectedHostStatus] = useState<'checking' | 'online' | 'offline'>('checking');

  function selectView(view: View) {
    if (view === 'sessions' || !fileBrowser.current) setActiveView(view);
    else fileBrowser.current.navigate(() => setActiveView(view));
  }

  useEffect(() => {
    if (!clientMode || !selectedHostId) return;
    fetch(`${clientApi}/hosts`).then(async response => {
      if (!response.ok) throw new Error('Host list is unavailable.');
      const hosts = await response.json() as Array<{ id: string; name: string; connected: boolean }>;
      const host = hosts.find(item => item.id === selectedHostId);
      setSelectedHostName(host?.name ?? 'Unknown host');
      setSelectedHostStatus(host?.connected ? 'online' : 'offline');
    }).catch(() => { setSelectedHostName('Remote host'); setSelectedHostStatus('offline'); });
  }, [clientMode, selectedHostId]);

  return (
    <div className="app-shell">
      <aside className="sidebar" aria-label="Workspace navigation">
        <a className="brand" href="#" aria-label="Devkit Remote home"><span className="brand-mark">d<span>.</span></span><span className="brand-name">devkit<span>remote</span></span></a>
        {clientMode
          ? <button className="host-card host-card-button" onClick={() => window.location.assign('/?client=1')} aria-label="Manage remote hosts">
              <span className={`host-dot ${selectedHostStatus}`} /><span className="host-card-copy"><strong>{selectedHostName}</strong><small>{selectedHostStatus === 'checking' ? 'Checking host…' : `${selectedHostStatus === 'online' ? 'Online' : 'Offline'} · Manage`}</small></span><span className="host-menu" aria-hidden="true">···</span>
            </button>
          : <button className="host-card host-card-button" onClick={() => setShowPairClient(true)} aria-label="Pair a remote client">
              <span className="host-dot" /><span className="host-card-copy"><strong>Local host</strong><small>Loopback only</small></span><span className="host-menu" aria-hidden="true">···</span>
            </button>}
        <nav className="primary-nav" aria-label="Main">
          {!clientMode && <button className={`nav-item ${activeView === 'projects' ? 'active' : ''}`} aria-current={activeView === 'projects' ? 'page' : undefined} onClick={() => selectView('projects')}><Icon name="folder" />Projects</button>}
          {!clientMode && <button className={`nav-item ${activeView === 'worktrees' ? 'active' : ''}`} aria-current={activeView === 'worktrees' ? 'page' : undefined} onClick={() => selectView('worktrees')}><Icon name="branch" />Worktrees</button>}
          <button className={`nav-item ${activeView === 'sessions' ? 'active' : ''}`} aria-current={activeView === 'sessions' ? 'page' : undefined} onClick={() => setActiveView('sessions')}><Icon name="terminal" />Sessions</button>
        </nav>
        <div className="sidebar-sessions" ref={setSidebarSessionsHost} />
        <div className="sidebar-bottom"><div className="secure-note"><span className="secure-icon">✳</span><p><strong>{clientMode ? 'Remote host.' : 'Local-only access.'}</strong><br />{clientMode ? 'Managed by your local client agent.' : 'Pair a client when ready.'}</p>{!clientMode && <button className="secure-note-action" onClick={() => setShowPairClient(true)}>Pair client</button>}</div><div className="profile"><div className="avatar">D</div><div className="profile-copy"><strong>Developer</strong><small>{clientMode ? 'Remote workspace' : 'Personal workspace'}</small></div></div></div>
      </aside>
      <main className={`main-content ${activeView === 'sessions' ? 'conversation-main' : ''}`} id="overview">
        {activeView !== 'sessions' && <header className="topbar"><div className="breadcrumb"><span>Workspace</span><span className="crumb-slash">/</span><strong>{activeView === 'worktrees' ? 'Worktrees' : 'Projects'}</strong></div><div className="top-actions"><span className="secure-label"><span />Local-only host</span></div></header>}
        <div className={`page-wrap ${activeView === 'sessions' ? 'conversation-page' : ''}`}>
          {activeView !== 'sessions' && <div className="welcome-row"><div><p className="eyebrow">YOUR DEVELOPMENT SPACE</p><h1>{activeView === 'worktrees' ? 'Worktrees' : 'Projects'}<span>.</span></h1><p className="subhead">Manage your project directories and checkouts on this host.</p></div><span className="date-chip">REMOTE WORKSPACE</span></div>}
          <Workspace activeView={activeView} setActiveView={setActiveView} sidebarSessionsHost={sidebarSessionsHost} fileBrowser={fileBrowser} />
          {activeView !== 'sessions' && <footer className="page-footer"><span>DEVKIT REMOTE <i>·</i> BUILT FOR YOUR WORKFLOW</span><span>Private by design <b>✳</b></span></footer>}
        </div>
      </main>
      {showPairClient && <PairClientDialog onClose={() => setShowPairClient(false)} />}
    </div>
  );
}

function selectedFromUrl() { return new URLSearchParams(location.search).get('session'); }
function workspaceFromUrl() { return new URLSearchParams(location.search).get('workspace'); }

function Workspace({ activeView, setActiveView, sidebarSessionsHost, fileBrowser }: {
  activeView: View; setActiveView: (view: View) => void; sidebarSessionsHost: HTMLDivElement | null;
  fileBrowser: React.RefObject<FileBrowserHandle | null>;
}) {
  const [sessionId, setSessionId] = useState<string | null>(selectedFromUrl());
  const [workspacePath, setWorkspacePath] = useState<string | null>(workspaceFromUrl());
  const [connection, setConnection] = useState<ConnectionState>({ snapshot: null, message: 'Connecting to sessions…' });
  const [projects, setProjects] = useState<{ items: ProjectEntry[] | null; message: string }>({ items: null, message: 'Checking project availability…' });
  const [registeredProjects, setRegisteredProjects] = useState<{ items: ProjectTreeItem[] | null; message: string }>({ items: null, message: 'Loading projects…' });
  const [layout, setLayout] = useState<WorkspaceLayout | null>(null);
  const [loadedLayoutPath, setLoadedLayoutPath] = useState<string | null>(null);
  const [layoutError, setLayoutError] = useState('');
  const [currentPath, setCurrentPath] = useState<string | null>(null);
  const [listingVersion, setListingVersion] = useState(0);
  const [rootError, setRootError] = useState('');
  const [selectedProject, setSelectedProject] = useState<ProjectEntry | null>(null);
  const [showDirectoryForm, setShowDirectoryForm] = useState(false);
  const [directoryName, setDirectoryName] = useState('');
  const [directoryPending, setDirectoryPending] = useState(false);
  const [directoryError, setDirectoryError] = useState('');
  const [terminalCwd, setTerminalCwd] = useState<string | null>(null);
  async function refreshRegisteredProjects() {
    try {
      const response = await fetch(`${api}/registered-projects`);
      if (!response.ok) throw new Error(`Registered projects endpoint returned ${response.status}.`);
      const items = await response.json();
      if (!Array.isArray(items)) throw new Error('Registered projects endpoint returned an unexpected response.');
      setRegisteredProjects({ items, message: '' });
    } catch (error) {
      setRegisteredProjects({ items: null, message: errorMessage(error, 'Could not load registered projects.') });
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
      const saved = removeImplicitSessionWindows(await response.json() as WorkspaceLayout);
      if (active) { setLayout(saved); setLoadedLayoutPath(workspacePath); }
    }).catch(error => {
      if (active) { setLayout(null); setLayoutError(errorMessage(error, 'Could not load this workspace layout.')); setLoadedLayoutPath(workspacePath); }
    });
    return () => { active = false; };
  }, [workspacePath]);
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
    }).catch(failure => { if (active) setRootError(errorMessage(failure, 'Could not load a safe browse location.')); });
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
    }).catch(error => { if (active) setProjects({ items: null, message: errorMessage(error, 'Projects are unavailable.') }); });
    return () => { active = false; };
  }, [currentPath, listingVersion]);
  async function createDirectory(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const name = directoryName.trim();
    if (!name || !currentPath || directoryPending) return;
    setDirectoryPending(true); setDirectoryError('');
    try {
      const response = await fetch(`${api}/projects`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ parentPath: currentPath, name }) });
      if (!response.ok) throw new Error(`Could not create directory (${response.status}).`);
      setDirectoryName(''); setShowDirectoryForm(false);
      setListingVersion(value => value + 1);
    } catch (failure) { setDirectoryError(errorMessage(failure, 'Could not create directory.')); }
    finally { setDirectoryPending(false); }
  }
  useEffect(() => {
    function restoreSelection() {
      const path = workspaceFromUrl();
      const id = selectedFromUrl();
      const apply = () => { setSessionId(id); setWorkspacePath(path); };
      if (path === workspacePath || !fileBrowser.current) apply();
      else fileBrowser.current.navigate(apply, () => {
        const url = new URL(location.href);
        if (workspacePath) url.searchParams.set('workspace', workspacePath);
        else url.searchParams.delete('workspace');
        if (sessionId) url.searchParams.set('session', sessionId);
        else url.searchParams.delete('session');
        history.replaceState(null, '', url);
      });
    }
    window.addEventListener('popstate', restoreSelection);
    return () => window.removeEventListener('popstate', restoreSelection);
  }, [fileBrowser, sessionId, workspacePath]);
  useEffect(() => {
    let active = true; let currentSocket: WebSocket | undefined; let retry: ReturnType<typeof setTimeout> | undefined; let attempt = 0;
    function connect() {
      const url = new URL(`${api}/sessions`, location.href); url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      const socket = new WebSocket(url, 'devkit.remote.v1'); currentSocket = socket;
      socket.onmessage = ({ data }) => {
        if (!active || socket !== currentSocket) return;
        try {
          const frame = JSON.parse(data) as { type: string; snapshot?: ConnectionState['snapshot']; message?: string }; attempt = 0;
          setConnection(frame.type === 'snapshot' ? { snapshot: frame.snapshot ?? null, message: '' } : { snapshot: null, message: frame.message || 'Session data unavailable.' });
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
  function writeSelection(nextWorkspacePath: string | null, nextSessionId: string | null = null, afterSelection?: () => void) {
    if (nextWorkspacePath !== workspacePath && fileBrowser.current) {
      fileBrowser.current.navigate(() => applySelection(nextWorkspacePath, nextSessionId, afterSelection));
    } else applySelection(nextWorkspacePath, nextSessionId, afterSelection);
  }
  function applySelection(nextWorkspacePath: string | null, nextSessionId: string | null, afterSelection?: () => void) {
    const url = new URL(location.href);
    if (nextWorkspacePath) url.searchParams.set('workspace', nextWorkspacePath);
    else url.searchParams.delete('workspace');
    if (nextSessionId) url.searchParams.set('session', nextSessionId);
    else url.searchParams.delete('session');
    history.pushState(null, '', url);
    setWorkspacePath(nextWorkspacePath);
    setSessionId(nextSessionId);
    setActiveView('sessions');
    afterSelection?.();
  }
  function selectWorkspace(path: string) { writeSelection(path); }
  function openTerminalForPath(path: string) { writeSelection(path, null, () => setTerminalCwd(path)); }
  function selectSession(session: SessionEntry) {
    const registeredPaths = (registeredProjects.items ?? []).flatMap(project => project.workspaces.map(workspace => workspace.path));
    const matchingPath = registeredPaths.find(path => path === session.directory) ?? null;
    writeSelection(matchingPath, session.id);
  }
  async function registerProject(path: string): Promise<boolean> {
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
      setRootError(errorMessage(failure, 'Could not register project.'));
      return false;
    }
  }
  async function unregisterProject(path: string) {
    if (!window.confirm(`Remove ${path} from the project list? Files and worktrees will not be deleted.`)) return;
    const activeProject = (registeredProjects.items ?? []).find(project => project.path === path);
    const removeActiveWorkspace = activeProject?.workspaces.some(workspace => workspace.path === workspacePath);
    async function remove() {
      const url = new URL(`${api}/registered-projects`, location.href); url.searchParams.set('path', path);
      const response = await fetch(url, { method: 'DELETE' });
      if (response.ok) {
        await refreshRegisteredProjects();
        if (removeActiveWorkspace) writeSelection(null);
      }
    }
    if (removeActiveWorkspace && fileBrowser.current) fileBrowser.current.navigate(() => void remove());
    else await remove();
  }
  async function createWorkspaceSession(path: string): Promise<SessionEntry> {
    const response = await fetch(`${api}/workspace-sessions`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ workspacePath: path }),
    });
    if (!response.ok) {
      const detail = await response.json().catch(() => ({}));
      throw new Error(detail?.error || detail?.detail || `Could not create session (${response.status}).`);
    }
    const session = await response.json() as SessionEntry;
    if (!session || typeof session.id !== 'string' || !session.id ||
        typeof session.directory !== 'string' || session.directory !== path ||
        typeof session.title !== 'string')
      throw new Error('Session service returned an unexpected response.');
    return session;
  }
  const snapshot = connection.snapshot;
  const registeredPaths = new Set((registeredProjects.items ?? []).map(project => project.path));
  const sessionListProps = {
    snapshot, connection, sessionId, projects: registeredProjects.items ?? [], workspacePath, onSelectWorkspace: selectWorkspace,
    onSelectSession: selectSession, onRegisterProject: registerProject, onUnregisterProject: unregisterProject, readOnly: clientMode,
  };
  return <>
    {sidebarSessionsHost && createPortal(<ProjectWorkspaceNav {...sessionListProps} />, sidebarSessionsHost)}
    <div className={`workspace-content ${activeView === 'sessions' ? 'sessions-view' : 'management-view'}`}>
    {activeView !== 'sessions' && <div className="workspace-tools">
    {activeView === 'projects' && <section className="section-block" id="projects"><div className="section-heading"><div><span className="section-kicker">BROWSE HOST FOLDERS</span><h2>Projects <span className="muted-count">{projects.items?.length ?? '—'}</span></h2></div><button className="outline-button" onClick={() => { setShowDirectoryForm(value => !value); setDirectoryError(''); }} disabled={!currentPath}><Icon name="plus" /> New folder</button></div>
      <p className="section-description">Open folders to browse. New folder creates a directory only; Git repositories are labeled and can be selected to manage worktrees.</p>
      <div className="path-bar"><span className="path-label">CURRENT FOLDER</span><code>{currentPath ?? 'Loading safe location…'}</code>{currentPath && <button onClick={async () => { try { const response = await fetch(`${api}/projects/root`); if (!response.ok) throw new Error(`Root location endpoint returned ${response.status}.`); const root = await response.json() as { path: string }; setCurrentPath(root.path); setSelectedProject(null); setRootError(''); } catch (failure) { setRootError(errorMessage(failure, 'Could not return to the root location.')); } }}>Home</button>}{currentPath && currentPath !== '/' && <button onClick={() => setCurrentPath(currentPath.replace(/\/[^/]+\/?$/, '') || '/')}>Parent folder</button>}{currentPath && !registeredPaths.has(currentPath) && <button onClick={() => void registerProject(currentPath)}>Add current folder</button>}</div>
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
        onOpenSession={id => { setSessionId(id); const url = new URL(location.href); if (workspacePath) url.searchParams.set('workspace', workspacePath); url.searchParams.set('session', id); history.replaceState(null, '', url); }}
        terminalCwd={terminalCwd}
        onClearTerminal={setTerminalCwd}
        onCreateSession={createWorkspaceSession}
        fileBrowser={fileBrowser}
        canReviewChanges={registeredProjects.items?.find(project => project.workspaces.some(workspace => workspace.path === workspacePath))?.isGit !== false}
      />
    </div>}
    </div>
  </>;
}

