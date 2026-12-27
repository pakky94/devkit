import type { SessionEntry, WorkspaceLayout, WorkspacePane, WorkspaceWindow } from './types';

export function createEmptyWorkspaceLayout(): WorkspaceLayout {
  return {
    windows: [],
    panes: [{ id: 'pane-1', windowIds: [], activeWindowId: null }],
    closedSessionIds: [],
    splitDirection: null,
    splitRatio: 0.5,
  };
}

export function openSessionInPane(layout: WorkspaceLayout, paneId: string, session: SessionEntry): WorkspaceLayout {
  const id = `session:${session.id}`;
  const existingPane = layout.panes.find(pane => pane.windowIds.includes(id));
  const existingWindow = layout.windows.find(window => window.id === id);
  const window: WorkspaceWindow = existingWindow ?? {
    id,
    kind: 'session',
    sessionId: session.id,
    shellId: null,
    title: session.title,
  };

  return {
    ...layout,
    closedSessionIds: layout.closedSessionIds.filter(closedId => closedId !== session.id),
    windows: existingWindow ? layout.windows : [...layout.windows, window],
    panes: layout.panes.map(pane => {
      const windowIds = pane.windowIds.filter(windowId => windowId !== id);
      if (pane.id === paneId) return { ...pane, windowIds: [...windowIds, id], activeWindowId: id };
      if (pane.id === existingPane?.id) {
        return { ...pane, windowIds, activeWindowId: pane.activeWindowId === id ? windowIds.at(-1) ?? null : pane.activeWindowId };
      }
      return pane;
    }),
  };
}

export function openTerminalInPane(layout: WorkspaceLayout, paneId: string, id: string): WorkspaceLayout {
  const window: WorkspaceWindow = { id, kind: 'terminal', sessionId: null, shellId: null, title: 'Terminal' };
  return {
    ...layout,
    windows: [...layout.windows, window],
    panes: layout.panes.map(pane => pane.id === paneId
      ? { ...pane, windowIds: [...pane.windowIds, id], activeWindowId: id }
      : pane),
  };
}

export function closeWorkspaceWindow(layout: WorkspaceLayout, id: string): WorkspaceLayout {
  const closingWindow = layout.windows.find(window => window.id === id);
  const closedSessionIds = closingWindow?.kind === 'session' && closingWindow.sessionId
    ? [...new Set([...layout.closedSessionIds, closingWindow.sessionId])]
    : layout.closedSessionIds;
  return {
    ...layout,
    windows: layout.windows.filter(window => window.id !== id),
    closedSessionIds,
    panes: layout.panes.map(pane => {
      const windowIds = pane.windowIds.filter(windowId => windowId !== id);
      return { ...pane, windowIds, activeWindowId: pane.activeWindowId === id ? windowIds.at(-1) ?? null : pane.activeWindowId };
    }),
  };
}

export function splitWorkspace(layout: WorkspaceLayout, direction: 'horizontal' | 'vertical'): WorkspaceLayout {
  if (layout.panes.length > 1) return layout;
  return {
    ...layout,
    splitDirection: direction,
    splitRatio: 0.5,
    panes: [...layout.panes, { id: 'pane-2', windowIds: [], activeWindowId: null }],
  };
}

export function mergeWorkspacePanes(layout: WorkspaceLayout): WorkspaceLayout {
  if (layout.panes.length < 2) return layout;
  const [first, ...rest] = layout.panes;
  const windowIds = [...first.windowIds, ...rest.flatMap(pane => pane.windowIds)];
  const activeWindowId = rest.find(pane => pane.activeWindowId)?.activeWindowId ?? first.activeWindowId;
  const pane: WorkspacePane = { ...first, windowIds, activeWindowId };
  return { ...layout, panes: [pane], splitDirection: null };
}

export function setActiveWindow(layout: WorkspaceLayout, paneId: string, windowId: string): WorkspaceLayout {
  return {
    ...layout,
    panes: layout.panes.map(pane => pane.id === paneId ? { ...pane, activeWindowId: windowId } : pane),
  };
}

export function resizeWorkspaceSplit(layout: WorkspaceLayout, ratio: number): WorkspaceLayout {
  return { ...layout, splitRatio: ratio };
}
