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
    expect(fetchMock).not.toHaveBeenCalled();

    const body = container.querySelector('.conversation-body');
    expect(body).not.toBeNull();
    Object.defineProperties(body!, {
      scrollHeight: { configurable: true, value: 1000 },
      clientHeight: { configurable: true, value: 400 },
      scrollTop: { configurable: true, writable: true, value: 0 },
    });
    fireEvent.scroll(body!);

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    expect(String(fetchMock.mock.calls[0]?.[0])).toContain('cursor=older-page');
  });
});
