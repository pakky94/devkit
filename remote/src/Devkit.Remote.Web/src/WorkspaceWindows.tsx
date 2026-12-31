import React, { lazy, useEffect } from 'react';
import { Icon } from './components/Icon';
import { WorkspaceDiff } from './WorkspaceDiff';
import { WorkspaceFileBrowser, type FileBrowserHandle } from './WorkspaceFileBrowser';
import { AgentWindow } from './SessionConversation';
import { SessionComposer } from './SessionComposer';
import { ResumeSessionDialog } from './ResumeSessionDialog';
import type { ConnectionState, SessionEntry, WorkspaceLayout } from './types';
import {
  closeWorkspaceWindow,
  mergeWorkspacePanes,
  moveWorkspaceWindow,
  openDraftInPane,
  openSessionInPane,
  openTerminalInPane,
  openWorkspaceTool,
  promoteDraft,
  resizeWorkspaceSplit,
  setActiveWindow,
  splitWorkspace,
} from './workspaceLayout';

const TerminalPanel = lazy(() => import('./TerminalPanel'));
const tabIcons = { terminal: 'terminal', session: 'grid', draft: 'grid', files: 'folder', changes: 'diff' } as const;
const tabTitles = { terminal: 'Terminal', session: 'OpenCode', draft: 'Draft session', files: 'Files', changes: 'Changes' };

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
  onCreateSession: (workspacePath: string, sessionId: string) => Promise<SessionEntry>;
  fileBrowser: React.RefObject<FileBrowserHandle | null>;
  canReviewChanges: boolean;
};

export function WorkspaceWindows({ connection, sessions, workspacePath, layout, layoutError, setLayout, selectedSessionId, onOpenSession, terminalCwd, onClearTerminal, onCreateSession, fileBrowser, canReviewChanges }: Props) {
  const [resumePaneId, setResumePaneId] = React.useState<string | null>(null);
  const [draggingWindowId, setDraggingWindowId] = React.useState<string | null>(null);
  const [dropTargetWindowId, setDropTargetWindowId] = React.useState<string | null>(null);
  const [dropTargetPaneId, setDropTargetPaneId] = React.useState<string | null>(null);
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
    const close = () => updateLayout(current => closeWorkspaceWindow(current, id));
    if (id === 'files' && fileBrowser.current) fileBrowser.current.navigate(close);
    else close();
  }
  function split(direction: 'horizontal' | 'vertical') {
    updateLayout(current => splitWorkspace(current, direction));
  }
  function unsplit() {
    const merge = () => updateLayout(mergeWorkspacePanes);
    if (layout?.panes[1]?.windowIds.includes('files') && fileBrowser.current) fileBrowser.current.navigate(merge);
    else merge();
  }
  function resumeSession(session: SessionEntry) {
    if (!resumePaneId) return;
    openSession(resumePaneId, session);
    setResumePaneId(null);
  }
  function openDraft(paneId: string) {
    const id = `ses_draft${crypto.randomUUID().replaceAll('-', '')}`;
    updateLayout(current => openDraftInPane(current, paneId, id));
  }
  function dropWindow(event: React.DragEvent, paneId: string, beforeWindowId: string | null = null) {
    event.preventDefault();
    event.stopPropagation();
    const windowId = event.dataTransfer.getData('text/plain') || draggingWindowId;
    if (windowId) {
      const move = () => updateLayout(current => moveWorkspaceWindow(current, windowId, paneId, beforeWindowId));
      const target = layout?.panes.find(pane => pane.id === paneId);
      if (windowId === 'files' && !target?.windowIds.includes(windowId) && fileBrowser.current) fileBrowser.current.navigate(move);
      else move();
    }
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
        ? <AgentWindow key={selectedSessionId} session={sessions.find(item => item.id === selectedSessionId)} sessionId={selectedSessionId} error={connection.message} children={connection.snapshot?.children} childrenUnavailable={connection.snapshot?.childrenUnavailable} />
        : <div className="workspace-empty"><div className="conversation-symbol"><Icon name="folder" /></div><h2>Choose a workspace</h2><p>Select a project workspace in the sidebar, or choose an unassigned session to open its conversation.</p></div>}
    </div>;
  }
  if (!layout) return <div className="workspace-loading"><span className="loading-spinner" />{layoutError || 'Restoring workspace…'}</div>;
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
              const title = session?.title || window.title || tabTitles[window.kind];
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
                 <button className="workspace-tab" aria-current={activeWindow?.id === window.id ? 'true' : undefined} onClick={() => updateLayout(current => setActiveWindow(current, pane.id, window.id))} title={`${title} · drag to reorder`}>
                  <Icon name={tabIcons[window.kind]} />{title}
                </button>
                 <button className="workspace-tab-close" aria-label={`Close ${title}`} disabled={window.draft?.sending} onClick={() => closeWindow(window.id)}>×</button>
                </div>
              </div>;
            })}
            <button type="button" className="workspace-add-session" onClick={() => setResumePaneId(pane.id)}>
              <Icon name="search" /> Resume session
            </button>
             <button type="button" className="workspace-add-session" onClick={() => openDraft(pane.id)}>
               <Icon name="plus" /> New session
            </button>
            <button className="workspace-add-terminal" onClick={() => openTerminal(pane.id)} title="Open terminal">＋ Terminal</button>
             {canReviewChanges && <button type="button" className="workspace-add-session" onClick={() => updateLayout(current => openWorkspaceTool(current, pane.id, 'changes'))}><Icon name="diff" /> Review changes</button>}
             <button type="button" className="workspace-add-session" onClick={() => updateLayout(current => openWorkspaceTool(current, pane.id, 'files'))}><Icon name="folder" /> Browse files</button>
            {pane.id === layout.panes[0]?.id && <div className="workspace-layout-actions">
              {layout.panes.length < 2
                ? <><button className="outline-button" onClick={() => split('horizontal')}>Split right</button><button className="outline-button" onClick={() => split('vertical')}>Split down</button></>
                : <button className="outline-button" onClick={unsplit}>Close split</button>}
              {layout.panes.length === 2 && <input aria-label="Resize split panes" className="split-ratio" type="range" min="25" max="75" value={Math.round(layout.splitRatio * 100)} onChange={event => updateLayout(current => resizeWorkspaceSplit(current, Number(event.target.value) / 100))} />}
            </div>}
          </div>
           <div className="workspace-window-content">
             {pane.windowIds.includes('files') && <div className="workspace-tool-slot" hidden={activeWindow?.kind !== 'files'}>
               <WorkspaceFileBrowser key={workspacePath} workspacePath={workspacePath} ref={fileBrowser} />
             </div>}
             {pane.windowIds.includes('changes') && <div className="workspace-tool-slot" hidden={activeWindow?.kind !== 'changes'}>
               <WorkspaceDiff key={workspacePath} workspacePath={workspacePath} />
             </div>}
             {!activeWindow && <div className="workspace-empty-pane"><Icon name="plus" /><strong>Empty pane</strong><span>Open a session or terminal in this workspace.</span></div>}
             {activeWindow?.draft && <div className="agent-window">
               <div className="workspace-empty-pane"><Icon name="grid" /><strong>Draft session</strong><span>Send a prompt to start this session.</span></div>
               <SessionComposer
                 key={activeWindow.id}
                 session={{ id: activeWindow.id, directory: workspacePath, title: 'Draft session', status: 'idle' }}
                 draft={{
                   input: activeWindow.draft,
                   update: update => updateLayout(current => ({
                     ...current,
                     windows: current.windows.map(window => window.id === activeWindow.id && window.draft
                       ? { ...window, draft: update(window.draft) } : window),
                   })),
                   create: () => onCreateSession(workspacePath, activeWindow.id),
                   openForInspection: session => openSession(pane.id, session),
                   promote: session => {
                     updateLayout(current => promoteDraft(current, activeWindow.id, session));
                     onOpenSession(session.id);
                   },
                 }}
               />
             </div>}
            {activeWindow?.kind === 'session' && activeWindow.sessionId && <AgentWindow
              key={activeWindow.sessionId}
              session={sessions.find(item => item.id === activeWindow.sessionId)}
              sessionId={activeWindow.sessionId}
              children={connection.snapshot?.children}
              childrenUnavailable={connection.snapshot?.childrenUnavailable}
              onOpenSubagent={child => openSession(pane.id, child)}
            />}
            {activeWindow?.kind === 'terminal' && <React.Suspense fallback={<div className="terminal-loading" role="status">Loading terminal…</div>}>
              <TerminalPanel key={activeWindow.id} cwd={workspacePath} shellId={activeWindow.shellId} onShellId={(shellId: string | null) => updateLayout(current => ({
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

