// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { useRef, useState } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceFileBrowser } from '../src/WorkspaceFileBrowser';
import { WorkspaceWindows } from '../src/WorkspaceWindows';
import { createEmptyWorkspaceLayout } from '../src/workspaceLayout';
import type { FileBrowserHandle } from '../src/WorkspaceFileBrowser';
import type { WorkspaceLayout } from '../src/types';

describe('workspace file browser', () => {
  beforeEach(() => {
    // jsdom does not implement native dialog methods.
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
  });
  afterEach(() => {
    cleanup();
    delete (HTMLDialogElement.prototype as Partial<HTMLDialogElement>).showModal;
    vi.restoreAllMocks();
  });

  it('browses, opens, edits, saves, and reports errors', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [
        { name: 'notes', isDirectory: true, readable: false },
        { name: 'other', isDirectory: true, readable: false },
        { name: 'a.txt', isDirectory: false, readable: true },
      ] });
      if (url.pathname.endsWith('workspace-file') && url.searchParams.has('file')) return Response.json({ content: 'hello' });
      return new Response(null, { status: 204 });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" />);
    fireEvent.click(await screen.findByText('notes'));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(screen.getByRole('button', { name: 'Collapse notes' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Root' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Collapse notes' }));
    expect(screen.getByRole('button', { name: 'Expand notes' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Expand notes' }));
    expect(screen.getByRole('button', { name: 'Collapse notes' })).toBeTruthy();
    const fileButton = screen.getAllByText('a.txt')[0];
    fireEvent.click(fileButton);
    const editor = await screen.findByLabelText('File contents') as HTMLTextAreaElement;
    await waitFor(() => expect(editor.value).toBe('hello'));
    fireEvent.change(editor, { target: { value: 'edited' } });
    fireEvent.click(screen.getByText('Save'));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(4));
    expect(JSON.parse(String(fetchMock.mock.calls[3][1]?.body)).content).toBe('edited');

    vi.restoreAllMocks();
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify({ error: 'Denied' }), { status: 403 }));
    fireEvent.click(screen.getAllByText('other').at(-1)!);
    expect((await screen.findByRole('alert')).textContent).toContain('Denied');
  });

  it('opens a file directly from an expanded nested folder', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) {
        return Response.json({ entries: url.searchParams.get('directory') === 'src'
          ? [{ name: 'nested.txt', isDirectory: false, readable: true }]
          : [{ name: 'src', isDirectory: true, readable: false }] });
      }
      return Response.json({ content: 'nested file contents' });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" />);
    fireEvent.click(await screen.findByRole('button', { name: 'Expand src' }));
    fireEvent.click(await screen.findByText('nested.txt'));
    expect(await screen.findByLabelText('File contents')).toHaveProperty('value', 'nested file contents');
    const fileRequest = fetchMock.mock.calls.map(([input]) => new URL(String(input), 'http://localhost'))
      .find(url => url.pathname.endsWith('workspace-file'));
    expect(fileRequest?.searchParams.get('file')).toBe('src/nested.txt');
  });

  it('toggles line wrapping and Markdown preview without changing file contents', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [
        { name: 'README.md', isDirectory: false, readable: true },
        { name: 'plain.txt', isDirectory: false, readable: true },
      ] });
      return Response.json({ content: url.searchParams.get('file') === 'README.md' ? '# Hello\n\nA **preview**.' : '# this is plain text' });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" />);
    fireEvent.click(await screen.findByText('README.md'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.click(screen.getByRole('button', { name: 'Wrap lines' }));
    expect(editor.classList.contains('wrap-lines')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Preview Markdown' }));
    expect(await screen.findByRole('heading', { name: 'Hello' })).toBeTruthy();
    expect(screen.getByText('preview').tagName).toBe('STRONG');
    expect(screen.queryByRole('button', { name: 'Wrap lines' })).toBeNull();
    expect(screen.getByLabelText('Markdown preview').classList.contains('wrap-lines')).toBe(true);
    fireEvent.click(screen.getByText('plain.txt'));
    expect((await screen.findByLabelText('File contents') as HTMLTextAreaElement).value).toBe('# this is plain text');
    expect(screen.queryByLabelText('Markdown preview')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Preview Markdown' })).toBeNull();
    fireEvent.click(screen.getByText('README.md'));
    expect(await screen.findByRole('heading', { name: 'Hello' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Wrap lines' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Edit Markdown' }));
    expect((await screen.findByLabelText('File contents') as HTMLTextAreaElement).value).toBe('# Hello\n\nA **preview**.');
  });

  it('offers syntax highlighting for supported source files and can return to editing', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'main.ts', isDirectory: false, readable: true }] });
      return Response.json({ content: 'const answer: number = 42;' });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" />);
    fireEvent.click(await screen.findByText('main.ts'));
    const editor = await screen.findByLabelText('File contents') as HTMLTextAreaElement;
    await waitFor(() => expect(document.querySelector('.hljs-keyword')?.textContent).toBe('const'));
    fireEvent.change(editor, { target: { value: 'const changed: number = 17;' } });
    await waitFor(() => expect(document.querySelector('.hljs-keyword')?.textContent).toBe('const'));
    expect(editor.value).toBe('const changed: number = 17;');
  });

  it('opens C# files in the syntax-highlighted editor', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'Program.cs', isDirectory: false, readable: true }] });
      return Response.json({ content: 'public class Program { }' });
    });
    render(<WorkspaceFileBrowser workspacePath="/repo" />);
    fireEvent.click(await screen.findByText('Program.cs'));
    expect(await screen.findByLabelText('File contents')).toBeTruthy();
    await waitFor(() => expect(document.querySelector('.hljs-keyword')?.textContent).toBe('public'));
  });

  it('keeps dirty content across tab switches and guards closing the Files tab', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-diff')) return Response.json({ files: [] });
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    function Workspace() {
      const [layout, setLayout] = useState<WorkspaceLayout | null>(createEmptyWorkspaceLayout);
      const fileBrowser = useRef<FileBrowserHandle>(null);
      return <WorkspaceWindows workspacePath="/repo" layout={layout} setLayout={setLayout}
        connection={{ snapshot: null, message: '' }} sessions={[]} selectedSessionId={null} layoutError=""
        onOpenSession={() => undefined} terminalCwd={null} onClearTerminal={() => undefined}
        onCreateSession={async () => { throw new Error('Unexpected session creation'); }}
        fileBrowser={fileBrowser} canReviewChanges />;
    }
    render(<Workspace />);
    fireEvent.click(screen.getByRole('button', { name: 'Browse files' }));
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'modified' } });
    fireEvent.click(screen.getByRole('button', { name: 'Review changes' }));
    expect(await screen.findByText('Working tree is clean')).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Files' }));
    expect((screen.getByRole('textbox', { name: 'File contents' }) as HTMLTextAreaElement).value).toBe('modified');
    fireEvent.click(screen.getByRole('button', { name: 'Close Files' }));
    expect(await screen.findByRole('dialog')).toBeTruthy();
    fireEvent.click(screen.getByText('Cancel'));
    expect(screen.getByRole('button', { name: 'Files' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Close Files' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByText('Save'));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Files' })).toBeNull());
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(true);
  });

  it('guards workspace changes and keeps the old workspace on cancel', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    function WorkspaceSwitcher() {
      const fileBrowser = useRef<FileBrowserHandle>(null);
      const [path, setPath] = useState('/one');
      return <>
        <button onClick={() => fileBrowser.current?.navigate(() => setPath('/two'))}>Open two</button>
        <button onClick={() => fileBrowser.current?.navigate(() => setPath('/three'))}>Open three</button>
        <WorkspaceFileBrowser key={path} workspacePath={path} ref={fileBrowser} />
      </>;
    }
    render(<WorkspaceSwitcher />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'edited once' } });

    fireEvent.click(screen.getByText('Open two'));
    expect(await screen.findByRole('dialog')).toBeTruthy();
    fireEvent.click(screen.getByText('Cancel'));
    expect((screen.getByLabelText('File contents') as HTMLTextAreaElement).value).toBe('edited once');

    fireEvent.click(screen.getByText('Open two'));
    fireEvent.click(await screen.findByText('Discard'));
    await screen.findByText('a.txt');
    expect(fetchMock.mock.calls.some(([input]) => new URL(String(input)).searchParams.get('workspacePath') === '/two')).toBe(true);

    fireEvent.click(await screen.findByText('a.txt'));
    const secondEditor = await screen.findByLabelText('File contents');
    fireEvent.change(secondEditor, { target: { value: 'edited twice' } });
    fireEvent.click(screen.getByText('Open three'));
    fireEvent.click(await within(screen.getByRole('dialog')).findByText('Save'));
    await waitFor(() => expect(fetchMock.mock.calls.some(([, init]) =>
      init?.method === 'PUT' && JSON.parse(String(init.body)).workspacePath === '/two')).toBe(true));
    await waitFor(() => expect(fetchMock.mock.calls.some(([input]) => new URL(String(input), location.href).searchParams.get('workspacePath') === '/three')).toBe(true));
  });
});
