// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useRef } from 'react';
import { expect, it, vi } from 'vitest';
import { WorkspaceWindows } from '../src/WorkspaceWindows';
import { createWorkspaceDraftSession } from '../src/api';
import type { FileEditorHandle } from '../src/WorkspaceFileEditor';
import { useWorkspaceLayout } from '../src/useWorkspaceLayout';
import { createEmptyWorkspaceLayout, openSessionInPane } from '../src/workspaceLayout';

it.each([false, true])('keeps drafts local and resolves a lost send acknowledgement (command: %s)', async command => {
  const create = vi.fn(async (directory: string, id: string) => ({ id, directory, title: 'Started session', status: 'idle' }));
  const opened = vi.fn();
  const writes: unknown[] = [];
  const actions: { path: string; body: unknown }[] = [];
  const acceptedMessages = new Set<string>();
  const reloadSession = { id: 'ses_other_browser', directory: '/repo', title: 'Other browser session', status: 'idle' };
  let savedLayout = createEmptyWorkspaceLayout();
  vi.stubGlobal('WebSocket', class { close() {} });
  const fetch = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = new URL(String(input), location.href);
    if (url.pathname.endsWith('/workspace-layout')) {
      if (init?.method !== 'PUT') return Response.json(url.searchParams.get('workspacePath') === '/repo'
        ? savedLayout : createEmptyWorkspaceLayout());
      writes.push(JSON.parse(String(init.body)));
    } else if (url.pathname.endsWith('/workspace-files')) {
      return Response.json({ entries: [] });
    } else if (url.pathname.endsWith('/workspace-composer-options')) {
      expect(url.searchParams.get('workspacePath')).toBe('/repo');
      return Response.json({
        models: [{ id: 'vendor/model', providerId: 'vendor', name: 'Test model', variants: ['high'] }],
        agents: [{ id: 'plan', name: 'Plan' }],
        completionRules: [{ trigger: '/', position: 'start', suffix: ' ' }],
      });
    } else if (url.pathname.endsWith('/workspace-composer-suggestions')) {
      expect(url.searchParams.get('workspacePath')).toBe('/repo');
      expect(url.searchParams.get('trigger')).toBe('/');
      return Response.json([{ name: 'review', insertText: '/review', kind: 'Command' }]);
    } else {
      actions.push({ path: url.pathname, body: JSON.parse(String(init?.body)) });
      if (url.pathname.endsWith('/prompt')) {
        const { messageId } = actions.at(-1)!.body as { messageId: string };
        expect(messageId).toMatch(/^msg_/);
        const alreadyAccepted = acceptedMessages.has(messageId);
        acceptedMessages.add(messageId);
        if (!alreadyAccepted) throw new Error('Connection lost after acceptance');
      }
    }
    return new Response(null, { status: 204 });
  });

  function Workspace({ path }: { path: string }) {
    const { layout, layoutError, setLayout } = useWorkspaceLayout(path);
    const fileBrowser = useRef<FileEditorHandle>(null);
    return <WorkspaceWindows workspacePath={path} layout={layout} layoutError={layoutError} setLayout={setLayout}
      connection={{ snapshot: null, message: '' }} sessions={[]} selectedSessionId={null} onOpenSession={opened}
      terminalCwd={null} onClearTerminal={() => {}} onCreateSession={create} fileBrowser={fileBrowser}
      canReviewChanges={false} />;
  }

  const view = render(<Workspace path="/repo" />);
  try {
    const newSession = await screen.findByRole('button', { name: 'New session' });
    fireEvent.click(newSession);
    fireEvent.click(screen.getByRole('button', { name: 'Close Draft session' }));
    fireEvent.click(newSession);

    await screen.findByRole('option', { name: 'Test model' });
    fireEvent.change(screen.getByLabelText('Session model'), { target: { value: '["vendor","vendor/model"]' } });
    fireEvent.change(screen.getByLabelText('Thinking level'), { target: { value: 'high' } });
    fireEvent.change(screen.getByLabelText('Session agent'), { target: { value: 'plan' } });
    const prompt = screen.getByRole('textbox');
    fireEvent.change(prompt, { target: { value: '/rev' } });
    fireEvent.click(await screen.findByRole('option', { name: /\/review/ }));
    const text = command ? '/review app.ts' : 'Review app.ts';
    fireEvent.change(prompt, { target: { value: text } });
    fireEvent.change(view.container.querySelector('input[type=file]')!, {
      target: { files: [new File(['test'], 'notes.txt', { type: 'text/plain' })] },
    });
    await screen.findByRole('button', { name: 'Remove notes.txt' });
    expect(create).not.toHaveBeenCalled();
    expect(actions).toEqual([]);
    expect(writes).toEqual([]);

    view.rerender(<Workspace path="/other" />);
    await screen.findByText('Empty pane');
    savedLayout = openSessionInPane(savedLayout, 'pane-1', reloadSession);
    view.rerender(<Workspace path="/repo" />);
    expect((await screen.findByRole<HTMLTextAreaElement>('textbox')).value).toBe(text);
    expect(screen.getByRole('button', { name: reloadSession.title })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Remove notes.txt' })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Send' }));
    expect((await screen.findByRole('alert')).textContent).toBe('Connection lost after acceptance');
    expect(screen.getByRole<HTMLTextAreaElement>('textbox').value).toBe(text);
    expect(opened).not.toHaveBeenCalled();
    expect(writes).toEqual([]);

    const send = screen.getByRole<HTMLButtonElement>('button', { name: 'Send' });
    expect(send.disabled).toBe(command);
    fireEvent.click(command ? screen.getByRole('button', { name: 'Open session' }) : send);
    await screen.findByRole('button', { name: 'Started session' });
    const id = create.mock.calls[0]![1];
    expect(create.mock.calls).toEqual([['/repo', id]]);
    expect(opened).toHaveBeenCalledExactlyOnceWith(id);
    const submission = {
      path: `/remote/v1/sessions/${id}/prompt`,
      body: { text, messageId: `msg_${id}`, files: [{ name: 'notes.txt', uri: 'data:text/plain;base64,dGVzdA==' }] },
    };
    expect(actions).toEqual([
      { path: `/remote/v1/sessions/${id}/model`, body: { id: 'vendor/model', providerId: 'vendor', variant: 'high' } },
      { path: `/remote/v1/sessions/${id}/agent`, body: { agent: 'plan' } },
      submission,
      ...(command ? [] : [submission]),
    ]);
    expect(acceptedMessages).toEqual(new Set([`msg_${id}`]));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]).toMatchObject({
      workspacePath: '/repo',
      windows: [{ sessionId: reloadSession.id }, { kind: 'session', sessionId: id, explicitlyOpened: true }],
      panes: [{ windowIds: [`session:${reloadSession.id}`, `session:${id}`], activeWindowId: `session:${id}` }],
    });
    expect(JSON.stringify(writes[0])).not.toContain('notes.txt');
    if (command) {
      fireEvent.click(screen.getByRole('button', { name: 'Draft session' }));
      expect(screen.getByRole<HTMLTextAreaElement>('textbox').value).toBe(text);
      expect(screen.getByRole('button', { name: 'Remove notes.txt' })).toBeTruthy();
      fireEvent.click(screen.getByRole('button', { name: 'Edit draft after checking' }));
      expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Send' }).disabled).toBe(false);
    }
  } finally {
    view.unmount();
    fetch.mockRestore();
    vi.unstubAllGlobals();
  }
});

it('does not fall back to eager session creation against an older host', async () => {
  const fetch = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 404 }));
  try {
    await expect(createWorkspaceDraftSession('/repo', 'ses_draft498813bdced84d3f840da909174a4d11'))
      .rejects.toThrow('Could not create draft session (404)');
    expect(fetch).toHaveBeenCalledExactlyOnceWith('/remote/v1/workspace-draft-session', expect.objectContaining({ method: 'POST' }));
  } finally { fetch.mockRestore(); }
});
