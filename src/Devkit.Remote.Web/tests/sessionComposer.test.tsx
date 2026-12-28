// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SessionComposer } from '../src/SessionComposer';
import type { SessionEntry, SessionComposerOptions } from '../src/types';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('session composer settings and usage', () => {
  it.each([true, false])('updates model, agent, and thinking with explicit settings: %s', async (hasSettings) => {
    const options: SessionComposerOptions = {
      models: [
        { id: 'vendor/model-a', modelId: 'model-a', providerId: 'vendor', name: 'Model A', contextLimit: 100_000, variants: ['low', 'high'] },
        { id: 'vendor/model-b', modelId: 'model-b', providerId: 'vendor', name: 'Model B', contextLimit: 200_000, variants: [] },
      ],
      agents: [{ id: 'build', name: 'Build', mode: 'primary', description: null }, { id: 'plan', name: 'Plan', mode: 'primary', description: null }],
      defaultModel: { id: 'vendor/model-a', providerId: 'vendor' },
      defaultAgent: 'build',
    };
    const calls: Array<{ url: string; body: unknown }> = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (init?.method === 'POST') calls.push({ url, body: JSON.parse(String(init.body)) });
      return {
        ok: true,
        status: 200,
        json: async () => url.endsWith('/composer-options')
          ? options
          : { measured: 40_000, limit: 100_000, cacheInput: 18_000, cacheRead: 12_000, cacheWrite: 500 },
      } as Response;
    }));
    const session: SessionEntry = {
      id: 'ses_settings',
      title: 'Settings',
      directory: '/repo',
      status: 'idle',
      model: hasSettings ? { id: 'vendor/model-a', providerId: 'vendor', variant: 'low' } : null,
      agent: hasSettings ? 'build' : null,
    };
    render(<SessionComposer session={session} latestUsage={{ input: 20_000, output: 500, reasoning: 50, cacheRead: 10_000, cacheWrite: 300 }} />);

    await screen.findByRole('option', { name: 'Model B' });
    expect((screen.getByLabelText('Session model') as HTMLSelectElement).selectedOptions[0].text).toBe('Model A');
    expect((screen.getByLabelText('Session agent') as HTMLSelectElement).selectedOptions[0].text).toBe('Build');
    const usageButton = screen.getByRole('button', { name: 'Usage details' });
    expect(usageButton.textContent).toContain('40%');
    const usage = document.querySelector('dialog')!;
    // jsdom does not implement native dialog methods.
    usage.showModal = () => usage.setAttribute('open', '');
    usage.close = () => usage.removeAttribute('open');
    expect(screen.queryByRole('dialog')).toBeNull();
    fireEvent.click(usageButton);
    expect(screen.getByRole('dialog', { name: 'Usage details' })).toBe(usage);
    expect(screen.getByText(/Cache read .* · write 500/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Close usage details' }));
    expect(screen.queryByRole('dialog')).toBeNull();

    fireEvent.change(screen.getByLabelText('Thinking level'), { target: { value: 'high' } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/model') && JSON.stringify(call.body).includes('"variant":"high"'))).toBe(true));
    fireEvent.change(screen.getByLabelText('Session model'), { target: { value: JSON.stringify(['vendor', 'vendor/model-b']) } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/model') && JSON.stringify(call.body).includes('vendor/model-b'))).toBe(true));
    fireEvent.change(screen.getByLabelText('Session agent'), { target: { value: 'plan' } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/agent') && JSON.stringify(call.body).includes('plan'))).toBe(true));
  });
});
