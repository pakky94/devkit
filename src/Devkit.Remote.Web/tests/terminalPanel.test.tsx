// @vitest-environment jsdom

import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useRef, useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';

const terminalMocks = vi.hoisted(() => ({
  focus: vi.fn(),
  write: vi.fn((_data: string, callback?: () => void) => callback?.()),
  refresh: vi.fn(),
  dataHandler: null as null | ((data: string) => void),
  onData: vi.fn((handler: (data: string) => void) => {
    terminalMocks.dataHandler = handler;
    return { dispose: vi.fn() };
  }),
  onResize: vi.fn(() => ({ dispose: vi.fn() })),
}));

vi.mock('@xterm/xterm', () => ({
  Terminal: class {
    cols = 80;
    rows = 24;
    open = vi.fn();
    loadAddon = vi.fn();
    dispose = vi.fn();
    focus = terminalMocks.focus;
    write = terminalMocks.write;
    refresh = terminalMocks.refresh;
    writeln = vi.fn();
    onData = terminalMocks.onData;
    onResize = terminalMocks.onResize;
  },
}));

vi.mock('@xterm/addon-fit', () => ({
  FitAddon: class {
    fit = vi.fn();
  },
}));

import TerminalPanel from '../src/TerminalPanel';
import { WorkspaceWindows } from '../src/WorkspaceWindows';
import { createEmptyWorkspaceLayout, openTerminalInPane } from '../src/workspaceLayout';
import type { WorkspaceLayout } from '../src/types';
import type { FileBrowserHandle } from '../src/WorkspaceFileBrowser';

class MockWebSocket {
  static instances: MockWebSocket[] = [];
  readyState: number = WebSocket.CONNECTING;
  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent) => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;
  send = vi.fn();
  close = vi.fn();

  constructor() {
    MockWebSocket.instances.push(this);
  }
}

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  MockWebSocket.instances = [];
  terminalMocks.focus.mockClear();
});

describe('terminal input readiness', () => {
  it('focuses xterm after the shell attaches and on terminal surface click', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('ResizeObserver', class {
      observe() {}
      disconnect() {}
    });
    const { container } = render(<TerminalPanel cwd="/repo" onClose={() => undefined} />);
    const socket = MockWebSocket.instances[0]!;
    socket.readyState = WebSocket.OPEN;

    act(() => socket.onopen?.());
    expect(screen.getByRole('status').textContent).toBe('Attaching…');

    act(() => socket.onmessage?.({
      data: JSON.stringify({ type: 'attached', id: 'shell-1' }),
    } as MessageEvent));
    expect(screen.getByRole('status').textContent).toBe('Connected');
    expect(terminalMocks.focus).toHaveBeenCalledTimes(1);

    act(() => terminalMocks.dataHandler?.('echo terminal-input-check\r'));
    expect(socket.send).toHaveBeenCalledWith(JSON.stringify({
      type: 'input',
      data: 'echo terminal-input-check\r',
    }));

    act(() => socket.onmessage?.({
      data: JSON.stringify({ type: 'output', data: 'terminal-output-check\r\n' }),
    } as MessageEvent));
    expect(terminalMocks.write).toHaveBeenCalledWith(
      'terminal-output-check\r\n',
      expect.any(Function),
    );
    expect(terminalMocks.refresh).toHaveBeenCalled();

    fireEvent.click(container.querySelector('.terminal-surface')!);
    expect(terminalMocks.focus).toHaveBeenCalledTimes(2);
  });

  it('switches the attached shell when selecting another terminal in the same workspace', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('ResizeObserver', class {
      observe() {}
      disconnect() {}
    });
    const first = openTerminalInPane(createEmptyWorkspaceLayout(), 'pane-1', 'terminal:first');
    const both = openTerminalInPane(first, 'pane-1', 'terminal:second');
    const initialLayout = {
      ...both,
      windows: both.windows.map(window => ({ ...window, shellId: `shell-${window.id}`, title: window.id })),
    };

    function Workspace() {
      const [layout, setLayout] = useState<WorkspaceLayout | null>(initialLayout);
      const fileBrowser = useRef<FileBrowserHandle>(null);
      return <WorkspaceWindows layout={layout} setLayout={setLayout}
        workspacePath="/repo" connection={{ snapshot: null, message: '' }} sessions={[]}
        layoutError="" selectedSessionId={null} onOpenSession={vi.fn()} terminalCwd={null}
        onClearTerminal={vi.fn()} onCreateSession={vi.fn()} fileBrowser={fileBrowser} canReviewChanges />;
    }

    render(<Workspace />);
    await waitFor(() => expect(MockWebSocket.instances).toHaveLength(1));
    const previous = MockWebSocket.instances[0]!;
    act(() => previous.onopen?.());
    expect(previous.send).toHaveBeenCalledWith(JSON.stringify({ type: 'attach', id: 'shell-terminal:second' }));

    fireEvent.click(screen.getByRole('button', { name: 'terminal:first' }));
    await waitFor(() => expect(MockWebSocket.instances).toHaveLength(2));
    expect(previous.close).toHaveBeenCalledOnce();
    const current = MockWebSocket.instances[1]!;
    act(() => current.onopen?.());
    expect(current.send).toHaveBeenCalledWith(JSON.stringify({ type: 'attach', id: 'shell-terminal:first' }));
  });
});
