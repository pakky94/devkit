import { describe, expect, it } from 'vitest';
import {
  closeWorkspaceWindow,
  createEmptyWorkspaceLayout,
  MAX_WORKSPACE_TABS,
  mergeWorkspacePanes,
  moveWorkspaceWindow,
  removeImplicitSessionWindows,
  openDraftInPane,
  openSessionInPane,
  openTerminalInPane,
  openWorkspaceFile,
  persistedWorkspaceLayout,
  promoteDraft,
  restoreBrowserTabs,
  restoreWorkspaceTools,
  splitWorkspace,
} from '../src/workspaceLayout';
import type { SessionEntry } from '../src/types';

const session: SessionEntry = {
  id: 'ses_one',
  title: 'First session',
  directory: '/repo',
  status: 'idle',
};

describe('workspace layout operations', () => {
  it('saves a newly-created workspace session as an explicitly-opened active tab', () => {
    const created = { ...session, id: 'ses_created', title: 'Untitled session' };

    const layout = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', created);

    expect(layout.windows).toEqual([expect.objectContaining({
      id: 'session:ses_created',
      sessionId: 'ses_created',
      explicitlyOpened: true,
    })]);
    expect(layout.panes[0]?.activeWindowId).toBe('session:ses_created');
  });

  it('opens sessions in a pane and moves existing tabs rather than duplicating them', () => {
    const empty = createEmptyWorkspaceLayout();
    const opened = openSessionInPane(empty, 'pane-1', session);
    const split = splitWorkspace(opened, 'horizontal');
    const moved = openSessionInPane(split, 'pane-2', session);

    expect(moved.windows).toHaveLength(1);
    expect(moved.panes[0]?.windowIds).toEqual([]);
    expect(moved.panes[1]?.windowIds).toEqual(['session:ses_one']);
    expect(moved.panes[1]?.activeWindowId).toBe('session:ses_one');
  });

  it('keeps closed sessions suppressed from automatic reopening', () => {
    const withSession = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', session);

    const closed = closeWorkspaceWindow(withSession, 'session:ses_one');

    expect(closed.windows).toEqual([]);
    expect(closed.panes[0]?.activeWindowId).toBeNull();
    expect(closed.closedSessionIds).toEqual(['ses_one']);
  });

  it('removes legacy auto-discovered sessions but keeps explicitly opened sessions and terminals', () => {
    const explicit = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', session);
    const legacy = {
      ...explicit,
      windows: [
        ...explicit.windows,
        { id: 'session:ses_legacy', kind: 'session' as const, sessionId: 'ses_legacy', shellId: null, title: 'Old auto-tab' },
        { id: 'terminal:one', kind: 'terminal' as const, sessionId: null, shellId: null, title: 'Terminal' },
      ],
      panes: [{
        id: 'pane-1',
        windowIds: ['session:ses_one', 'session:ses_legacy', 'terminal:one'],
        activeWindowId: 'session:ses_legacy',
      }],
    };

    const migrated = removeImplicitSessionWindows(legacy);

    expect(migrated.windows.map(window => window.id)).toEqual(['session:ses_one', 'terminal:one']);
    expect(migrated.panes[0]?.windowIds).toEqual(['session:ses_one', 'terminal:one']);
    expect(migrated.panes[0]?.activeWindowId).toBe('terminal:one');
  });

  it('creates terminal tabs and merges both panes without losing tab order', () => {
    const withSession = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', session);
    const split = splitWorkspace(withSession, 'vertical');
    const withTerminal = openTerminalInPane(split, 'pane-2', 'terminal:one');

    const merged = mergeWorkspacePanes(withTerminal);

    expect(merged.splitDirection).toBeNull();
    expect(merged.panes).toEqual([{
      id: 'pane-1',
      windowIds: ['session:ses_one', 'terminal:one'],
      activeWindowId: 'terminal:one',
    }]);
  });

  it('reorders tabs and moves a tab between split panes', () => {
    const first = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', session);
    const second = openSessionInPane(first, 'pane-1', {
      ...session,
      id: 'ses_two',
      title: 'Second session',
    });
    const split = splitWorkspace(second, 'horizontal');

    const reordered = moveWorkspaceWindow(split, 'session:ses_two', 'pane-1', 'session:ses_one');
    expect(reordered.panes[0]?.windowIds).toEqual(['session:ses_two', 'session:ses_one']);
    expect(reordered.panes[0]?.activeWindowId).toBe('session:ses_two');

    const moved = moveWorkspaceWindow(reordered, 'session:ses_one', 'pane-2');
    expect(moved.panes[0]?.windowIds).toEqual(['session:ses_two']);
    expect(moved.panes[0]?.activeWindowId).toBe('session:ses_two');
    expect(moved.panes[1]?.windowIds).toEqual(['session:ses_one']);
    expect(moved.panes[1]?.activeWindowId).toBe('session:ses_one');
  });

  it('does not add a third pane', () => {
    const split = splitWorkspace(createEmptyWorkspaceLayout(), 'horizontal');

    expect(splitWorkspace(split, 'vertical')).toBe(split);
  });

  it('reuses one editor and one diff tab without moving either to a new pane', () => {
    const split = splitWorkspace(createEmptyWorkspaceLayout(), 'horizontal');
    let layout = openWorkspaceFile(split, 'pane-1', 'files', 'a/file.ts', 'file-tab');
    layout = openWorkspaceFile(layout, 'pane-2', 'changes', 'a/file.ts', 'diff-tab');
    layout = openWorkspaceFile(layout, 'pane-2', 'files', 'b/file.ts', 'other-tab');
    layout = moveWorkspaceWindow(layout, 'file-tab', 'pane-2', 'diff-tab');
    layout = openWorkspaceFile(layout, 'pane-1', 'changes', 'c/file.ts', 'duplicate-tab');

    expect(layout.windows.map(({ id, filePath }) => [id, filePath])).toEqual([['file-tab', 'b/file.ts'], ['diff-tab', 'c/file.ts']]);
    expect(layout.panes[0]?.windowIds).toEqual([]);
    expect(layout.panes[1]?.windowIds).toEqual(['file-tab', 'diff-tab']);
    expect(layout.panes[1]?.activeWindowId).toBe('diff-tab');
  });

  it('prefers the active editor and the last opened diff when restoring a layout with duplicate tools', () => {
    let layout = openWorkspaceFile(createEmptyWorkspaceLayout(), 'pane-1', 'files', 'a.ts', 'file-tab');
    layout = openWorkspaceFile(layout, 'pane-1', 'changes', 'a.ts', 'diff-tab');
    const [editor, diff] = layout.windows;
    const restored = restoreWorkspaceTools({
      ...layout,
      windows: [...layout.windows, { ...editor, id: 'later-editor', filePath: 'b.ts' }, { ...diff, id: 'later-diff', filePath: 'b.ts' }],
      panes: [{ id: 'pane-1', windowIds: ['file-tab', 'diff-tab', 'later-editor', 'later-diff'], activeWindowId: 'file-tab' }],
    });
    expect(restored.windows.map(window => window.id)).toEqual(['file-tab', 'later-diff']);
    expect(restored.panes[0]).toMatchObject({ windowIds: ['file-tab', 'later-diff'], activeWindowId: 'file-tab' });
  });

  it('refuses a new tab at the host limit but still activates existing tabs', () => {
    let layout = openWorkspaceFile(createEmptyWorkspaceLayout(), 'pane-1', 'files', '0.txt', 'file:0');
    for (let index = 1; index < MAX_WORKSPACE_TABS; index++) {
      layout = openTerminalInPane(layout, 'pane-1', `terminal:${index}`);
    }
    expect(openWorkspaceFile(layout, 'pane-1', 'changes', '0.txt', 'diff')).toBe(layout);
    expect(openTerminalInPane(layout, 'pane-1', 'terminal')).toBe(layout);
    expect(openSessionInPane(layout, 'pane-1', session)).toBe(layout);
    const replaced = openWorkspaceFile(layout, 'pane-1', 'files', '1.txt', 'unused');
    expect(replaced.panes[0].activeWindowId).toBe('file:0');
    expect(replaced.windows[0].filePath).toBe('1.txt');
    expect(replaced.windows).toHaveLength(MAX_WORKSPACE_TABS);

    const draft = openDraftInPane(createEmptyWorkspaceLayout(), 'pane-1', 'draft');
    const promoted = promoteDraft(restoreBrowserTabs(layout, draft, true), 'draft', session);
    expect(promoted.windows).toHaveLength(MAX_WORKSPACE_TABS + 1);
    expect(persistedWorkspaceLayout(promoted, layout, true)).toEqual(layout);
    const withRoom = closeWorkspaceWindow(promoted, 'file:0');
    expect(persistedWorkspaceLayout(withRoom, layout, true).windows.at(-1)?.sessionId).toBe(session.id);
  });
});
