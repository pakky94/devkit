// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { useRef, useState } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from '../src/App';
import type { FileEditorHandle } from '../src/WorkspaceFileEditor';
import { createEmptyWorkspaceLayout } from '../src/workspaceLayout';
import { WorkspaceFixture } from './WorkspaceFixture';

function files() {
  return within(screen.getByRole('complementary', { name: 'Files and changes sidebar' }));
}

describe('workspace file browser', () => {
  beforeEach(() => {
    // jsdom does not implement native dialog methods.
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
  });
  afterEach(() => {
    cleanup();
    delete (HTMLDialogElement.prototype as Partial<HTMLDialogElement>).showModal;
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    history.replaceState(null, '', '/');
  });

  it('browses, opens, edits, saves, and reports errors', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: url.searchParams.get('directory') ? [] : [
        { name: 'notes', isDirectory: true, readable: false },
        { name: 'other', isDirectory: true, readable: false },
        { name: 'a.txt', isDirectory: false, readable: true },
      ] });
      if (url.pathname.endsWith('workspace-file') && url.searchParams.has('file')) return Response.json({ content: 'hello' });
      return new Response(null, { status: 204 });
    });
    render(<WorkspaceFixture />);
    fireEvent.click(await screen.findByText('notes'));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(screen.getByRole('button', { name: 'Collapse notes' })).toBeTruthy();
    expect(screen.getByText('Root')).toBeTruthy();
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
        return Response.json({ entries: url.searchParams.get('directory') === 'constructor'
          ? [{ name: 'nested.txt', isDirectory: false, readable: true }]
          : [{ name: 'constructor', isDirectory: true, readable: false }] });
      }
      return Response.json({ content: 'nested file contents' });
    });
    render(<WorkspaceFixture />);
    fireEvent.click(await screen.findByRole('button', { name: 'Expand constructor' }));
    fireEvent.click(await screen.findByText('nested.txt'));
    expect(await screen.findByLabelText('File contents')).toHaveProperty('value', 'nested file contents');
    const fileRequest = fetchMock.mock.calls.map(([input]) => new URL(String(input), 'http://localhost'))
      .find(url => url.pathname.endsWith('workspace-file'));
    expect(fileRequest?.searchParams.get('file')).toBe('constructor/nested.txt');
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
    render(<WorkspaceFixture />);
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
    expect(await screen.findByRole('textbox', { name: 'File contents' })).toHaveProperty('value', '# this is plain text');
    expect(screen.queryByRole('button', { name: 'Preview Markdown' })).toBeNull();
    fireEvent.click(files().getByRole('button', { name: 'README.md' }));
    expect(screen.getAllByRole('button', { name: 'Close README.md' })).toHaveLength(1);
    expect(await screen.findByRole('heading', { name: 'Hello' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Wrap lines' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Edit Markdown' }));
    expect(screen.getByRole('textbox', { name: 'File contents' })).toHaveProperty('value', '# Hello\n\nA **preview**.');
  });

  it('offers syntax highlighting for supported source files and can return to editing', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'main.ts', isDirectory: false, readable: true }] });
      return Response.json({ content: 'const answer: number = 42;' });
    });
    render(<WorkspaceFixture />);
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
    render(<WorkspaceFixture />);
    fireEvent.click(await screen.findByText('Program.cs'));
    expect(await screen.findByLabelText('File contents')).toBeTruthy();
    await waitFor(() => expect(document.querySelector('.hljs-keyword')?.textContent).toBe('public'));
  });

  it('keeps the editor tab in its pane and guards replacing its dirty file', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = new URL(String(input), 'http://localhost');
      if (init?.method === 'PUT') return new Response(null, { status: 204 });
      if (url.pathname.endsWith('workspace-diff')) return Response.json(url.searchParams.has('file')
        ? { diff: 'a change' } : { files: [{ path: 'a.txt', unstaged: true }] });
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: ['a.txt', 'b.txt'].map(name => ({ name, isDirectory: false, readable: true })) });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    render(<WorkspaceFixture />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'modified' } });
    fireEvent.click(files().getByRole('button', { name: 'b.txt' }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByText('Cancel'));
    expect(screen.getByRole('textbox', { name: 'File contents' })).toHaveProperty('value', 'modified');
    fireEvent.click(screen.getByRole('button', { name: 'Changes' }));
    const changes = within(screen.getByRole('navigation', { name: 'Changed files' }));
    fireEvent.click(await changes.findByRole('button', { name: /a\.txt/ }));
    expect(await screen.findByText('a change')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Collapse files and changes sidebar' }));
    expect(screen.queryByRole('navigation', { name: 'Changed files' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Expand files and changes sidebar' }));
    expect(screen.getByRole('navigation', { name: 'Changed files' })).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
    const firstPane = within(screen.getByRole('region', { name: 'Workspace pane' }));
    const editorTab = firstPane.getByRole('button', { name: 'a.txt' });
    const editorTabId = editorTab.id;
    fireEvent.click(editorTab);
    expect((screen.getByRole('textbox', { name: 'File contents' }) as HTMLTextAreaElement).value).toBe('modified');
    fireEvent.click(screen.getByRole('button', { name: 'Split right' }));
    const secondPane = within(screen.getAllByRole('region', { name: 'Workspace pane' })[1]);
    const dataTransfer = { setData: vi.fn(), getData: () => '' };
    fireEvent.dragStart(editorTab.closest('[draggable]')!, { dataTransfer });
    fireEvent.drop(secondPane.getByText('Empty pane'), { dataTransfer });
    expect(secondPane.getByRole('textbox', { name: 'File contents' })).toBe(editor);
    fireEvent.click(files().getByRole('button', { name: 'Files' }));
    fireEvent.click(files().getByRole('button', { name: 'b.txt' }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByText('Save'));
    expect(await secondPane.findByRole('button', { name: 'b.txt' })).toHaveProperty('id', editorTabId);
    expect(await secondPane.findByRole('textbox', { name: 'File contents' })).toHaveProperty('value', 'original');
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Close a.txt' })).toBeNull());
    expect(screen.getByRole('button', { name: 'Close diff for a.txt' })).toBeTruthy();
    const write = fetchMock.mock.calls.find(([, init]) => init?.method === 'PUT');
    expect(JSON.parse(String(write?.[1]?.body))).toMatchObject({ file: 'a.txt', content: 'modified' });
  });

  it('guards workspace changes and keeps the old workspace on cancel', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), 'http://localhost');
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: ['a.txt', 'b.txt'].map(name => ({ name, isDirectory: false, readable: true })) });
      if (url.searchParams.has('file')) return Response.json({ content: 'original' });
      return new Response(null, { status: 204 });
    });
    function WorkspaceSwitcher() {
      const fileBrowser = useRef<FileEditorHandle>(null);
      const [path, setPath] = useState('/one');
      return <>
        <button onClick={() => fileBrowser.current?.navigate(() => setPath('/two'))}>Open two</button>
        <button onClick={() => fileBrowser.current?.navigate(() => setPath('/three'))}>Open three</button>
        <WorkspaceFixture key={path} path={path} fileBrowser={fileBrowser} />
      </>;
    }
    render(<WorkspaceSwitcher />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByLabelText('File contents');
    fireEvent.change(editor, { target: { value: 'edited once' } });
    fireEvent.click(screen.getByText('Open two'));
    fireEvent.click(within(await screen.findByRole('dialog')).getByText('Cancel'));
    expect(screen.getByRole('textbox', { name: 'File contents' })).toHaveProperty('value', 'edited once');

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

  it('rechecks clean files before editing on activation and explicit reselection', async () => {
    let response: Response | Promise<Response> = Response.json({ content: 'original' });
    let finishRefresh!: (value: Response) => void;
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = new URL(String(input), location.href);
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      if (url.pathname.endsWith('workspace-diff')) return Response.json(url.searchParams.has('file')
        ? { diff: 'a change' } : { files: [{ path: 'a.txt', unstaged: true }] });
      return response;
    });
    render(<WorkspaceFixture />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByRole('textbox', { name: 'File contents' });
    expect(editor).toHaveProperty('value', 'original');
    fireEvent.click(files().getByRole('button', { name: 'Changes' }));
    const changes = within(screen.getByRole('navigation', { name: 'Changed files' }));
    fireEvent.click(await changes.findByRole('button', { name: /a\.txt/ }));
    await screen.findByText('a change');

    response = new Promise(resolve => { finishRefresh = resolve; });
    const tab = within(screen.getByRole('region', { name: 'Workspace pane' })).getByRole('button', { name: 'a.txt' });
    fireEvent.click(tab);
    expect(editor).toHaveProperty('readOnly', true);
    finishRefresh(Response.json({ content: 'changed on disk' }));
    await waitFor(() => expect(editor).toHaveProperty('value', 'changed on disk'));
    expect(editor).toHaveProperty('readOnly', false);

    response = Response.json({ content: 'changed again' });
    fireEvent.click(files().getByRole('button', { name: 'Files' }));
    fireEvent.click(files().getByRole('button', { name: 'a.txt' }));
    await waitFor(() => expect(editor).toHaveProperty('value', 'changed again'));
  });

  it('locks the worktree editor during removal and keeps the draft if removal fails', async () => {
    history.replaceState(null, '', '/?workspace=/repo%2Fbranch');
    vi.stubGlobal('WebSocket', class { close() {} });
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    vi.spyOn(window, 'alert').mockImplementation(() => {});
    let finishRemoval!: (value: Response) => void;
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = new URL(String(input), location.href);
      if (init?.method === 'DELETE') return new Promise(resolve => { finishRemoval = resolve; });
      if (init?.method === 'PUT') return new Response(null, { status: 204 });
      if (url.pathname.endsWith('registered-projects')) return Response.json([{
        name: 'Repo', path: '/repo', isGit: true,
        workspaces: [{ name: 'Branch', path: '/repo/branch', isMain: false }],
      }]);
      if (url.pathname.endsWith('workspace-layout')) return Response.json({ ...createEmptyWorkspaceLayout(), supportsFileTabs: true });
      if (url.pathname.endsWith('workspace-files')) return Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] });
      return Response.json({ content: 'original' });
    });
    render(<App />);
    fireEvent.click(await screen.findByText('a.txt'));
    const editor = await screen.findByRole('textbox', { name: 'File contents' });
    fireEvent.change(editor, { target: { value: 'draft' } });
    const navigation = within(screen.getByRole('complementary', { name: 'Workspace navigation' }));
    fireEvent.click(navigation.getByRole('button', { name: 'Worktree actions for /repo/branch' }));
    fireEvent.click(navigation.getByRole('menuitem', { name: /Remove link/ }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByText('Discard'));
    expect(editor).toHaveProperty('readOnly', true);
    finishRemoval(Response.json({ error: 'Removal failed.' }, { status: 409 }));
    await waitFor(() => expect(editor).toHaveProperty('readOnly', false));
    expect(editor).toHaveProperty('value', 'draft');
  });

  it('focuses the file tab when a narrow screen collapses the sidebar after selection', async () => {
    vi.stubGlobal('matchMedia', () => ({ matches: true }));
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => String(input).includes('workspace-files')
      ? Response.json({ entries: [{ name: 'a.txt', isDirectory: false, readable: true }] })
      : Response.json({ content: 'original' }));
    render(<WorkspaceFixture />);
    fireEvent.click(screen.getByRole('button', { name: 'Expand files and changes sidebar' }));
    fireEvent.click(await files().findByRole('button', { name: 'a.txt' }));
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'a.txt' }));
    expect(await screen.findByRole('textbox', { name: 'File contents' })).toBeTruthy();
  });
});
