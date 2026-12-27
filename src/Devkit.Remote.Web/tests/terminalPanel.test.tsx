// @vitest-environment jsdom

import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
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
});
