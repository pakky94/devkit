// @vitest-environment jsdom

import { act, cleanup, fireEvent, render, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AgentWindow } from '../src/SessionConversation';
import type { SessionEntry, SessionSnapshot } from '../src/types';

class MockWebSocket {
  static instances: MockWebSocket[] = [];
  onmessage: ((event: MessageEvent) => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;

  constructor(_url: URL, _protocol: string) {
    MockWebSocket.instances.push(this);
  }

  close() {}

  sendSnapshot(snapshot: SessionSnapshot) {
    this.onmessage?.({ data: JSON.stringify({ type: 'snapshot', snapshot }) } as MessageEvent);
  }
}

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  MockWebSocket.instances = [];
});

describe('session transcript history', () => {
  it('opens a scrollable subagent list dialog and opens the chosen session', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', vi.fn(async () => ({
      ok: true, status: 200, json: async () => ({ models: [], agents: [] }),
    }) as Response));
    const session: SessionEntry = { id: 'ses_parent', title: 'Parent', directory: '/repo', status: 'idle' };
    const child: SessionEntry = { id: 'ses_child', title: 'Research task', directory: '/repo', status: 'running' };
    const onOpenSubagent = vi.fn();
    const { container, getByText } = render(<AgentWindow session={session} sessionId={session.id} children={[child]} onOpenSubagent={onOpenSubagent} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [session], selected: { session, messages: [], requests: [], olderCursor: null },
      selectionUnavailable: false, children: [child], childrenUnavailable: false,
    }));

    expect(getByText('Subagents')).toBeTruthy();
    fireEvent.click(getByText('Subagents'));
    expect(container.querySelector('[role="dialog"]')).toBeTruthy();
    expect(getByText('running')).toBeTruthy();
    fireEvent.click(getByText('Research task'));
    expect(onOpenSubagent).toHaveBeenCalledWith(child);
    expect(container.querySelector('[role="dialog"]')).toBeNull();
  });

  it('shows a child transcript without a composer', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const child: SessionEntry = { id: 'ses_child', title: 'Research task', directory: '/repo', status: 'running', parentId: 'ses_parent' };
    const { getByText, queryByRole } = render(<AgentWindow sessionId={child.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [], selectionUnavailable: false,
      selected: { session: child, messages: [{ id: 'message', role: 'assistant', text: 'Child transcript' }], requests: [], olderCursor: null },
    }));

    expect(getByText('Child transcript')).toBeTruthy();
    expect(queryByRole('textbox')).toBeNull();
    expect(queryByRole('button', { name: /Subagents/ })).toBeNull();
  });

  it('does not request older pages until the transcript is scrolled back', async () => {
    const fetchMock = vi.fn(async (_input: RequestInfo | URL) => ({
      ok: true,
      json: async () => ({ messages: [], olderCursor: null }),
    }) as Response);
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_one', title: 'Session', directory: '/repo', status: 'idle' };
    const { container } = render(<AgentWindow session={session} sessionId={session.id} />);
    const snapshot: SessionSnapshot = {
      sessions: [session],
      selectionUnavailable: false,
      selected: { session, messages: [], requests: [], olderCursor: 'older-page' },
    };

    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    expect(fetchMock.mock.calls.some(([input]) => String(input).includes('/messages?'))).toBe(false);

    const body = container.querySelector('.conversation-body');
    expect(body).not.toBeNull();
    Object.defineProperties(body!, {
      scrollHeight: { configurable: true, value: 1000 },
      clientHeight: { configurable: true, value: 400 },
      scrollTop: { configurable: true, writable: true, value: 0 },
    });
    fireEvent.scroll(body!);

    await waitFor(() => expect(fetchMock.mock.calls.some(([input]) => String(input).includes('cursor=older-page'))).toBe(true));
  });

  it('follows new messages only while the reader is at the bottom', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', vi.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => ({ models: [], agents: [] }),
    }) as Response));
    const session: SessionEntry = { id: 'ses_follow', title: 'Session', directory: '/repo', status: 'idle' };
    const { container } = render(<AgentWindow session={session} sessionId={session.id} />);
    const send = (text: string) => {
      const current: SessionSnapshot = {
        sessions: [session],
        selectionUnavailable: false,
        selected: {
          session,
          messages: [{ id: text, role: 'assistant', text }],
          requests: [],
          olderCursor: null,
        },
      };
      act(() => MockWebSocket.instances[0]?.sendSnapshot(current));
    };

    send('First response');
    const body = container.querySelector('.conversation-body');
    expect(body).not.toBeNull();
    let height = 1000;
    let top = 1000;
    Object.defineProperties(body!, {
      scrollHeight: { configurable: true, get: () => height },
      clientHeight: { configurable: true, value: 400 },
      scrollTop: { configurable: true, get: () => top, set: value => { top = value; } },
    });
    expect(top).toBe(1000);
    height = 1200;
    send('Second response');
    expect(top).toBe(1200);

    top = 760;
    fireEvent.scroll(body!);
    height = 1400;
    send('Third response');
    expect(top).toBe(760);

    top = 300;
    fireEvent.scroll(body!);
    height = 1600;
    send('Fourth response');
    expect(top).toBe(300);
  });
});
