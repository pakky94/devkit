import { describe, expect, it } from 'vitest';
import {
  closeWorkspaceWindow,
  createEmptyWorkspaceLayout,
  mergeWorkspacePanes,
  moveWorkspaceWindow,
  removeImplicitSessionWindows,
  openSessionInPane,
  openTerminalInPane,
  openWorkspaceTool,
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

  it('reuses workspace tool tabs and lets them move between panes', () => {
    const split = splitWorkspace(createEmptyWorkspaceLayout(), 'horizontal');
    let layout = openWorkspaceTool(split, 'pane-1', 'files');
    layout = openWorkspaceTool(layout, 'pane-2', 'changes');
    layout = moveWorkspaceWindow(layout, 'files', 'pane-2', 'changes');
    layout = openWorkspaceTool(layout, 'pane-1', 'changes');

    expect(layout.windows.map(window => window.kind)).toEqual(['files', 'changes']);
    expect(layout.panes[0]?.windowIds).toEqual([]);
    expect(layout.panes[1]?.windowIds).toEqual(['files', 'changes']);
    expect(layout.panes[1]?.activeWindowId).toBe('changes');
  });
});
