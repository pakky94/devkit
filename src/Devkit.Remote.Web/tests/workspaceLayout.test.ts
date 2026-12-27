import { describe, expect, it } from 'vitest';
import {
  closeWorkspaceWindow,
  createEmptyWorkspaceLayout,
  mergeWorkspacePanes,
  openSessionInPane,
  openTerminalInPane,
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

  it('does not add a third pane', () => {
    const split = splitWorkspace(createEmptyWorkspaceLayout(), 'horizontal');

    expect(splitWorkspace(split, 'vertical')).toBe(split);
  });
});
