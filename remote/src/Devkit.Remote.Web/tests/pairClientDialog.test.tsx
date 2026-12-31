// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { PairClientDialog } from '../src/PairClientDialog';

afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

describe('host client pairing dialog', () => {
  it('generates and shows a one-time code and host fingerprint', async () => {
    const fetcher = vi.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => ({
        code: 'one-use-code',
        expiresAt: '2026-12-28T12:05:00Z',
        hostFingerprint: 'A'.repeat(64),
      }),
    } as Response));
    vi.stubGlobal('fetch', fetcher);
    render(<PairClientDialog onClose={() => undefined} />);

    fireEvent.click(screen.getByRole('button', { name: 'Generate pairing code' }));

    expect(await screen.findByText('one-use-code')).toBeTruthy();
    expect(screen.getByText('A'.repeat(64))).toBeTruthy();
    expect(fetcher).toHaveBeenCalledWith('/remote/v1/pairing-codes', { method: 'POST' });
  });

  it('shows a configuration error without exposing a code', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => ({
      ok: false,
      status: 503,
      json: async () => ({ detail: 'Configure a TLS certificate first.' }),
    } as Response)));
    render(<PairClientDialog onClose={() => undefined} />);

    fireEvent.click(screen.getByRole('button', { name: 'Generate pairing code' }));

    expect((await screen.findByRole('alert')).textContent).toContain('Configure a TLS certificate first.');
    expect(screen.queryByText('one-use-code')).toBeNull();
  });
});
