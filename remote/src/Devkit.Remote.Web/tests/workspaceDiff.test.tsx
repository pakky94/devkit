import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceDiff } from '../src/WorkspaceDiff';

describe('workspace diff review', () => {
  afterEach(() => { cleanup(); vi.restoreAllMocks(); });

  it('lists workspace changes and displays the selected unified diff', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input));
      if (url.searchParams.has('file')) {
        return Response.json({ files: null, diff: '--- a/a.txt\n+++ b/a.txt\n@@ -1 +1 @@\n-removed\n+added' });
      }
      return Response.json({ files: [
        { path: 'a.txt', staged: true, unstaged: false, untracked: false },
        { path: 'new.txt', staged: false, unstaged: false, untracked: true },
      ], diff: null });
    });
    render(<WorkspaceDiff workspacePath="/repo" />);
    expect(await screen.findByRole('button', { name: /a\.txt/ })).toBeTruthy();
    expect((await screen.findByText('+added')).classList.contains('diff-added')).toBe(true);
    expect(screen.getByText('-removed').classList.contains('diff-removed')).toBe(true);
    const diffPreview = screen.getByLabelText('Unified diff');
    expect(diffPreview.classList.contains('wrap-lines')).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: 'Wrap lines' }));
    expect(diffPreview.classList.contains('wrap-lines')).toBe(true);
    expect(screen.getByRole('button', { name: 'Wrap lines' }).getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(screen.getByRole('button', { name: /new\.txt/ }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(3));
    expect(screen.getByText('Untracked')).toBeTruthy();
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

    render(<WorkspaceDiff workspacePath="/repo" />);
    await screen.findByText('b.txt');
    fireEvent.click(screen.getByText('b.txt'));
    await waitFor(() => expect(resolveA).toBeTypeOf('function'));
    await waitFor(() => expect(resolveB).toBeTypeOf('function'));
    resolveB(Response.json({ files: null, diff: 'diff for B' }));
    await screen.findByText('diff for B');
    resolveA(Response.json({ files: null, diff: 'stale diff for A' }));
    await waitFor(() => expect(screen.getAllByLabelText('Unified diff').at(-1)?.textContent).toBe('diff for B'));
  });
});
// @vitest-environment jsdom

