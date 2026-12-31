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
  Reflect.deleteProperty(HTMLElement.prototype, 'scrollHeight');
  Reflect.deleteProperty(HTMLElement.prototype, 'clientHeight');
  MockWebSocket.instances = [];
});

describe('session transcript history', () => {
  it.each([
    { height: 180, top: 150, bottom: 330, expectedScroll: 30 },
    { height: 300, top: 150, bottom: 450, expectedScroll: 50 },
  ])('keeps the appropriate part of a switched question visible (height $height)', ({ height, top, bottom, expectedScroll }) => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', vi.fn(async () => Response.json({ models: [], agents: [] })));
    const session: SessionEntry = { id: 'ses_scroll_question', title: 'Session', directory: '/repo', status: 'running' };
    const field = (key: string, title: string) => ({ key, type: 'string', title, required: true, multiple: false, custom: true, hidden: false, when: false, options: [] });
    const { container, getByRole } = render(<AgentWindow sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({ sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [], requests: [{ id: 'frm_scroll', kind: 'question', title: 'Questions', resources: [], fields: [field('q0', 'First'), field('q1', 'Second')] }], olderCursor: null } }));
    const viewport = container.querySelector<HTMLElement>('.conversation-body')!;
    const form = container.querySelector<HTMLElement>('.action-request')!;
    Object.defineProperty(viewport, 'clientHeight', { configurable: true, value: 200 });
    vi.spyOn(viewport, 'getBoundingClientRect').mockReturnValue({ top: 100, bottom: 300 } as DOMRect);
    vi.spyOn(form, 'getBoundingClientRect').mockReturnValue({ top, bottom, height } as DOMRect);
    viewport.scrollTop = 0;
    fireEvent.click(getByRole('tab', { name: 'Second' }));
    expect(viewport.scrollTop).toBe(expectedScroll);
  });

  it('shows questions after the transcript and submits all answers once', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const fetchMock = vi.fn(async () => Response.json({ models: [], agents: [] }));
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_question', title: 'Session', directory: '/repo', status: 'running' };
    const request = { id: 'frm_1', kind: 'question', title: 'Questions', resources: [], fields: [
      { key: 'q0', type: 'string', title: 'First', description: 'Choose one', required: true, multiple: false, custom: true, hidden: false, when: false, options: [{ value: 'A', label: 'A' }] },
      { key: 'q1', type: 'multiselect', title: 'Second', required: true, multiple: true, custom: true, hidden: false, when: false, options: [{ value: 'B', label: 'B' }] },
    ] };
    const { getByText, getByRole, getByPlaceholderText, container, queryByText } = render(<AgentWindow sessionId={session.id} />);
    const snapshot: SessionSnapshot = { sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [{ id: 'm1', role: 'assistant', text: 'Previous message' }], requests: [request], olderCursor: null } };
    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    const message = getByText('Previous message');
    expect(message.compareDocumentPosition(getByText('Questions')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect((getByRole('button', { name: 'Send answer' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(getByText('A'));
    fireEvent.click(getByRole('button', { name: 'Next' }));
    fireEvent.click(getByText('B'));
    fireEvent.click(getByRole('checkbox', { name: /Other/ }));
    fireEvent.change(container.querySelector('.custom-answer-input')!, { target: { value: 'Custom' } });
    fireEvent.click(getByRole('button', { name: 'Previous' }));
    expect((getByRole('radio', { name: 'A' }) as HTMLInputElement).checked).toBe(true);
    fireEvent.click(getByRole('tab', { name: 'Second' }));
    expect((getByRole('checkbox', { name: 'B' }) as HTMLInputElement).checked).toBe(true);
    expect((getByPlaceholderText('Write your answer') as HTMLInputElement).value).toBe('Custom');
    fireEvent.keyDown(getByRole('tab', { name: 'Second' }), { key: 'ArrowLeft' });
    expect(getByRole('tab', { name: 'First' }).getAttribute('aria-selected')).toBe('true');
    fireEvent.click(getByRole('button', { name: 'Send answer' }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith(
      expect.stringContaining('/sessions/ses_question/question/frm_1/reply'),
      expect.objectContaining({ method: 'POST', body: JSON.stringify({ answer: { q0: 'A', q1: ['B', 'Custom'] } }) })));
    await waitFor(() => expect((getByRole('button', { name: 'Send answer' }) as HTMLButtonElement).disabled).toBe(true));
    act(() => MockWebSocket.instances[0]?.sendSnapshot({ ...snapshot, selected: { ...snapshot.selected!, requests: [] } }));
    expect(queryByText('Questions')).toBeNull();
  });

  it('rejects a pending question without answering it', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const fetchMock = vi.fn(async () => Response.json({ models: [], agents: [] }));
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_question', title: 'Session', directory: '/repo', status: 'running' };
    const { getByRole } = render(<AgentWindow sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({ sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [], requests: [{ id: 'frm_1', kind: 'question', title: 'Questions', resources: [], fields: [] }], olderCursor: null } }));
    fireEvent.click(getByRole('button', { name: 'Reject question' }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining('/question/frm_1/reject'), expect.objectContaining({ method: 'POST' })));
  });

  it('lists subagents in a popover and opens the chosen session', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', vi.fn(async () => ({
      ok: true, status: 200, json: async () => ({ models: [], agents: [] }),
    }) as Response));
    const session: SessionEntry = { id: 'ses_parent', title: 'Parent', directory: '/repo', status: 'idle' };
    const child: SessionEntry = { id: 'ses_child', title: 'Research task', directory: '/repo', status: 'running' };
    const onOpenSubagent = vi.fn();
    const { getByText } = render(<AgentWindow session={session} sessionId={session.id} children={[child]} onOpenSubagent={onOpenSubagent} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [session], selected: { session, messages: [], requests: [], olderCursor: null },
      selectionUnavailable: false, children: [child], childrenUnavailable: false,
    }));

    const popover = document.getElementById(getByText('Subagents').getAttribute('popovertarget')!)!;
    expect(popover.getAttribute('popover')).toBe('auto');
    popover.hidePopover = vi.fn();
    expect(getByText('running')).toBeTruthy();
    fireEvent.click(getByText('Research task'));
    expect(onOpenSubagent).toHaveBeenCalledWith(child);
    expect(popover.hidePopover).toHaveBeenCalledOnce();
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

  it('clearly labels running and finished session states', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const session: SessionEntry = { id: 'ses_status', title: 'Status', directory: '/repo', status: 'running' };
    const { getByRole } = render(<AgentWindow sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [], requests: [], olderCursor: null },
    }));
    expect(getByRole('status', { name: 'Agent running' })).toBeTruthy();

    const finished = { ...session, status: 'succeeded' };
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [finished], selectionUnavailable: false,
      selected: { session: finished, messages: [], requests: [], olderCursor: null },
    }));
    expect(getByRole('status', { name: 'Finished' })).toBeTruthy();
  });

  it('keeps already-loaded messages when the latest page shrinks or a message exceeds the limit', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', vi.fn(async () => Response.json({ models: [], agents: [] })));
    const session: SessionEntry = { id: 'ses_large_history', title: 'Session', directory: '/repo', status: 'idle' };
    const earlier = { id: 'earlier', role: 'assistant' as const, text: 'Still visible' };
    const imageOnly = {
      id: 'image-only', role: 'user' as const, text: '',
      images: [{ name: 'screenshot.png', mime: 'image/png', url: 'data:image/png;base64,AAAA' }],
    };
    const snapshot: SessionSnapshot = {
      sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [earlier, imageOnly], requests: [], olderCursor: null },
    };
    const { getByRole, getByText, queryByRole } = render(<AgentWindow sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      ...snapshot,
      selected: { ...snapshot.selected!, messages: [imageOnly], olderCursor: 'before-image' },
    }));
    expect(getByText('Still visible')).toBeTruthy();
    expect(getByRole('img', { name: 'screenshot.png' })).toBeTruthy();

    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      ...snapshot, messagesUnavailable: 'Message exceeds the size limit.',
      selected: { ...snapshot.selected!, messages: [] },
    }));
    expect(getByRole('alert').textContent).toContain('Message exceeds the size limit.');
    expect(getByText('Still visible')).toBeTruthy();
    expect(getByRole('textbox').hasAttribute('disabled')).toBe(false);
    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    expect(queryByRole('alert')).toBeNull();
  });

  it('keeps only the newest 30 messages when live snapshots roll forward without history requests', () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const fetchMock = vi.fn(async (_input: RequestInfo | URL) => Response.json({ models: [], agents: [] }));
    vi.stubGlobal('fetch', fetchMock);
    Object.defineProperties(HTMLElement.prototype, {
      scrollHeight: { configurable: true, get: () => 1_000 },
      clientHeight: { configurable: true, get: () => 300 },
    });
    const session: SessionEntry = { id: 'ses_rolling', title: 'Session', directory: '/repo', status: 'idle' };
    const { container } = render(<AgentWindow sessionId={session.id} />);
    for (const first of [1, 2, 3]) {
      const messages = Array.from({ length: 30 }, (_, index) => {
        const id = String(first + index);
        return { id, role: 'user' as const, text: `Message ${id}` };
      });
      act(() => MockWebSocket.instances[0]?.sendSnapshot({
        sessions: [session], selectionUnavailable: false,
        selected: { session, messages, requests: [], olderCursor: `before-${first}` },
      }));
      expect(Array.from(container.querySelectorAll('.message-content p'), node => node.textContent))
        .toEqual(messages.map(message => message.text));
    }
    expect(fetchMock.mock.calls.every(([input]) => !String(input).includes('/messages?'))).toBe(true);
  });

  it('keeps fetched history, its cursor, and the viewport during an overlapping live roll', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const message = (id: number) => ({ id: String(id), role: 'user' as const, text: `Message ${id}` });
    const requested: string[] = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
      const cursor = new URL(String(input), location.href).searchParams.get('cursor');
      if (!cursor) return Response.json({ models: [], agents: [] });
      requested.push(cursor);
      return Response.json(cursor === 'before-1'
        ? { messages: [-2, -1, 0].map(message), olderCursor: 'before-minus-2' }
        : { messages: [message(-3)], olderCursor: null });
    }));
    Object.defineProperties(HTMLElement.prototype, {
      scrollHeight: { configurable: true, get(this: HTMLElement) { return this.querySelectorAll('article.message').length * 80; } },
      clientHeight: { configurable: true, get: () => 300 },
    });
    const session: SessionEntry = { id: 'ses_reading_history', title: 'Session', directory: '/repo', status: 'idle' };
    const { container, findByText } = render(<AgentWindow sessionId={session.id} />);
    function showPage(first: number) {
      act(() => MockWebSocket.instances[0]?.sendSnapshot({
        sessions: [session], selectionUnavailable: false,
        selected: {
          session, requests: [], olderCursor: `before-${first}`,
          messages: Array.from({ length: 30 }, (_, index) => message(first + index)),
        },
      }));
    }

    showPage(1);
    const body = container.querySelector('.conversation-body')!;
    body.scrollTop = 0;
    fireEvent.scroll(body);
    await findByText('Message -2');
    body.scrollTop = 90;
    fireEvent.scroll(body);
    const renderedMessages = () => Array.from(body.querySelectorAll('.message-content p'), node => node.textContent);

    showPage(2);
    expect(renderedMessages().slice(0, 5)).toEqual(['Message -2', 'Message -1', 'Message 0', 'Message 1', 'Message 2']);
    expect(renderedMessages().at(-1)).toBe('Message 31');
    expect(body.scrollTop).toBe(90);

    body.scrollTop = 0;
    fireEvent.scroll(body);
    await findByText('Message -3');
    expect(requested).toEqual(['before-1', 'before-minus-2']);

    body.scrollTop = body.scrollHeight - body.clientHeight;
    fireEvent.scroll(body);
    expect(renderedMessages()).toEqual(Array.from({ length: 30 }, (_, index) => `Message ${index + 2}`));
  });

  it('paginates from the new boundary when the live page is disjoint', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const requested: string[] = [];
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
      const cursor = new URL(String(input), location.href).searchParams.get('cursor');
      if (!cursor) return Response.json({ models: [], agents: [] });
      requested.push(cursor);
      return Response.json({
        messages: [{ id: cursor, role: 'assistant', text: `History for ${cursor}` }],
        olderCursor: null,
      });
    }));
    const session: SessionEntry = { id: 'ses_disjoint_history', title: 'Session', directory: '/repo', status: 'idle' };
    const { container, findByText, queryByText } = render(<AgentWindow sessionId={session.id} />);
    function showPage(ids: string[], olderCursor: string) {
      act(() => MockWebSocket.instances[0]?.sendSnapshot({
        sessions: [session], selectionUnavailable: false,
        selected: { session, messages: ids.map(id => ({ id, role: 'user', text: id })), requests: [], olderCursor },
      }));
      fireEvent.scroll(container.querySelector('.conversation-body')!);
    }

    showPage(['first', 'second'], 'before-original');
    await findByText('History for before-original');
    showPage(['third', 'newest'], 'before-newest');
    await findByText('History for before-newest');
    expect(queryByText('History for before-original')).toBeNull();
    expect(requested).toEqual(['before-original', 'before-newest']);
  });

  it('keeps the transcript and draft but pauses actions until a fresh snapshot', async () => {
    vi.stubGlobal('WebSocket', MockWebSocket);
    const fetchMock = vi.fn(async (_input: RequestInfo | URL, _options?: RequestInit) => ({
      ok: true, status: 200, json: async () => ({ models: [], agents: [] }),
    }) as Response);
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_reconnect', title: 'Session', directory: '/repo', status: 'running' };
    const snapshot: SessionSnapshot = {
      sessions: [session], selectionUnavailable: false,
      selected: {
        session, olderCursor: null,
        messages: [{ id: 'note', role: 'assistant', text: 'Still visible' }],
        requests: [{ id: 'req_1', kind: 'permission', title: 'Approve change', resources: [] }],
      },
    };
    const { getByRole, getByText, queryByRole } = render(<AgentWindow sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    const draft = getByRole('textbox') as HTMLTextAreaElement;
    fireEvent.change(draft, { target: { value: 'Keep my draft' } });
    expect(getByRole('button', { name: 'Allow once' }).hasAttribute('disabled')).toBe(false);

    act(() => MockWebSocket.instances[0]?.onclose?.());
    expect(getByRole('status', { name: 'Disconnected. Reconnecting…' })).toBeTruthy();
    expect(getByText('Still visible')).toBeTruthy();
    expect(getByRole('button', { name: 'Allow once' }).hasAttribute('disabled')).toBe(true);
    expect(getByRole('button', { name: 'Interrupt' }).hasAttribute('disabled')).toBe(true);
    expect(getByRole('button', { name: 'Send' }).hasAttribute('disabled')).toBe(true);
    fireEvent.keyDown(draft, { key: 'Enter' });
    expect(fetchMock.mock.calls.every(([, options]) => options?.method !== 'POST')).toBe(true);

    await waitFor(() => expect(MockWebSocket.instances).toHaveLength(2));
    act(() => MockWebSocket.instances[1]?.sendSnapshot({
      ...snapshot,
      selected: { ...snapshot.selected!, session: { ...session, status: 'succeeded' }, requests: [] },
    }));
    expect(getByRole('status', { name: 'Finished' })).toBeTruthy();
    expect(queryByRole('button', { name: 'Allow once' })).toBeNull();
    expect(queryByRole('button', { name: 'Interrupt' })).toBeNull();
    expect(getByRole('button', { name: 'Send' }).hasAttribute('disabled')).toBe(false);
    expect(draft.value).toBe('Keep my draft');
  });

  it('automatically fills a short initial transcript with older messages', async () => {
    const fetchMock = vi.fn(async (_input: RequestInfo | URL) => ({
      ok: true,
      json: async () => ({ messages: [], olderCursor: null }),
    }) as Response);
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_one', title: 'Session', directory: '/repo', status: 'idle' };
    Object.defineProperties(HTMLElement.prototype, {
      scrollHeight: { configurable: true, get: () => 250 },
      clientHeight: { configurable: true, get: () => 600 },
    });
    const { container } = render(<AgentWindow session={session} sessionId={session.id} />);
    const snapshot: SessionSnapshot = {
      sessions: [session],
      selectionUnavailable: false,
      selected: { session, messages: [], requests: [], olderCursor: 'older-page' },
    };

    act(() => MockWebSocket.instances[0]?.sendSnapshot(snapshot));
    await waitFor(() => expect(fetchMock.mock.calls.some(([input]) => String(input).includes('cursor=older-page'))).toBe(true));
    expect(container.querySelector('.history-loader button')).toBeNull();
  });

  it('loads older messages when scrolling to the top of an overflowing transcript', async () => {
    const fetchMock = vi.fn(async (_input: RequestInfo | URL) => ({
      ok: true,
      json: async () => ({ messages: [], olderCursor: null }),
    }) as Response);
    vi.stubGlobal('WebSocket', MockWebSocket);
    vi.stubGlobal('fetch', fetchMock);
    const session: SessionEntry = { id: 'ses_scrolled', title: 'Session', directory: '/repo', status: 'idle' };
    Object.defineProperties(HTMLElement.prototype, {
      scrollHeight: { configurable: true, get: () => 1000 },
      clientHeight: { configurable: true, get: () => 400 },
    });
    const { container } = render(<AgentWindow session={session} sessionId={session.id} />);
    act(() => MockWebSocket.instances[0]?.sendSnapshot({
      sessions: [session], selectionUnavailable: false,
      selected: { session, messages: [], requests: [], olderCursor: 'older-page' },
    }));
    const body = container.querySelector('.conversation-body')!;
    expect(fetchMock.mock.calls.some(([input]) => String(input).includes('/messages?'))).toBe(false);
    body.scrollTop = 0;
    fireEvent.scroll(body);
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
