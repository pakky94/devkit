// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceFileBrowser } from '../src/WorkspaceFileBrowser';

describe('workspace file browser', () => {
  afterEach(() => { cleanup(); vi.restoreAllMocks(); });

  it('browses, opens, edits, saves, and reports errors', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'notes', isDirectory: true, readable: false }, { name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.pathname.endsWith('workspace-file') && url.searchParams.has('file')) return Response.json({ content: 'hello' });
      return new Response(null, { status: 204 });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" onClose={() => undefined} />);
    fireEvent.click(await screen.findByText('notes/'));
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents') as HTMLTextAreaElement;
    await waitFor(() => expect(editor.value).toBe('hello'));
    fireEvent.change(editor, { target: { value: 'edited' } });
    fireEvent.click(screen.getByText('Save'));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(4));
    expect(JSON.parse(String(fetchMock.mock.calls[3][1]?.body)).content).toBe('edited');

    vi.restoreAllMocks();
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify({ error: 'Denied' }), { status: 403 }));
    fireEvent.click(screen.getByText('Up'));
    expect((await screen.findByRole('alert')).textContent).toContain('Denied');
  });

  it('requires an explicit save, discard, or cancel before leaving dirty content', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    const onClose = vi.fn();
    render(<WorkspaceFileBrowser workspacePath="/repo" onClose={onClose} />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'modified' } });
    fireEvent.click(screen.getByText('Back to workspace'));
    expect(await screen.findByRole('dialog')).toBeTruthy();
    expect(onClose).not.toHaveBeenCalled();
    fireEvent.click(screen.getByText('Cancel'));
    expect(onClose).not.toHaveBeenCalled();
    fireEvent.click(screen.getByText('Back to workspace'));
    fireEvent.click(within(screen.getByRole('dialog')).getByText('Save'));
    await waitFor(() => expect(onClose).toHaveBeenCalledOnce());
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(true);
  });

  it('guards workspace changes and keeps the old workspace on cancel', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    const onCancelWorkspaceChange = vi.fn();
    const props = { workspacePath: '/one', onClose: () => undefined, onCancelWorkspaceChange };
    const view = render(<WorkspaceFileBrowser {...props} />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'edited once' } });

    view.rerender(<WorkspaceFileBrowser {...props} workspacePath="/two" />);
    expect(await screen.findByRole('dialog')).toBeTruthy();
    fireEvent.click(screen.getByText('Cancel'));
    expect(onCancelWorkspaceChange).toHaveBeenCalledWith('/one');
    expect(screen.getByText('/one').textContent).toBe('/one');

    view.rerender(<WorkspaceFileBrowser {...props} />);
    view.rerender(<WorkspaceFileBrowser {...props} workspacePath="/two" />);
    fireEvent.click(await screen.findByText('Discard'));
    await waitFor(() => expect(screen.getByText('/two').textContent).toBe('/two'));
    expect(fetchMock.mock.calls.some(([input]) => new URL(String(input), 'http://localhost').searchParams.get('workspacePath') === '/two')).toBe(true);

    fireEvent.click(await screen.findByText('a.txt'));
    const secondEditor = await screen.findByLabelText('File contents');
    fireEvent.change(secondEditor, { target: { value: 'edited twice' } });
    view.rerender(<WorkspaceFileBrowser {...props} workspacePath="/three" />);
    fireEvent.click(await within(screen.getByRole('dialog')).findByText('Save'));
    await waitFor(() => expect(fetchMock.mock.calls.some(([, init]) =>
      init?.method === 'PUT' && JSON.parse(String(init.body)).workspacePath === '/two')).toBe(true));
    await waitFor(() => expect(screen.getByText('/three').textContent).toBe('/three'));
  });
});
