import type { SessionEntry, WorkspaceLayout, WorkspacePane, WorkspaceWindow } from './types';

export const MAX_WORKSPACE_TABS = 64;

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
  if (!existingWindow && layout.windows.length >= MAX_WORKSPACE_TABS) return layout;
  const window: WorkspaceWindow = existingWindow
    ? { ...existingWindow, explicitlyOpened: true }
    : {
      id,
      kind: 'session',
      sessionId: session.id,
      shellId: null,
      title: session.title,
      explicitlyOpened: true,
    };

  return {
    ...layout,
    closedSessionIds: layout.closedSessionIds.filter(closedId => closedId !== session.id),
    windows: existingWindow
      ? layout.windows.map(item => item.id === id ? window : item)
      : [...layout.windows, window],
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

export function removeImplicitSessionWindows(layout: WorkspaceLayout): WorkspaceLayout {
  const windows = layout.windows.filter(window =>
    window.kind !== 'session' || window.explicitlyOpened === true);
  return keepWorkspaceWindows(layout, windows);
}

export function restoreWorkspaceTools(layout: WorkspaceLayout): WorkspaceLayout {
  const activeIds = new Set(layout.panes.map(pane => pane.activeWindowId));
  const tools = (['files', 'changes'] as const).map(kind => {
    const tabs = layout.windows.filter(window => window.kind === kind && window.filePath);
    return tabs.find(window => activeIds.has(window.id)) ?? tabs.at(-1);
  });
  return keepWorkspaceWindows(layout, layout.windows.filter(window =>
    window.kind !== 'files' && window.kind !== 'changes' || tools.includes(window)));
}

function isBrowserOnly(window: WorkspaceWindow, supportsFileTabs: boolean) {
  return window.kind === 'draft' || !supportsFileTabs && (window.kind === 'files' || window.kind === 'changes');
}

export function persistedWorkspaceLayout(layout: WorkspaceLayout, previous: WorkspaceLayout, supportsFileTabs: boolean): WorkspaceLayout {
  // A different browser can fill the host layout while this browser has a local draft.
  const windows = layout.windows.filter(window => !isBrowserOnly(window, supportsFileTabs)).slice(0, MAX_WORKSPACE_TABS);
  return windows.length === layout.windows.length ? layout : keepWorkspaceWindows(layout, windows, previous);
}

export function restoreBrowserTabs(layout: WorkspaceLayout, previous: WorkspaceLayout | undefined, supportsFileTabs: boolean): WorkspaceLayout {
  const browserTabs = previous?.windows.filter(window => isBrowserOnly(window, supportsFileTabs));
  if (!browserTabs?.length || !previous) return layout;
  const browserTabIds = new Set(browserTabs.map(window => window.id));
  const panes = layout.panes.map((pane, index) => {
    const sources = previous.panes.filter(source => source.id === pane.id ||
      index === 0 && !layout.panes.some(target => target.id === source.id));
    const windowIds = [...pane.windowIds];
    let activeWindowId = pane.activeWindowId;
    for (const source of sources) {
      // Reinsert browser tabs by their next surviving tab, preserving the host's saved order.
      let next = windowIds.length;
      for (const id of [...source.windowIds].reverse()) {
        if (browserTabIds.has(id)) windowIds.splice(next, 0, id);
        else if (windowIds.includes(id)) next = windowIds.indexOf(id);
      }
      if (source.activeWindowId && browserTabIds.has(source.activeWindowId)) activeWindowId = source.activeWindowId;
    }
    return { ...pane, windowIds, activeWindowId };
  });
  return { ...layout, windows: [...layout.windows, ...browserTabs], panes };
}

function keepWorkspaceWindows(layout: WorkspaceLayout, windows: WorkspaceWindow[], previous?: WorkspaceLayout): WorkspaceLayout {
  const windowIds = new Set(windows.map(window => window.id));
  return {
    ...layout,
    windows,
    panes: layout.panes.map(pane => {
      const keptIds = pane.windowIds.filter(id => windowIds.has(id));
      const previousActive = previous?.panes.find(item => item.id === pane.id)?.activeWindowId;
      const activeWindowId = pane.activeWindowId && windowIds.has(pane.activeWindowId) ? pane.activeWindowId
        : previousActive && keptIds.includes(previousActive) ? previousActive : keptIds.at(-1) ?? null;
      return { ...pane, windowIds: keptIds, activeWindowId };
    }),
  };
}

export function openDraftInPane(layout: WorkspaceLayout, paneId: string, id: string): WorkspaceLayout {
  return addWindowToPane(layout, paneId, {
    id, kind: 'draft', sessionId: null, shellId: null, title: 'Draft session',
    draft: { text: '', attachments: [], model: null, agent: null, sending: false, error: '', unconfirmedSession: null },
  });
}

export function promoteDraft(layout: WorkspaceLayout, draftId: string, session: SessionEntry): WorkspaceLayout {
  if (!layout.windows.some(window => window.id === draftId)) return layout;
  const id = `session:${session.id}`;
  const withoutDuplicate = closeWorkspaceWindow(layout, id);
  return {
    ...withoutDuplicate,
    closedSessionIds: withoutDuplicate.closedSessionIds.filter(closed => closed !== session.id),
    windows: withoutDuplicate.windows.map(window => window.id !== draftId ? window : {
      id, kind: 'session', sessionId: session.id, shellId: null, title: session.title, explicitlyOpened: true,
    }),
    panes: withoutDuplicate.panes.map(pane => ({
      ...pane,
      windowIds: pane.windowIds.map(windowId => windowId === draftId ? id : windowId),
      activeWindowId: pane.activeWindowId === draftId ? id : pane.activeWindowId,
    })),
  };
}

export function openTerminalInPane(layout: WorkspaceLayout, paneId: string, id: string): WorkspaceLayout {
  const window: WorkspaceWindow = { id, kind: 'terminal', sessionId: null, shellId: null, title: 'Terminal' };
  return addWindowToPane(layout, paneId, window);
}

export function openWorkspaceFile(layout: WorkspaceLayout, paneId: string, kind: 'files' | 'changes', filePath: string, id: string): WorkspaceLayout {
  const existing = layout.windows.find(window => window.kind === kind);
  const existingPane = existing && layout.panes.find(pane => pane.windowIds.includes(existing.id));
  const title = filePath.split('/').at(-1) ?? filePath;
  if (!existing || !existingPane) return addWindowToPane(layout, paneId, { id, kind, filePath, title, sessionId: null, shellId: null });
  const selected = setActiveWindow(layout, existingPane.id, existing.id);
  if (existing.filePath === filePath) return selected;
  return {
    ...selected,
    windows: selected.windows.map(window => window.id === existing.id ? { ...window, filePath, title } : window),
  };
}

function addWindowToPane(layout: WorkspaceLayout, paneId: string, window: WorkspaceWindow): WorkspaceLayout {
  if (layout.windows.length >= MAX_WORKSPACE_TABS || !layout.panes.some(pane => pane.id === paneId)) return layout;
  return {
    ...layout,
    windows: [...layout.windows, window],
    panes: layout.panes.map(pane => pane.id === paneId
      ? { ...pane, windowIds: [...pane.windowIds, window.id], activeWindowId: window.id }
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

export function moveWorkspaceWindow(
  layout: WorkspaceLayout,
  windowId: string,
  targetPaneId: string,
  beforeWindowId: string | null = null,
): WorkspaceLayout {
  const window = layout.windows.find(item => item.id === windowId);
  const target = layout.panes.find(pane => pane.id === targetPaneId);
  if (!window || !target || beforeWindowId === windowId) return layout;
  if (beforeWindowId && !target.windowIds.includes(beforeWindowId)) return layout;

  const source = layout.panes.find(pane => pane.windowIds.includes(windowId));
  if (!source) return layout;
  const targetWasSource = source.id === targetPaneId;
  const panes = layout.panes.map(pane => {
    const windowIds = pane.windowIds.filter(id => id !== windowId);
    const activeWindowId = pane.activeWindowId === windowId
      ? windowIds.at(-1) ?? null
      : pane.activeWindowId;
    if (pane.id !== targetPaneId) return { ...pane, windowIds, activeWindowId };

    const insertionIndex = beforeWindowId
      ? windowIds.indexOf(beforeWindowId)
      : windowIds.length;
    windowIds.splice(insertionIndex, 0, windowId);
    return {
      ...pane,
      windowIds,
      activeWindowId: targetWasSource ? pane.activeWindowId : windowId,
    };
  });
  return { ...layout, panes };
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
