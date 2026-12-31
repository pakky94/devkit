import React, { lazy, useEffect } from 'react';
import { createPortal } from 'react-dom';
import { Icon } from './components/Icon';
import { SidebarResizeHandle, useSidebarWidth } from './components/SidebarResizeHandle';
import { WorkspaceChanges, WorkspaceDiff } from './WorkspaceDiff';
import { WorkspaceFileBrowser } from './WorkspaceFileBrowser';
import type { FileEditorHandle, OpenFileEditor } from './WorkspaceFileEditor';
import { AgentWindow } from './SessionConversation';
import { SessionComposer } from './SessionComposer';
import { ResumeSessionDialog } from './ResumeSessionDialog';
import type { ConnectionState, SessionEntry, WorkspaceLayout } from './types';
import {
  closeWorkspaceWindow,
  MAX_WORKSPACE_TABS,
  mergeWorkspacePanes,
  moveWorkspaceWindow,
  openDraftInPane,
  openSessionInPane,
  openTerminalInPane,
  openWorkspaceFile,
  promoteDraft,
  resizeWorkspaceSplit,
  setActiveWindow,
  splitWorkspace,
} from './workspaceLayout';

const TerminalPanel = lazy(() => import('./TerminalPanel'));
const WorkspaceFileEditor = lazy(() => import('./WorkspaceFileEditor').then(module => ({ default: module.WorkspaceFileEditor })));
const tabIcons = { terminal: 'terminal', session: 'grid', draft: 'grid', files: 'file', changes: 'diff' } as const;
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
  fileBrowser: React.RefObject<FileEditorHandle | null>;
  canReviewChanges: boolean;
  supportsFileTabs?: boolean;
  editorsLocked?: boolean;
};

function ToolTab({ pane, active, onInteract, children }: {
  pane: () => HTMLElement | undefined; active: boolean; onInteract: () => void; children: React.ReactNode;
}) {
  const [host] = React.useState(() => {
    const element = document.createElement('div');
    element.className = 'workspace-tool-slot';
    return element;
  });
  // Move the host rather than remounting an editor when its tab changes panes.
  React.useLayoutEffect(() => {
    const target = pane();
    if (target && host.parentElement !== target) target.appendChild(host);
    host.hidden = !active;
  });
  React.useLayoutEffect(() => {
    return () => host.remove();
  }, [host]);
  return createPortal(<div className="workspace-tool-preview-host" onFocusCapture={onInteract} onPointerDownCapture={onInteract}>{children}</div>, host);
}

export function WorkspaceWindows({ connection, sessions, workspacePath, layout, layoutError, setLayout, selectedSessionId, onOpenSession, terminalCwd, onClearTerminal, onCreateSession, fileBrowser, canReviewChanges, supportsFileTabs, editorsLocked = false }: Props) {
  const [resumePaneId, setResumePaneId] = React.useState<string | null>(null);
  const [draggingWindowId, setDraggingWindowId] = React.useState<string | null>(null);
  const [dropTargetWindowId, setDropTargetWindowId] = React.useState<string | null>(null);
  const [dropTargetPaneId, setDropTargetPaneId] = React.useState<string | null>(null);
  const [focusedPaneId, setFocusedPaneId] = React.useState<string | null>(null);
  const [sidebarOpen, setSidebarOpen] = React.useState(() => !window.matchMedia?.('(max-width: 1000px)').matches);
  const [sidebarView, setSidebarView] = React.useState<'files' | 'changes'>('files');
  const [visitedChanges, setVisitedChanges] = React.useState(false);
  const [refreshChanges, setRefreshChanges] = React.useState(0);
  const [markdownPreview, setMarkdownPreview] = React.useState(false);
  const [sidebarWidth, setSidebarWidth] = useSidebarWidth('right');
  const [tabToFocus, setTabToFocus] = React.useState<string | null>(null);
  const sidebarId = React.useId();
  const tabIdPrefix = React.useId();
  const paneContents = React.useRef(new Map<string, HTMLElement>());
  const fileEditors = React.useRef(new Map<string, OpenFileEditor>());
  const atTabLimit = (layout?.windows.length ?? 0) >= MAX_WORKSPACE_TABS;

  React.useImperativeHandle(fileBrowser, () => ({
    navigate(proceed, cancel) {
      const editor = fileEditors.current.values().next().value;
      if (editor) editor.navigate(proceed, cancel);
      else proceed();
    },
  }));

  React.useLayoutEffect(() => {
    if (!tabToFocus) return;
    document.getElementById(`${tabIdPrefix}-${tabToFocus}`)?.focus();
    setTabToFocus(null);
  }, [tabIdPrefix, tabToFocus]);

  function updateLayout(update: (layout: WorkspaceLayout) => WorkspaceLayout) {
    setLayout(current => current ? update(current) : current);
  }
  function openSession(paneId: string, session: SessionEntry) {
    if (atTabLimit && !layout?.windows.some(window => window.sessionId === session.id)) return;
    updateLayout(current => openSessionInPane(current, paneId, session));
    onOpenSession(session.id);
  }
  function openTerminal(paneId: string) {
    const id = `terminal:${globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`}`;
    updateLayout(current => openTerminalInPane(current, paneId, id));
  }
  function closeWindow(id: string) {
    const close = () => updateLayout(current => closeWorkspaceWindow(current, id));
    const editor = fileEditors.current.get(id);
    if (editor) editor.navigate(close);
    else close();
  }
  function split(direction: 'horizontal' | 'vertical') {
    updateLayout(current => splitWorkspace(current, direction));
  }
  function unsplit() {
    updateLayout(mergeWorkspacePanes);
  }
  function openFile(kind: 'files' | 'changes', path: string) {
    const existing = layout?.windows.find(window => window.kind === kind);
    if (!existing && atTabLimit) return;
    const id = existing?.id ?? `${kind}:${crypto.randomUUID()}`;
    const pane = layout?.panes.find(item => existing ? item.windowIds.includes(existing.id) : item.id === focusedPaneId) ?? layout?.panes[0];
    if (!pane) return;
    const editor = fileEditors.current.get(id);
    function showFile(paneId: string) {
      setFocusedPaneId(paneId);
      updateLayout(current => openWorkspaceFile(current, paneId, kind, path, id));
      if (window.matchMedia?.('(max-width: 1000px)').matches) {
        setTabToFocus(id);
        setSidebarOpen(false);
      }
    }
    if (editor && existing?.filePath !== path) editor.navigate(() => showFile(pane.id));
    else {
      if (pane.activeWindowId === id) editor?.recheck();
      showFile(pane.id);
    }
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
    if (windowId && layout && moveWorkspaceWindow(layout, windowId, paneId, beforeWindowId) !== layout) {
      updateLayout(current => moveWorkspaceWindow(current, windowId, paneId, beforeWindowId));
      setFocusedPaneId(paneId);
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
  const activeIds = new Set(layout.panes.map(pane => pane.activeWindowId));
  const showingChanges = canReviewChanges && sidebarView === 'changes';
  const isCurrent = (kind: 'files' | 'changes', path: string) => layout.windows.some(window =>
    window.kind === kind && window.filePath === path && activeIds.has(window.id));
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
          onFocusCapture={() => setFocusedPaneId(pane.id)}
          onPointerDownCapture={() => setFocusedPaneId(pane.id)}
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
                   <button className="workspace-tab" id={`${tabIdPrefix}-${window.id}`} aria-current={activeWindow?.id === window.id ? 'true' : undefined}
                     onClick={() => {
                       if (activeWindow?.id === window.id) fileEditors.current.get(window.id)?.recheck();
                       updateLayout(current => setActiveWindow(current, pane.id, window.id));
                     }}
                    aria-label={window.kind === 'changes' ? `Diff: ${window.filePath}` : window.filePath ?? undefined}
                    title={`${window.kind === 'changes' ? 'Diff: ' : ''}${window.filePath ?? title} · drag to reorder`}>
                   <Icon name={tabIcons[window.kind]} /><span>{title}</span>
                </button>
                  <button className="workspace-tab-close" aria-label={`Close ${window.kind === 'changes' ? 'diff for ' : ''}${window.filePath ?? title}`} disabled={window.draft?.sending} onClick={() => closeWindow(window.id)}>×</button>
                </div>
              </div>;
            })}
            <button type="button" className="workspace-add-session" onClick={() => setResumePaneId(pane.id)}>
              <Icon name="search" /> Resume session
            </button>
              <button type="button" className="workspace-add-session" disabled={atTabLimit} onClick={() => openDraft(pane.id)}>
               <Icon name="plus" /> New session
            </button>
             <button className="workspace-add-terminal" disabled={atTabLimit} onClick={() => openTerminal(pane.id)} title="Open terminal">＋ Terminal</button>
            {pane.id === layout.panes[0]?.id && <div className="workspace-layout-actions">
              {layout.panes.length < 2
                ? <><button className="outline-button" onClick={() => split('horizontal')}>Split right</button><button className="outline-button" onClick={() => split('vertical')}>Split down</button></>
                : <button className="outline-button" onClick={unsplit}>Close split</button>}
              {layout.panes.length === 2 && <input aria-label="Resize split panes" className="split-ratio" type="range" min="25" max="75" value={Math.round(layout.splitRatio * 100)} onChange={event => updateLayout(current => resizeWorkspaceSplit(current, Number(event.target.value) / 100))} />}
            </div>}
           </div>
            {atTabLimit && pane === layout.panes[0] && <p className="workspace-tab-limit" role="status">
              {layout.windows.length > MAX_WORKSPACE_TABS
                ? `Only ${MAX_WORKSPACE_TABS} tabs can be saved on the host. Close a tab to make room.`
                : `Close a tab before opening another. This workspace has reached its ${MAX_WORKSPACE_TABS}-tab limit.`}
            </p>}
            <div className="workspace-window-content" ref={element => {
              if (element) paneContents.current.set(pane.id, element);
              else paneContents.current.delete(pane.id);
            }}>
              {!activeWindow && <div className="workspace-empty-pane"><Icon name="plus" /><strong>Empty pane</strong><span>Open a session, terminal, or file in this workspace.</span></div>}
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
     <aside className={`workspace-resource-sidebar${sidebarOpen ? ' expanded' : ''}`} aria-label="Files and changes sidebar"
       style={{ '--resources-width': `${sidebarWidth}px` } as React.CSSProperties}>
       {sidebarOpen && <SidebarResizeHandle side="right" label="Resize files and changes sidebar" controls={sidebarId} width={sidebarWidth} onResize={setSidebarWidth} />}
      <header className="workspace-resource-toolbar">
         <button type="button" className="outline-button sidebar-toggle" aria-expanded={sidebarOpen} aria-controls={sidebarId}
          aria-label={`${sidebarOpen ? 'Collapse' : 'Expand'} files and changes sidebar`}
          title={`${sidebarOpen ? 'Collapse' : 'Expand'} files and changes sidebar`}
          onClick={() => setSidebarOpen(open => !open)}><Icon name="sidebar-right" /></button>
        {sidebarOpen && <>
          <button type="button" className="outline-button" aria-pressed={!showingChanges} onClick={() => setSidebarView('files')}><Icon name="folder" /> Files</button>
          {canReviewChanges && <button type="button" className="outline-button" aria-pressed={showingChanges}
            onClick={() => { setVisitedChanges(true); setSidebarView('changes'); }}><Icon name="diff" /> Changes</button>}
        </>}
        {!sidebarOpen && <span className="workspace-resource-label">Files{canReviewChanges && ' and changes'}</span>}
      </header>
       <div id={sidebarId} className="workspace-resource-content" hidden={!sidebarOpen} key={workspacePath}>
         {supportsFileTabs === false && <p className="workspace-resource-note">This host version keeps file and diff tabs in this browser session.</p>}
        <div className="workspace-resource-view" hidden={showingChanges}>
          <WorkspaceFileBrowser workspacePath={workspacePath} isCurrent={path => isCurrent('files', path)} onOpen={path => openFile('files', path)} />
        </div>
        {canReviewChanges && visitedChanges && <div className="workspace-resource-view" hidden={!showingChanges}>
          <WorkspaceChanges workspacePath={workspacePath} isCurrent={path => isCurrent('changes', path)} onOpen={path => openFile('changes', path)}
            refresh={refreshChanges} onRefresh={() => setRefreshChanges(value => value + 1)} />
        </div>}
      </div>
    </aside>
    {layout.panes.flatMap(pane => pane.windowIds.map(id => {
      const window = windowById.get(id);
      if (!window?.filePath) return null;
      const active = pane.activeWindowId === id;
      return <ToolTab key={`${workspacePath}:${id}`} pane={() => paneContents.current.get(pane.id)} active={active} onInteract={() => setFocusedPaneId(pane.id)}>
        {window.kind === 'files'
          ? <React.Suspense fallback={<p className="workspace-tool-empty" role="status">Opening file…</p>}>
              <WorkspaceFileEditor key={window.filePath} workspacePath={workspacePath} file={window.filePath} active={active} locked={editorsLocked}
                markdownPreview={markdownPreview} setMarkdownPreview={setMarkdownPreview}
                ref={editor => {
                  if (editor) fileEditors.current.set(id, editor);
                  else fileEditors.current.delete(id);
                }} />
            </React.Suspense>
          : <WorkspaceDiff workspacePath={workspacePath} file={window.filePath} refresh={refreshChanges} active={active} />}
      </ToolTab>;
    }))}
    {resumePaneId && <ResumeSessionDialog
      workspacePath={workspacePath}
      onResume={resumeSession}
      onClose={() => setResumePaneId(null)}
    />}
  </section>;
}

