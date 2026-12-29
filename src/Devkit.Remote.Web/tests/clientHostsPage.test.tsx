// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ClientHostsPage, type RemoteHost } from '../src/ClientHostsPage';

afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

describe('client host enrollment', () => {
  it('submits the host address, one-time code, and certificate pin to the local agent', async () => {
    const calls: Array<{ url: string; init?: RequestInit }> = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      calls.push({ url, init });
      return {
        ok: true,
        status: 200,
        json: async () => url.endsWith('/pair')
          ? { id: 'host-1', name: 'Build host', address: 'https://build.example:5075' }
          : [],
      } as Response;
    }));
    const opened: RemoteHost[] = [];
    render(<ClientHostsPage onOpenHost={host => opened.push(host)} />);

    fireEvent.change(screen.getByLabelText('Host address'), { target: { value: 'https://build.example:5075' } });
    fireEvent.change(screen.getByLabelText(/Display name/), { target: { value: 'Build host' } });
    fireEvent.change(screen.getByLabelText('One-time pairing code'), { target: { value: 'single-use-code' } });
    fireEvent.change(screen.getByLabelText(/Host certificate SHA-256/), { target: { value: 'AA:'.repeat(31) + 'AA' } });
    fireEvent.click(screen.getByRole('button', { name: 'Verify and pair host' }));

    await waitFor(() => expect(opened).toHaveLength(1));
    const pair = calls.find(call => call.url.endsWith('/hosts/pair'));
    expect(pair?.init?.method).toBe('POST');
    expect(JSON.parse(String(pair?.init?.body))).toEqual({
      address: 'https://build.example:5075',
      name: 'Build host',
      code: 'single-use-code',
      hostFingerprint: 'A'.repeat(64),
    });
  });
});
