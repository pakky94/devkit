// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceFixture } from './WorkspaceFixture';

function changes() {
  return within(screen.getByRole('navigation', { name: 'Changed files' }));
}

describe('workspace diff review', () => {
  afterEach(() => { cleanup(); vi.restoreAllMocks(); });

  it('shows workspace changes in a folder tree and displays the selected unified diff', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input));
      if (url.searchParams.has('file')) {
        return Response.json({ files: null, diff: '--- a/a.txt\n+++ b/a.txt\n@@ -1 +1 @@\n-removed\n+added' });
      }
      return Response.json({ files: [
        { path: 'src', staged: true, unstaged: false, untracked: false },
        { path: 'src/a.txt', staged: true, unstaged: true, untracked: false },
        { path: 'new.txt', staged: false, unstaged: false, untracked: true },
      ], diff: null });
    });
    render(<WorkspaceFixture />);
    fireEvent.click(screen.getByRole('button', { name: 'Changes' }));
    const folder = await changes().findByRole('button', { name: 'src' });
    expect(changes().getByRole('button', { name: 'src Staged' })).toBeTruthy();
    expect(folder.getAttribute('aria-expanded')).toBe('false');
    expect(folder.textContent).toContain('›');
    expect(changes().queryByRole('button', { name: /a\.txt/ })).toBeNull();
    fireEvent.click(folder);
    expect(folder.getAttribute('aria-expanded')).toBe('true');
    expect(folder.textContent).toContain('⌄');
    const changedFile = changes().getByRole('button', { name: /a\.txt/ });
    expect(within(changedFile).getByRole('img', { name: 'Staged' }).getAttribute('title')).toBe('Staged');
    expect(within(changedFile).getByRole('img', { name: 'Unstaged' }).getAttribute('title')).toBe('Unstaged');
    expect(changes().getByRole('img', { name: 'Untracked' }).getAttribute('title')).toBe('Untracked');
    expect(screen.queryByRole('button', { name: 'Close diff for src/a.txt' })).toBeNull();
    fireEvent.click(changedFile);
    const diffTabId = screen.getByRole('button', { name: 'Diff: src/a.txt' }).id;
    expect((await screen.findByText('+added')).classList.contains('diff-added')).toBe(true);
    expect(screen.getByText('-removed').classList.contains('diff-removed')).toBe(true);
    const diffPreview = screen.getByLabelText('Unified diff');
    expect(diffPreview.classList.contains('wrap-lines')).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: 'Wrap lines' }));
    expect(diffPreview.classList.contains('wrap-lines')).toBe(true);
    expect(screen.getByRole('button', { name: 'Wrap lines' }).getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(changes().getByRole('button', { name: /new\.txt/ }));
    await waitFor(() => expect(fetchMock.mock.calls.filter(([input]) => String(input).includes('workspace-diff'))).toHaveLength(3));
    expect(screen.getByRole('button', { name: 'Close diff for new.txt' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Diff: new.txt' })).toHaveProperty('id', diffTabId);
    expect(screen.queryByRole('button', { name: 'Close diff for src/a.txt' })).toBeNull();
    expect(screen.getByRole('button', { name: 'Wrap lines' }).getAttribute('aria-pressed')).toBe('true');
  });

  it('does not let an older selected-file request overwrite the latest selection', async () => {
    let resolveA!: (response: Response) => void;
    let resolveB!: (response: Response) => void;
    vi.spyOn(globalThis, 'fetch').mockImplementation(input => {
      const url = new URL(String(input));
      const file = url.searchParams.get('file');
      if (!file) return Promise.resolve(Response.json({ files: [
        { path: 'a.txt', staged: false, unstaged: true, untracked: false },
        { path: 'b.txt', staged: false, unstaged: true, untracked: false },
      ], diff: null }));
      return new Promise(resolve => {
        if (file === 'a.txt') resolveA = resolve;
        else resolveB = resolve;
      });
    });

    render(<WorkspaceFixture />);
    fireEvent.click(screen.getByRole('button', { name: 'Changes' }));
    fireEvent.click(await changes().findByRole('button', { name: /a\.txt/ }));
    fireEvent.click(changes().getByRole('button', { name: /b\.txt/ }));
    await waitFor(() => expect(resolveA).toBeTypeOf('function'));
    await waitFor(() => expect(resolveB).toBeTypeOf('function'));
    resolveB(Response.json({ files: null, diff: 'diff for B' }));
    await screen.findByText('diff for B');
    resolveA(Response.json({ files: null, diff: 'stale diff for A' }));
    await waitFor(() => expect(screen.getAllByLabelText('Unified diff').at(-1)?.textContent).toBe('diff for B'));
  });
});

