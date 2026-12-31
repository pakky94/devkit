// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SessionComposer } from '../src/SessionComposer';
import type { SessionEntry, SessionComposerOptions } from '../src/types';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('session composer settings and usage', () => {
  it('adds a pasted screenshot and sends it as an OpenCode file part', async () => {
    let promptBody: Record<string, unknown> | undefined;
    vi.stubGlobal('FileReader', class {
      result: string | null = null;
      onload: (() => void) | null = null;
      onerror: (() => void) | null = null;
      readAsDataURL() { this.result = 'data:image/png;base64,AAAA'; this.onload?.(); }
    });
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/prompt')) promptBody = JSON.parse(String(init?.body));
      return { ok: true, status: 200, json: async () => ({ models: [], agents: [] }) } as Response;
    }));
    render(<SessionComposer session={{ id: 'ses_image', title: 'Image', directory: '/repo', status: 'idle', model: null, agent: null }} />);
    const textarea = screen.getByRole('textbox');
    const screenshot = new File(['pixels'], 'shot.png', { type: 'image/png' });
    fireEvent.paste(textarea, { clipboardData: {
      files: [],
      items: [{ kind: 'file', type: 'image/png', getAsFile: () => screenshot }],
    } });
    expect(await screen.findByText('shot.png')).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Preview shot.png' }).querySelector('img') as HTMLImageElement).src).toContain('data:image/png;base64,AAAA');
    fireEvent.click(screen.getByRole('button', { name: 'Preview shot.png' }));
    expect(screen.getByRole('dialog', { name: 'Image preview: shot.png' })).toBeTruthy();
    expect((screen.getByRole('dialog', { name: 'Image preview: shot.png' }).querySelector('img') as HTMLImageElement).src).toContain('data:image/png;base64,AAAA');
    fireEvent.keyDown(window, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Image preview: shot.png' })).toBeNull());
    fireEvent.click(screen.getByRole('button', { name: /Send/ }));
    await waitFor(() => expect(promptBody?.files).toEqual([{ uri: 'data:image/png;base64,AAAA', name: 'shot.png' }]));
  });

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
    const usage = document.getElementById(usageButton.getAttribute('popovertarget')!);
    expect(usage?.getAttribute('popover')).toBe('auto');
    expect(screen.getByText(/Cache read .* · write 500/)).toBeTruthy();
    const closeUsage = usage?.querySelector('[aria-label="Close usage details"]');
    expect(closeUsage?.getAttribute('popovertarget')).toBe(usage?.id);
    expect(closeUsage?.getAttribute('popovertargetaction')).toBe('hide');

    fireEvent.change(screen.getByLabelText('Thinking level'), { target: { value: 'high' } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/model') && JSON.stringify(call.body).includes('"variant":"high"'))).toBe(true));
    fireEvent.change(screen.getByLabelText('Session model'), { target: { value: JSON.stringify(['vendor', 'vendor/model-b']) } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/model') && JSON.stringify(call.body).includes('vendor/model-b'))).toBe(true));
    fireEvent.change(screen.getByLabelText('Session agent'), { target: { value: 'plan' } });
    await waitFor(() => expect(calls.some(call => call.url.endsWith('/agent') && JSON.stringify(call.body).includes('plan'))).toBe(true));
  });
});

describe('composer suggestions', () => {
  const session: SessionEntry = {
    id: 'ses_completion', title: 'Completion', directory: '/repo', status: 'idle',
    completionRules: [{ trigger: '/', position: 'start', suffix: ' ' }, { trigger: '@', position: 'word', suffix: ' ' }],
  };

  it('filters a session catalog locally and inserts with the keyboard without sending', async () => {
    const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('/composer-suggestions')) {
        expect(url.pathname).toContain('/sessions/ses_completion/');
        expect(url.searchParams.get('trigger')).toBe('/');
        return Response.json([
          { name: 'review', insertText: '/review', kind: 'Command', description: 'Review changes' },
          { name: 'redo', insertText: '/redo', kind: 'Command' },
          { name: 'init', insertText: '/init', kind: 'Command' },
        ]);
      }
      if (init?.method === 'POST') return new Response(null, { status: 204 });
      return Response.json({ models: [], agents: [] });
    });
    vi.stubGlobal('fetch', fetch);
    render(<SessionComposer session={session} />);
    const input = screen.getByRole<HTMLTextAreaElement>('textbox');
    input.focus();

    fireEvent.change(input, { target: { value: '/' } });
    await screen.findByRole('option', { name: /Review changes/ });
    const list = within(screen.getByRole('listbox', { name: 'Prompt suggestions' }));
    expect(list.getAllByRole('option')).toHaveLength(3);
    fireEvent.change(input, { target: { value: '/rvw' } });
    expect(list.getAllByRole('option')).toHaveLength(1);
    expect(screen.getByRole('option', { name: /Review changes/ }).getAttribute('aria-selected')).toBe('true');
    fireEvent.change(input, { target: { value: '/changes' } });
    expect(list.getAllByRole('option')).toHaveLength(1);
    expect(screen.getByRole('option', { name: /Review changes/ })).toBeTruthy();
    fireEvent.change(input, { target: { value: '/re' } });
    expect(screen.queryByRole('option', { name: /init/ })).toBeNull();
    expect(fetch.mock.calls.filter(([url]) => String(url).includes('composer-suggestions'))).toHaveLength(1);
    fireEvent.keyDown(input, { key: 'ArrowDown' });
    fireEvent.keyDown(input, { key: 'Tab' });
    expect(input.value).toBe('/review ');
    expect(fetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false);

    fireEvent.change(input, { target: { value: '/review src/app.ts' } });
    fireEvent.keyDown(input, { key: 'Enter' });
    await waitFor(() => expect(fetch.mock.calls.find(([, init]) => init?.method === 'POST')?.[1]?.body)
      .toBe(JSON.stringify({ text: '/review src/app.ts', files: [] })));
  });

  it('uses the provider trigger for mixed suggestions and replaces only the inline token', async () => {
    const fetch = vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('/composer-suggestions')) {
        expect(url.searchParams.get('trigger')).toBe('!');
        return Response.json([
          { name: 'Team Release', insertText: '!release', kind: 'Skill' },
          { name: 'restart', insertText: '!restart', kind: 'Command' },
        ]);
      }
      return Response.json({ models: [], agents: [] });
    });
    vi.stubGlobal('fetch', fetch);
    render(<SessionComposer session={{ ...session, completionRules: [{ trigger: '!', position: 'word', suffix: ' ' }] }} />);
    const input = screen.getByRole<HTMLTextAreaElement>('textbox');
    input.focus();
    fireEvent.change(input, { target: { value: 'Use @re' } });
    expect(screen.queryByRole('listbox')).toBeNull();
    fireEvent.change(input, { target: { value: 'Use !re here', selectionStart: 7, selectionEnd: 7 } });
    await screen.findByRole('option', { name: /Team Release/ });
    fireEvent.keyDown(input, { key: 'Escape' });
    expect(screen.queryByRole('listbox')).toBeNull();
    expect(input.value).toBe('Use !re here');

    fireEvent.change(input, { target: { value: 'Use !rel here', selectionStart: 8, selectionEnd: 8 } });
    fireEvent.click(await screen.findByRole('option', { name: /Team Release/ }));
    expect(input.value).toBe('Use !release here');
    expect(input.selectionStart).toBe('Use !release '.length);
    expect(fetch.mock.calls.filter(([url]) => String(url).includes('composer-suggestions'))).toHaveLength(2);
  });
});
