// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ResumeSessionDialog } from '../src/ResumeSessionDialog';

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('resume session dialog', () => {
  it('searches only in the selected workspace and opens an explicitly chosen session', async () => {
    const calls: string[] = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      calls.push(url);
      return {
        ok: true,
        status: 200,
        json: async () => ({
          sessions: [{ id: 'ses_resume', title: 'Release notes', directory: '/repo/work', status: 'idle' }],
          nextCursor: null,
        }),
      } as Response;
    }));
    const onResume = vi.fn();
    render(<ResumeSessionDialog workspacePath="/repo/work" onResume={onResume} onClose={vi.fn()} />);

    await screen.findByRole('button', { name: /Release notes/ });
    expect(calls[0]).toContain('workspacePath=%2Frepo%2Fwork');
    fireEvent.change(screen.getByRole('searchbox', { name: 'Search sessions in this folder' }), {
      target: { value: 'release' },
    });
    await waitFor(() => expect(calls.some(url => url.includes('search=release'))).toBe(true));
    fireEvent.click(screen.getByRole('button', { name: /Release notes/ }));

    expect(onResume).toHaveBeenCalledWith(expect.objectContaining({ id: 'ses_resume', directory: '/repo/work' }));
  });

  it('loads the next result page with the returned cursor', async () => {
    const calls: string[] = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      calls.push(url);
      const next = url.includes('cursor=');
      return {
        ok: true,
        status: 200,
        json: async () => next
          ? { sessions: [{ id: 'ses_two', title: 'Second page', directory: '/repo', status: 'idle' }], nextCursor: null }
          : { sessions: [{ id: 'ses_one', title: 'First page', directory: '/repo', status: 'idle' }], nextCursor: 'page-two' },
      } as Response;
    }));
    render(<ResumeSessionDialog workspacePath="/repo" onResume={vi.fn()} onClose={vi.fn()} />);

    await screen.findByRole('button', { name: /First page/ });
    fireEvent.click(screen.getByRole('button', { name: 'Load more' }));
    await screen.findByRole('button', { name: /Second page/ });

    expect(calls[1]).toContain('cursor=page-two');
    expect(screen.getByRole('button', { name: /First page/ })).toBeTruthy();
  });
});
