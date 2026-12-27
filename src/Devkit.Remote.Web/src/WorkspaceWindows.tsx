import React, { lazy, useEffect } from 'react';
import { Icon } from './components/Icon';
import { AgentWindow } from './SessionConversation';
import type { ConnectionState, SessionEntry, WorkspaceLayout } from './types';
import {
  closeWorkspaceWindow,
  mergeWorkspacePanes,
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
};

export function WorkspaceWindows({ connection, sessions, workspacePath, layout, layoutError, setLayout, selectedSessionId, onOpenSession, terminalCwd, onClearTerminal }: Props) {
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

  useEffect(() => {
    if (!layout || !workspacePath || terminalCwd !== workspacePath) return;
    openTerminal(layout.panes[0]?.id ?? 'pane-1');
    onClearTerminal(null);
  }, [layout, onClearTerminal, terminalCwd, workspacePath]);

  if (!workspacePath) {
    return <div className="conversation-workspace">
      {selectedSessionId
        ? <AgentWindow session={sessions.find(item => item.id === selectedSessionId)} sessionId={selectedSessionId} error={connection.message} />
        : <div className="workspace-empty"><div className="conversation-symbol"><Icon name="folder" /></div><h2>Choose a workspace</h2><p>Select a project workspace in the sidebar, or choose an unassigned session to open its conversation.</p></div>}
    </div>;
  }
  if (!layout) return <div className="workspace-loading"><span className="loading-spinner" />{layoutError || 'Restoring workspace…'}</div>;

  const workspaceSessions = sessions.filter(session => session.directory === workspacePath);
  const windowById = new Map(layout.windows.map(window => [window.id, window] as const));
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
        {layout.panes.length === 2 && <input aria-label="Resize split panes" className="split-ratio" type="range" min="25" max="75" value={Math.round(layout.splitRatio * 100)} onChange={event => updateLayout(current => resizeWorkspaceSplit(current, Number(event.target.value) / 100))} />}
      </div>
    </header>
    <div className={`workspace-pane-grid ${layout.splitDirection ? `split-${layout.splitDirection}` : ''}`} style={splitStyle}>
      {layout.panes.map(pane => {
        const windows = pane.windowIds.map(id => windowById.get(id)).filter((window): window is NonNullable<typeof window> => Boolean(window));
        const activeWindow = pane.activeWindowId ? windowById.get(pane.activeWindowId) : undefined;
        return <section className="workspace-pane" key={pane.id} aria-label="Workspace pane">
          <div className="workspace-pane-tabs">
            {windows.map(window => {
              const session = sessions.find(item => item.id === window.sessionId);
              const title = window.kind === 'terminal' ? window.title || 'Terminal' : session?.title || window.title || 'OpenCode';
              return <div className={`workspace-tab-wrap ${activeWindow?.id === window.id ? 'active' : ''}`} key={window.id}>
                <button className="workspace-tab" onClick={() => updateLayout(current => setActiveWindow(current, pane.id, window.id))} title={title}>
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
            {activeWindow?.kind === 'session' && activeWindow.sessionId && <AgentWindow session={sessions.find(item => item.id === activeWindow.sessionId)} sessionId={activeWindow.sessionId} />}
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
  </section>;
}

