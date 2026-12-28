import React, { lazy, useEffect } from 'react';
import { Icon } from './components/Icon';
import { api } from './api';
import { WorkspaceFileBrowser } from './WorkspaceFileBrowser';
import { AgentWindow } from './SessionConversation';
import { ResumeSessionDialog } from './ResumeSessionDialog';
import type { ConnectionState, SessionEntry, WorkspaceLayout } from './types';
import {
  closeWorkspaceWindow,
  mergeWorkspacePanes,
  moveWorkspaceWindow,
  openSessionInPane,
  openTerminalInPane,
  resizeWorkspaceSplit,
  setActiveWindow,
  splitWorkspace,
} from './workspaceLayout';

const TerminalPanel = lazy(() => import('./TerminalPanel'));

type Props = {
  connection: ConnectionState;
  sessions: SessionEntry[];
  workspacePath: string | null;
  layout: WorkspaceLayout | null;
  layoutError: string;
  setLayout: React.Dispatch<React.SetStateAction<WorkspaceLayout | null>>;
  selectedSessionId: string | null;
  onOpenSession: (id: string) => void;
  terminalCwd: string | null;
  onClearTerminal: (cwd: string | null) => void;
  onCreateSession: (workspacePath: string) => Promise<SessionEntry>;
  onCancelWorkspaceChange: (workspacePath: string) => void;
};

export function WorkspaceWindows({ connection, sessions, workspacePath, layout, layoutError, setLayout, selectedSessionId, onOpenSession, terminalCwd, onClearTerminal, onCreateSession, onCancelWorkspaceChange }: Props) {
  const [reviewing, setReviewing] = React.useState(false);
  const [browsingFiles, setBrowsingFiles] = React.useState(false);
  const [resumePaneId, setResumePaneId] = React.useState<string | null>(null);
  const [draggingWindowId, setDraggingWindowId] = React.useState<string | null>(null);
  const [dropTargetWindowId, setDropTargetWindowId] = React.useState<string | null>(null);
  const [dropTargetPaneId, setDropTargetPaneId] = React.useState<string | null>(null);
  const [creating, setCreating] = React.useState(false);
  const [createError, setCreateError] = React.useState('');
  function updateLayout(update: (layout: WorkspaceLayout) => WorkspaceLayout) {
    setLayout(current => current ? update(current) : current);
  }
  function openSession(paneId: string, session: SessionEntry) {
    updateLayout(current => openSessionInPane(current, paneId, session));
    onOpenSession(session.id);
  }
  function openTerminal(paneId: string) {
    const id = `terminal:${globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`}`;
    updateLayout(current => openTerminalInPane(current, paneId, id));
  }
  function closeWindow(id: string) {
    updateLayout(current => closeWorkspaceWindow(current, id));
  }
  function split(direction: 'horizontal' | 'vertical') {
    updateLayout(current => splitWorkspace(current, direction));
  }
  function unsplit() {
    updateLayout(mergeWorkspacePanes);
  }
  function resumeSession(session: SessionEntry) {
    if (!resumePaneId) return;
    openSession(resumePaneId, session);
    setResumePaneId(null);
  }
  async function createSession(paneId: string) {
    if (!workspacePath || creating) return;
    setCreating(true);
    setCreateError('');
    try { openSession(paneId, await onCreateSession(workspacePath)); }
    catch (error) { setCreateError(error instanceof Error ? error.message : 'Could not create session.'); }
    finally { setCreating(false); }
  }
  function dropWindow(event: React.DragEvent, paneId: string, beforeWindowId: string | null = null) {
    event.preventDefault();
    event.stopPropagation();
    const windowId = event.dataTransfer.getData('text/plain') || draggingWindowId;
    if (windowId) updateLayout(current => moveWorkspaceWindow(current, windowId, paneId, beforeWindowId));
    setDraggingWindowId(null);
    setDropTargetWindowId(null);
    setDropTargetPaneId(null);
  }

  useEffect(() => {
    if (!layout || !workspacePath || terminalCwd !== workspacePath) return;
    openTerminal(layout.panes[0]?.id ?? 'pane-1');
    onClearTerminal(null);
  }, [layout, onClearTerminal, terminalCwd, workspacePath]);

  if (!workspacePath) {
    return <div className="conversation-workspace">
      {selectedSessionId
        ? <AgentWindow session={sessions.find(item => item.id === selectedSessionId)} sessionId={selectedSessionId} error={connection.message} children={connection.snapshot?.children} childrenUnavailable={connection.snapshot?.childrenUnavailable} />
        : <div className="workspace-empty"><div className="conversation-symbol"><Icon name="folder" /></div><h2>Choose a workspace</h2><p>Select a project workspace in the sidebar, or choose an unassigned session to open its conversation.</p></div>}
    </div>;
  }
  if (!layout) return <div className="workspace-loading"><span className="loading-spinner" />{layoutError || 'Restoring workspace…'}</div>;
  if (reviewing) return <WorkspaceDiff workspacePath={workspacePath} onClose={() => setReviewing(false)} />;
  if (browsingFiles) return <WorkspaceFileBrowser
    workspacePath={workspacePath}
    onClose={() => setBrowsingFiles(false)}
    onCancelWorkspaceChange={onCancelWorkspaceChange}
  />;

  const windowById = new Map(layout.windows.map(window => [window.id, window] as const));
  const splitStyle = layout.splitDirection === 'horizontal'
    ? { gridTemplateColumns: `${layout.splitRatio * 100}% minmax(0, 1fr)` }
    : layout.splitDirection === 'vertical'
      ? { gridTemplateRows: `${layout.splitRatio * 100}% minmax(0, 1fr)` }
      : undefined;
  return <section className="workspace-windows" aria-label={`Workspace ${workspacePath}`}>
    <div className={`workspace-pane-grid ${layout.splitDirection ? `split-${layout.splitDirection}` : ''}`} style={splitStyle}>
      {layout.panes.map(pane => {
        const windows = pane.windowIds.map(id => windowById.get(id)).filter((window): window is NonNullable<typeof window> => Boolean(window));
        const activeWindow = pane.activeWindowId ? windowById.get(pane.activeWindowId) : undefined;
        return <section
          className={`workspace-pane ${dropTargetPaneId === pane.id ? 'drop-target-pane' : ''}`}
          key={pane.id}
          aria-label="Workspace pane"
          onDragOver={event => {
            if (!draggingWindowId) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = 'move';
            setDropTargetPaneId(pane.id);
          }}
          onDrop={event => dropWindow(event, pane.id)}
        >
          <div className="workspace-pane-tabs">
            {windows.map(window => {
              const session = sessions.find(item => item.id === window.sessionId);
              const title = window.kind === 'terminal' ? window.title || 'Terminal' : session?.title || window.title || 'OpenCode';
              return <div className={`workspace-tab-wrap ${activeWindow?.id === window.id ? 'active' : ''}`} key={window.id}>
                <div
                  className={`workspace-tab-drag ${draggingWindowId === window.id ? 'dragging' : ''} ${dropTargetWindowId === window.id ? 'drop-target' : ''}`}
                  draggable
                  onDragStart={event => {
                    event.dataTransfer.effectAllowed = 'move';
                    event.dataTransfer.setData('text/plain', window.id);
                    setDraggingWindowId(window.id);
                  }}
                  onDragEnd={() => {
                    setDraggingWindowId(null);
                    setDropTargetWindowId(null);
                    setDropTargetPaneId(null);
                  }}
                  onDragOver={event => {
                    if (!draggingWindowId || draggingWindowId === window.id) return;
                    event.preventDefault();
                    event.stopPropagation();
                    event.dataTransfer.dropEffect = 'move';
                    setDropTargetWindowId(window.id);
                    setDropTargetPaneId(pane.id);
                  }}
                  onDrop={event => dropWindow(event, pane.id, window.id)}
                >
                <button className="workspace-tab" onClick={() => updateLayout(current => setActiveWindow(current, pane.id, window.id))} title={`${title} · drag to reorder`}>
                  <Icon name={window.kind === 'terminal' ? 'terminal' : 'grid'} />{title}
                </button>
                <button className="workspace-tab-close" aria-label={`Close ${title}`} onClick={() => closeWindow(window.id)}>×</button>
                </div>
              </div>;
            })}
            <button type="button" className="workspace-add-session" onClick={() => setResumePaneId(pane.id)}>
              <Icon name="search" /> Resume session
            </button>
            <button type="button" className="workspace-add-session" disabled={creating} onClick={() => void createSession(pane.id)}>
              <Icon name="plus" /> {creating ? 'Creating…' : 'New session'}
            </button>
            <button className="workspace-add-terminal" onClick={() => openTerminal(pane.id)} title="Open terminal">＋ Terminal</button>
            {pane.id === layout.panes[0]?.id && <button className="outline-button" onClick={() => setReviewing(true)}>Review changes</button>}
            {pane.id === layout.panes[0]?.id && <button className="outline-button" onClick={() => setBrowsingFiles(true)}>Browse files</button>}
            {pane.id === layout.panes[0]?.id && <div className="workspace-layout-actions">
              {layout.panes.length < 2
                ? <><button className="outline-button" onClick={() => split('horizontal')}>Split right</button><button className="outline-button" onClick={() => split('vertical')}>Split down</button></>
                : <button className="outline-button" onClick={unsplit}>Close split</button>}
              {layout.panes.length === 2 && <input aria-label="Resize split panes" className="split-ratio" type="range" min="25" max="75" value={Math.round(layout.splitRatio * 100)} onChange={event => updateLayout(current => resizeWorkspaceSplit(current, Number(event.target.value) / 100))} />}
            </div>}
          </div>
          {pane.id === layout.panes[0]?.id && createError && <p className="action-error" role="alert">{createError}</p>}
          <div className="workspace-window-content">
            {!activeWindow && <div className="workspace-empty-pane"><Icon name="plus" /><strong>Empty pane</strong><span>Open a session or terminal in this workspace.</span></div>}
            {activeWindow?.kind === 'session' && activeWindow.sessionId && <AgentWindow
              session={sessions.find(item => item.id === activeWindow.sessionId)}
              sessionId={activeWindow.sessionId}
              children={connection.snapshot?.children}
              childrenUnavailable={connection.snapshot?.childrenUnavailable}
              onOpenSubagent={child => openSession(pane.id, child)}
            />}
            {activeWindow?.kind === 'terminal' && <React.Suspense fallback={<div className="terminal-loading" role="status">Loading terminal…</div>}>
              <TerminalPanel cwd={workspacePath} shellId={activeWindow.shellId} onShellId={(shellId: string | null) => updateLayout(current => ({
                ...current,
                windows: current.windows.map(window => window.id === activeWindow.id ? { ...window, shellId } : window),
              }))} onClose={() => closeWindow(activeWindow.id)} />
            </React.Suspense>}
          </div>
        </section>;
      })}
    </div>
    {resumePaneId && <ResumeSessionDialog
      workspacePath={workspacePath}
      onResume={resumeSession}
      onClose={() => setResumePaneId(null)}
    />}
  </section>;
}

type ChangedFile = { path: string; staged: boolean; unstaged: boolean; untracked: boolean };
export function WorkspaceDiff({ workspacePath, onClose }: { workspacePath: string; onClose: () => void }) {
  const [files, setFiles] = React.useState<ChangedFile[]>([]);
  const [selected, setSelected] = React.useState<string | null>(null);
  const [diff, setDiff] = React.useState('');
  const [error, setError] = React.useState('');
  const [loading, setLoading] = React.useState(false);
  const requestId = React.useRef(0);
  async function load(file?: string) {
    const id = ++requestId.current;
    setLoading(true);
    setError('');
    try {
      const url = new URL(`${api}/workspace-diff`, location.href);
      url.searchParams.set('workspacePath', workspacePath);
      if (file) url.searchParams.set('file', file);
      const response = await fetch(url);
      const body = await response.json();
      if (id !== requestId.current) return;
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not load workspace changes.');
      if (file) setDiff(body.diff ?? '');
      else {
        setFiles(body.files ?? []);
        if (body.files?.length) {
          setSelected(body.files[0].path);
          await load(body.files[0].path);
        } else { setSelected(null); setDiff('No changed files.'); }
      }
    } catch (reason) {
      if (id === requestId.current)
        setError(reason instanceof Error ? reason.message : 'Could not load workspace changes.');
    } finally {
      if (id === requestId.current) setLoading(false);
    }
  }
  React.useEffect(() => { void load(); }, [workspacePath]);
  return <section className="workspace-diff" aria-label="Review workspace changes">
    <header className="workspace-diff-header"><div><strong>Workspace changes</strong><small>{workspacePath}</small></div>
      <button className="outline-button" onClick={() => void load()}>Refresh</button><button className="outline-button" onClick={onClose}>Back to workspace</button>
    </header>
    {error && <p className="action-error" role="alert">{error}</p>}
    <div className="workspace-diff-body"><nav className="workspace-diff-files" aria-label="Changed files">
      {files.map(file => <button key={file.path} className={selected === file.path ? 'selected' : ''} onClick={() => { setSelected(file.path); void load(file.path); }}>
        <span>{file.path}</span><small>{[file.staged && 'Staged', file.unstaged && 'Unstaged', file.untracked && 'Untracked'].filter(Boolean).join(' · ')}</small>
      </button>)}
      {!files.length && !loading && <p>No changed files.</p>}
    </nav><pre className="workspace-diff-text" aria-label="Unified diff">{loading ? 'Loading diff…' : diff}</pre></div>
  </section>;
}

