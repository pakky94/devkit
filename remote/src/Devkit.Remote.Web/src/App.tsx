import { useEffect, useRef, useState, type CSSProperties, type RefObject } from 'react';
import { createPortal } from 'react-dom';
import { api, clientApi, clientMode, createWorkspaceDraftSession, errorMessage, requireSuccess, selectedHostId } from './api';
import { Icon } from './components/Icon';
import { SidebarResizeHandle, useSidebarWidth } from './components/SidebarResizeHandle';
import { ProjectWorkspaceNav } from './ProjectWorkspaceNav';
import { WorkspaceWindows } from './WorkspaceWindows';
import type { FileEditorHandle } from './WorkspaceFileEditor';
import { ProjectsPage, type ProjectAction } from './ProjectsPage';
import { ProjectDialog } from './ProjectDialog';
import { WorktreeDialog, WorktreeSettingsDialog } from './WorktreeDialog';
import type { ConnectionState, ProjectTreeItem, SessionEntry } from './types';
import { PairClientDialog } from './PairClientDialog';
import { ClientHostsPage } from './ClientHostsPage';
import { useWorkspaceLayout } from './useWorkspaceLayout';

type View = 'projects' | 'sessions';

export function App() {
  if (clientMode && !selectedHostId) return <ClientHostsPage />;
  return <RemoteWorkspaceApp clientMode={clientMode} selectedHostId={selectedHostId} />;
}

function RemoteWorkspaceApp({ clientMode, selectedHostId }: { clientMode: boolean; selectedHostId: string | null }) {
  const [activeView, setActiveView] = useState<View>('sessions');
  const fileBrowser = useRef<FileEditorHandle>(null);
  const [navigationOpen, setNavigationOpen] = useState(true);
  const [navigationWidth, setNavigationWidth] = useSidebarWidth('left');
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
    <div className={`app-shell${navigationOpen ? '' : ' navigation-collapsed'}`}
      style={{ '--navigation-width': `${navigationWidth}px` } as CSSProperties}>
      <aside className="sidebar" aria-label="Workspace navigation" id="workspace-navigation">
        {navigationOpen && <SidebarResizeHandle side="left" label="Resize workspace navigation" controls="workspace-navigation" width={navigationWidth} onResize={setNavigationWidth} />}
        <div className="sidebar-brand-row">
          <a className="brand" href="#" aria-label="Devkit Remote home"><span className="brand-mark">d<span>.</span></span><span className="brand-name">devkit<span>remote</span></span></a>
          <button type="button" className="sidebar-toggle navigation-toggle" aria-expanded={navigationOpen} aria-controls="workspace-navigation"
            aria-label={`${navigationOpen ? 'Collapse' : 'Expand'} workspace navigation`} title={`${navigationOpen ? 'Collapse' : 'Expand'} workspace navigation`}
            onClick={() => setNavigationOpen(open => !open)}><Icon name="sidebar-left" /></button>
        </div>
        {clientMode
          ? <button className="host-card host-card-button" onClick={() => window.location.assign('/?client=1')} aria-label="Manage remote hosts">
              <span className={`host-dot ${selectedHostStatus}`} /><span className="host-card-copy"><strong>{selectedHostName}</strong><small>{selectedHostStatus === 'checking' ? 'Checking host…' : `${selectedHostStatus === 'online' ? 'Online' : 'Offline'} · Manage`}</small></span><span className="host-menu" aria-hidden="true">···</span>
            </button>
          : <button className="host-card host-card-button" onClick={() => setShowPairClient(true)} aria-label="Pair a remote client">
              <span className="host-dot" /><span className="host-card-copy"><strong>Local host</strong><small>Loopback only</small></span><span className="host-menu" aria-hidden="true">···</span>
            </button>}
        <nav className="primary-nav" aria-label="Main">
          <button className={`nav-item ${activeView === 'projects' ? 'active' : ''}`} aria-current={activeView === 'projects' ? 'page' : undefined} onClick={() => selectView('projects')}><Icon name="folder" />Projects</button>
          <button className={`nav-item ${activeView === 'sessions' ? 'active' : ''}`} aria-current={activeView === 'sessions' ? 'page' : undefined} onClick={() => setActiveView('sessions')}><Icon name="terminal" />Sessions</button>
        </nav>
        <div className="sidebar-sessions" ref={setSidebarSessionsHost} />
        <div className="sidebar-bottom"><div className="secure-note"><span className="secure-icon">✳</span><p><strong>{clientMode ? 'Remote host.' : 'Local-only access.'}</strong><br />{clientMode ? 'Managed by your local client agent.' : 'Pair a client when ready.'}</p>{!clientMode && <button className="secure-note-action" onClick={() => setShowPairClient(true)}>Pair client</button>}</div><div className="profile"><div className="avatar">D</div><div className="profile-copy"><strong>Developer</strong><small>{clientMode ? 'Remote workspace' : 'Personal workspace'}</small></div></div></div>
      </aside>
      <main className={`main-content ${activeView === 'sessions' ? 'conversation-main' : ''}`} id="overview">
        {activeView === 'projects' && <header className="topbar"><div className="breadcrumb"><span>Workspace</span><span className="crumb-slash">/</span><strong>Projects</strong></div><div className="top-actions"><span className="secure-label"><span />{clientMode ? selectedHostName : 'Local-only host'}</span></div></header>}
        <div className={`page-wrap ${activeView === 'sessions' ? 'conversation-page' : ''}`}>
          {activeView === 'projects' && <div className="welcome-row"><div><h1>Projects<span>.</span></h1><p className="subhead">Open a workspace or manage projects on this host.</p></div></div>}
           <Workspace activeView={activeView} setActiveView={setActiveView} sidebarSessionsHost={sidebarSessionsHost} fileBrowser={fileBrowser}
             navigationOpen={navigationOpen} toggleNavigation={() => setNavigationOpen(open => !open)} />
          {activeView !== 'sessions' && <footer className="page-footer"><span>DEVKIT REMOTE <i>·</i> BUILT FOR YOUR WORKFLOW</span><span>Private by design <b>✳</b></span></footer>}
        </div>
      </main>
      {showPairClient && <PairClientDialog onClose={() => setShowPairClient(false)} />}
    </div>
  );
}

function selectedFromUrl() { return new URLSearchParams(location.search).get('session'); }
function workspaceFromUrl() { return new URLSearchParams(location.search).get('workspace'); }

function Workspace({ activeView, setActiveView, sidebarSessionsHost, fileBrowser, navigationOpen, toggleNavigation }: {
  activeView: View; setActiveView: (view: View) => void; sidebarSessionsHost: HTMLDivElement | null;
  fileBrowser: RefObject<FileEditorHandle | null>;
  navigationOpen: boolean; toggleNavigation: () => void;
}) {
  const [sessionId, setSessionId] = useState<string | null>(selectedFromUrl());
  const [workspacePath, setWorkspacePath] = useState<string | null>(workspaceFromUrl());
  const [connection, setConnection] = useState<ConnectionState>({ snapshot: null, message: 'Connecting to sessions…' });
  const [registeredProjects, setRegisteredProjects] = useState<{ items: ProjectTreeItem[] | null; message: string }>({ items: null, message: 'Loading projects…' });
  const { layout, layoutError, saveError, setLayout, retryLoad, retrySave, supportsFileTabs } = useWorkspaceLayout(workspacePath);
  const [projectAction, setProjectAction] = useState<ProjectAction | null>(null);
  const [terminalCwd, setTerminalCwd] = useState<string | null>(null);
  const [removingWorktrees, setRemovingWorktrees] = useState(() => new Set<string>());
  const refreshVersion = useRef(0);
  async function refreshRegisteredProjects() {
    const version = ++refreshVersion.current;
    try {
      const response = await fetch(`${api}/registered-projects`);
      if (!response.ok) throw new Error(`Registered projects endpoint returned ${response.status}.`);
      const items = await response.json();
      if (!Array.isArray(items)) throw new Error('Registered projects endpoint returned an unexpected response.');
      if (version === refreshVersion.current) setRegisteredProjects({ items, message: '' });
    } catch (error) {
      if (version === refreshVersion.current)
        setRegisteredProjects(previous => ({ ...previous, message: errorMessage(error, 'Could not load registered projects.') }));
    }
  }
  useEffect(() => { void refreshRegisteredProjects(); }, []);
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
    const select = () => {
      applySelection(nextWorkspacePath, nextSessionId);
      afterSelection?.();
    };
    if (nextWorkspacePath !== workspacePath && fileBrowser.current) {
      fileBrowser.current.navigate(select);
    } else select();
  }
  function applySelection(nextWorkspacePath: string | null, nextSessionId: string | null, view: View = 'sessions') {
    const url = new URL(location.href);
    if (nextWorkspacePath) url.searchParams.set('workspace', nextWorkspacePath);
    else url.searchParams.delete('workspace');
    if (nextSessionId) url.searchParams.set('session', nextSessionId);
    else url.searchParams.delete('session');
    history.pushState(null, '', url);
    setWorkspacePath(nextWorkspacePath);
    setSessionId(nextSessionId);
    setActiveView(view);
  }
  function selectWorkspace(path: string) { writeSelection(path); }
  function selectSession(session: SessionEntry) {
    const registeredPaths = (registeredProjects.items ?? []).flatMap(project => project.workspaces.map(workspace => workspace.path));
    const matchingPath = registeredPaths.find(path => path === session.directory) ?? null;
    writeSelection(matchingPath, session.id);
  }
  async function unregisterProject(path: string): Promise<boolean> {
    const project = registeredProjects.items?.find(project => project.path === path);
    const removeActiveWorkspace = project?.workspaces.some(workspace => workspace.path === workspacePath);
    async function remove() {
      const url = new URL(`${api}/registered-projects`, location.href); url.searchParams.set('path', path);
      const response = await fetch(url, { method: 'DELETE' });
      await requireSuccess(response, 'Could not remove project');
      if (removeActiveWorkspace) applySelection(null, null, activeView);
      void refreshRegisteredProjects();
      return true;
    }
    if (removeActiveWorkspace && fileBrowser.current) {
      const browser = fileBrowser.current;
      return new Promise((resolve, reject) => {
        browser.navigate(() => { void remove().then(resolve, reject); }, () => resolve(false));
      });
    }
    return remove();
  }
  const snapshot = connection.snapshot;
  function closeProjectDialog() { setProjectAction(null); }
  function projectSaved(path?: string) {
    closeProjectDialog();
    void refreshRegisteredProjects();
    if (path) writeSelection(path);
  }
  function removeWorktree(project: ProjectTreeItem, path: string, deleteFolder: boolean) {
    if (removingWorktrees.has(path)) return;
    const action = deleteFolder
      ? 'Remove this linked worktree and permanently delete its folder and files?'
      : 'Remove this linked worktree from Git and keep its folder and files as ordinary files?';
    if (!window.confirm(`${action}\n\n${path}`)) return;
    async function remove() {
      setRemovingWorktrees(current => new Set(current).add(path));
      try {
        const query = new URLSearchParams({ projectPath: project.path, worktreePath: path, deleteFolder: String(deleteFolder) });
        await requireSuccess(await fetch(`${api}/worktrees?${query}`, { method: 'DELETE' }), 'Could not remove worktree');
        await refreshRegisteredProjects();
        if (workspaceFromUrl() === path) {
          const next = project.path;
          const url = new URL(location.href);
          url.searchParams.set('workspace', next);
          url.searchParams.delete('session');
          history.replaceState(null, '', url);
          setWorkspacePath(next);
          setSessionId(null);
        }
      } catch (error) {
        window.alert(errorMessage(error, 'Could not remove worktree.'));
      } finally {
        setRemovingWorktrees(current => {
          const next = new Set(current);
          next.delete(path);
          return next;
        });
      }
    }
    if (workspacePath === path && fileBrowser.current) fileBrowser.current.navigate(() => void remove());
    else void remove();
  }
  const sessionListProps = {
    snapshot, connection, sessionId, projects: registeredProjects.items ?? [], workspacePath, onSelectWorkspace: selectWorkspace,
    onSelectSession: selectSession, onProjectAction: setProjectAction, onRemoveWorktree: removeWorktree, readOnly: clientMode,
  };
  return <>
    {sidebarSessionsHost && createPortal(<ProjectWorkspaceNav {...sessionListProps} />, sidebarSessionsHost)}
    {projectAction?.kind === 'worktree' && <WorktreeDialog project={projectAction.project} onClose={closeProjectDialog} onCreated={projectSaved} />}
    {projectAction?.kind === 'worktree-settings' && <WorktreeSettingsDialog onClose={closeProjectDialog} />}
    {(projectAction?.kind === 'add' || projectAction?.kind === 'edit') && <ProjectDialog action={projectAction}
      onClose={closeProjectDialog} onSaved={projectSaved} onRemove={unregisterProject} />}
    <div className={`workspace-content ${activeView === 'sessions' ? 'sessions-view' : 'management-view'}`}>
      {activeView === 'projects' && <div className="workspace-tools">
      <ProjectsPage projects={registeredProjects.items} message={registeredProjects.message} readOnly={clientMode}
        onAction={setProjectAction} onOpenWorkspace={selectWorkspace}
        onOpenTerminal={path => writeSelection(path, null, () => setTerminalCwd(path))}
        onRemoveWorktree={removeWorktree}
        onReload={refreshRegisteredProjects} />
    </div>}
    {activeView === 'sessions' && <div className="conversation-workspace">
       <div className="mobile-workspace-navigation">
         <button type="button" className="outline-button" aria-expanded={navigationOpen} aria-controls="mobile-workspace-picker" onClick={toggleNavigation}>
           <Icon name="sidebar-left" /> {navigationOpen ? 'Collapse' : 'Expand'} workspace navigation
         </button>
         <div id="mobile-workspace-picker" className="mobile-workspace-picker" hidden={!navigationOpen}><ProjectWorkspaceNav {...sessionListProps} /></div>
       </div>
      {saveError && <p className="action-error" role="alert">{saveError} <button type="button" className="outline-button" onClick={retrySave}>Retry save</button></p>}
      {layoutError && <button type="button" className="outline-button" onClick={retryLoad}>Retry layout</button>}
      <WorkspaceWindows
        connection={connection}
        sessions={snapshot?.sessions ?? []}
        workspacePath={workspacePath}
        layout={layout}
        layoutError={layoutError}
        setLayout={setLayout}
        selectedSessionId={sessionId}
        onOpenSession={id => {
          if (workspaceFromUrl() !== workspacePath) return;
          setSessionId(id);
          const url = new URL(location.href);
          url.searchParams.set('session', id);
          history.replaceState(null, '', url);
        }}
        terminalCwd={terminalCwd}
        onClearTerminal={setTerminalCwd}
        onCreateSession={createWorkspaceDraftSession}
        fileBrowser={fileBrowser}
        supportsFileTabs={supportsFileTabs}
        editorsLocked={workspacePath !== null && removingWorktrees.has(workspacePath)}
        canReviewChanges={registeredProjects.items?.find(project => project.workspaces.some(workspace => workspace.path === workspacePath))?.isGit !== false}
      />
    </div>}
    </div>
  </>;
}

