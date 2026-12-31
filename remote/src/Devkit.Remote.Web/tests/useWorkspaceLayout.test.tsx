// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { useWorkspaceLayout } from '../src/useWorkspaceLayout';
import { createEmptyWorkspaceLayout, moveWorkspaceWindow, openDraftInPane, openSessionInPane, openWorkspaceFile, promoteDraft, resizeWorkspaceSplit } from '../src/workspaceLayout';
import type { WorkspaceLayout } from '../src/types';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

it('debounces edits for their original workspace and serializes saves across switches', async () => {
  const stored = new Map<string, WorkspaceLayout>();
  const writes: Array<WorkspaceLayout & { workspacePath: string }> = [];
  let releaseFirstWrite!: () => void;
  const firstWrite = new Promise<void>(resolve => { releaseFirstWrite = resolve; });
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    if (init?.method !== 'PUT') {
      const path = new URL(String(input)).searchParams.get('workspacePath')!;
      return Response.json({ ...(stored.get(path) ?? createEmptyWorkspaceLayout()), supportsFileTabs: true });
    }

    const layout = JSON.parse(String(init.body)) as WorkspaceLayout & { workspacePath: string };
    writes.push(layout);
    if (writes.length === 1) await firstWrite;
    stored.set(layout.workspacePath, layout);
    return new Response(null, { status: 204 });
  });
  const { result, rerender } = renderHook(({ path }) => useWorkspaceLayout(path), { initialProps: { path: '/first' } });
  await waitFor(() => expect(result.current.layout).toBeTruthy());
  expect(writes).toEqual([]);

  act(() => {
    result.current.setLayout(current => openWorkspaceFile(current!, 'pane-1', 'files', 'src/example.ts', 'file-tab'));
    result.current.setLayout(current => resizeWorkspaceSplit(current!, 0.55));
    result.current.setLayout(current => resizeWorkspaceSplit(current!, 0.6));
  });
  rerender({ path: '/second' });
  expect(writes).toEqual([]);
  await waitFor(() => expect(writes).toHaveLength(1));
  expect(writes[0]).toMatchObject({ workspacePath: '/first', splitRatio: 0.6 });

  rerender({ path: '/first' });
  act(() => {
    result.current.setLayout(current => openWorkspaceFile(current!, 'pane-1', 'changes', 'src/example.ts', 'diff-tab'));
    result.current.setLayout(current => moveWorkspaceWindow(current!, 'diff-tab', 'pane-1', 'file-tab'));
  });
  rerender({ path: '/second' });
  await waitFor(() => expect(result.current.layout?.windows).toEqual([]));
  expect(writes.map(write => [write.workspacePath, write.panes[0]?.windowIds])).toEqual([['/first', ['file-tab']]]);
  rerender({ path: '/first' });
  expect(result.current.layout?.panes[0]?.windowIds).toEqual(['diff-tab', 'file-tab']);
  rerender({ path: '/second' });

  await act(async () => { releaseFirstWrite(); });
  await waitFor(() => expect(writes).toHaveLength(2));
  expect(writes.map(write => [write.workspacePath, write.panes[0]?.windowIds])).toEqual([
    ['/first', ['file-tab']],
    ['/first', ['diff-tab', 'file-tab']],
  ]);
  expect(result.current.layout?.windows).toEqual([]);
  rerender({ path: '/first' });
  await waitFor(() => expect(result.current.layout?.panes[0]?.windowIds).toEqual(['diff-tab', 'file-tab']));
  expect(result.current.layout?.windows.map(window => window.filePath)).toEqual(['src/example.ts', 'src/example.ts']);
  expect(writes).toHaveLength(2);
});

it('keeps unsaved layout edits across selection changes and retries a failed PUT', async () => {
  let writes = 0;
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (_, init) => {
    if (init?.method !== 'PUT') return Response.json({ ...createEmptyWorkspaceLayout(), supportsFileTabs: true });
    writes++;
    expect(JSON.parse(String(init.body)).panes[0].windowIds).toEqual(['file-tab']);
    return writes === 1
      ? Response.json({ error: 'Storage unavailable.' }, { status: 503 })
      : new Response(null, { status: 204 });
  });
  const { result, rerender } = renderHook(({ path }) => useWorkspaceLayout(path), { initialProps: { path: '/first' } });
  await waitFor(() => expect(result.current.layout).toBeTruthy());
  act(() => result.current.setLayout(current => openWorkspaceFile(current!, 'pane-1', 'files', 'example.ts', 'file-tab')));
  rerender({ path: '/second' });
  await waitFor(() => expect(result.current.layout?.windows).toEqual([]));
  expect(result.current.saveError).toBe('');

  rerender({ path: '/first' });
  expect(result.current.layout?.panes[0]?.windowIds).toEqual(['file-tab']);
  await waitFor(() => expect(result.current.saveError).toContain('Storage unavailable.'));
  act(() => result.current.retrySave());
  await waitFor(() => expect(result.current.saveError).toBe(''));
  expect(writes).toBe(2);
});

it('keeps file tabs in the browser when the host only supports the old layout format', async () => {
  const session = { id: 'ses_saved', directory: '/repo', title: 'Saved session', status: 'idle' };
  let stored = createEmptyWorkspaceLayout();
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    if (init?.method !== 'PUT') return Response.json(new URL(String(input)).searchParams.get('workspacePath') === '/repo'
      ? stored : createEmptyWorkspaceLayout());
    const updated = JSON.parse(String(init.body)) as WorkspaceLayout;
    if (updated.windows.some(window => window.filePath)) return Response.json({ error: 'Workspace layout is invalid.' }, { status: 400 });
    stored = updated;
    return new Response(null, { status: 204 });
  });
  const { result, rerender } = renderHook(({ path }) => useWorkspaceLayout(path), { initialProps: { path: '/repo' } });
  await waitFor(() => expect(result.current.supportsFileTabs).toBe(false));
  act(() => {
    result.current.setLayout(current => openSessionInPane(current!, 'pane-1', session));
    result.current.setLayout(current => openWorkspaceFile(current!, 'pane-1', 'files', 'example.ts', 'file-tab'));
  });
  await waitFor(() => expect(stored.panes[0]).toMatchObject({ windowIds: ['session:ses_saved'], activeWindowId: 'session:ses_saved' }));
  expect(result.current.layout?.panes[0].activeWindowId).toBe('file-tab');
  rerender({ path: '/other' });
  await waitFor(() => expect(result.current.layout?.windows).toEqual([]));
  rerender({ path: '/repo' });
  await waitFor(() => expect(result.current.layout?.panes[0]).toMatchObject({ windowIds: ['session:ses_saved', 'file-tab'], activeWindowId: 'file-tab' }));
  expect(fetchMock.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1);
});

it('promotes a draft onto the fresh host layout if a send finishes during workspace reload', async () => {
  const external = { id: 'ses_external', directory: '/repo', title: 'Saved by another client', status: 'idle' };
  const started = { id: 'ses_started', directory: '/repo', title: 'Started draft', status: 'running' };
  const stored = openSessionInPane(createEmptyWorkspaceLayout(), 'pane-1', external);
  const writes: WorkspaceLayout[] = [];
  let releaseReload!: () => void;
  const reload = new Promise<void>(resolve => { releaseReload = resolve; });
  let repoReads = 0;
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    if (init?.method === 'PUT') {
      writes.push(JSON.parse(String(init.body)));
      return new Response(null, { status: 204 });
    }
    if (new URL(String(input)).searchParams.get('workspacePath') === '/repo' && ++repoReads === 2) {
      await reload;
      return Response.json(stored);
    }
    return Response.json(createEmptyWorkspaceLayout());
  });
  const { result, rerender } = renderHook(({ path }) => useWorkspaceLayout(path), { initialProps: { path: '/repo' } });
  await waitFor(() => expect(result.current.layout).toBeTruthy());
  const setRepoLayout = result.current.setLayout;
  act(() => setRepoLayout(current => openDraftInPane(current!, 'pane-1', 'draft')));
  rerender({ path: '/other' });
  await waitFor(() => expect(result.current.layout?.windows).toEqual([]));
  rerender({ path: '/repo' });
  await waitFor(() => expect(repoReads).toBe(2));
  act(() => setRepoLayout(current => promoteDraft(current!, 'draft', started)));
  expect(result.current.layout).toBeNull();
  expect(writes).toEqual([]);
  await act(async () => { releaseReload(); });
  await waitFor(() => expect(writes).toHaveLength(1));
  expect(writes[0]?.panes[0]?.windowIds).toEqual(['session:ses_external', 'session:ses_started']);
});
