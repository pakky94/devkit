import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { api, errorMessage } from './api';
import { Icon } from './components/Icon';
import { SessionComposer } from './SessionComposer';
import { MarkdownContent } from './MarkdownContent';
import type { ChatMessage, FormValue, InputRequest, QuestionField as QuestionFieldModel, SessionDetails, SessionEntry, SessionMessagePage, SessionSnapshot, ToolInvocation } from './types';
import { buildTranscriptBlocks, mergeTranscriptMessages, prependDistinctMessages } from './transcript';

const LATEST_MESSAGE_SCROLL_TOLERANCE = 8;

type AgentProps = { session?: SessionEntry; sessionId?: string; error?: string; children?: SessionEntry[]; childrenUnavailable?: boolean; onOpenSubagent?: (session: SessionEntry) => void };
export function AgentWindow({ session, sessionId, error, children = [], childrenUnavailable = false, onOpenSubagent }: AgentProps) {
  const [detail, setDetail] = useState<SessionDetails | null>(null);
  const [subagents, setSubagents] = useState<SessionEntry[]>(children);
  const [subagentsUnavailable, setSubagentsUnavailable] = useState(childrenUnavailable);
  const [detailError, setDetailError] = useState('');
  const [messagesUnavailable, setMessagesUnavailable] = useState('');
  const [olderMessages, setOlderMessages] = useState<ChatMessage[]>([]);
  const [historyCursor, setHistoryCursor] = useState<string | null>(null);
  const [historyLoading, setHistoryLoading] = useState(false);
  const [historyError, setHistoryError] = useState('');
  const bodyRef = useRef<HTMLDivElement | null>(null);
  const initialScrollSession = useRef<string | null>(null);
  const shouldFollowBottom = useRef(true);
  const historyInitialized = useRef(false);
  const historyHasLoadedOlder = useRef(false);
  const retainedRolledHistory = useRef(false);
  const historyGeneration = useRef(0);
  const livePage = useRef<SessionDetails | null>(null);
  const shrinkBaseline = useRef<SessionDetails | null>(null);
  const loadingOlder = useRef(false);
  const scrollAnchor = useRef<{ height: number; top: number } | null>(null);

  function resetOlderHistory() {
    historyGeneration.current++;
    setOlderMessages([]);
    setHistoryCursor(null);
    setHistoryLoading(false);
    setHistoryError('');
    historyInitialized.current = false;
    historyHasLoadedOlder.current = false;
    retainedRolledHistory.current = false;
    loadingOlder.current = false;
    scrollAnchor.current = null;
  }

  useEffect(() => {
    resetOlderHistory();
    livePage.current = null;
    shrinkBaseline.current = null;
    initialScrollSession.current = null;
    shouldFollowBottom.current = true;
  }, [sessionId]);

  useEffect(() => {
    let active = true;
    let socket: WebSocket | undefined;
    let retry: ReturnType<typeof setTimeout> | undefined;
    let attempt = 0;
    if (!sessionId) return () => { active = false; };
    const currentSessionId = sessionId;
    function connect() {
      const url = new URL(`${api}/sessions`, location.href);
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      url.searchParams.set('session', currentSessionId);
      socket = new WebSocket(url, 'devkit.remote.v1');
      socket.onmessage = ({ data }) => {
        if (!active) return;
        try {
          const frame = JSON.parse(data) as { type: string; snapshot?: SessionSnapshot; message?: string };
          if (frame.type === 'snapshot') {
            const selected = frame.snapshot?.selected ?? null;
            setSubagents(frame.snapshot?.children ?? []);
            setSubagentsUnavailable(frame.snapshot?.childrenUnavailable ?? false);
            const unavailable = frame.snapshot?.messagesUnavailable ?? '';
            setMessagesUnavailable(unavailable);
            const previous = livePage.current;
            let next = selected;
            if (selected && previous?.session.id === selected.session.id) {
              const incoming = selected.messages;
              if (unavailable || (!incoming.length && selected.olderCursor)) {
                next = { ...selected, messages: previous.messages, olderCursor: previous.olderCursor };
              } else {
                // A strict suffix is a page shrink. Keep its missing prefix from one original page,
                // never from a chain of merged pages or across a normal rolling window.
                const baseline = shrinkBaseline.current ?? previous;
                const dropped = baseline.messages.length - incoming.length;
                if (incoming.length && dropped > 0 &&
                    incoming.every((message, index) => message.id === baseline.messages[dropped + index]?.id)) {
                  shrinkBaseline.current = baseline;
                  next = { ...selected, messages: [...baseline.messages.slice(0, dropped), ...incoming], olderCursor: baseline.olderCursor };
                } else {
                  shrinkBaseline.current = null;
                }

                if (next && next.olderCursor !== previous.olderCursor &&
                    !next.messages.some(message => message.id === previous.messages[0]?.id)) {
                  const messages = next.messages;
                  const first = messages[0]?.id;
                  const evicted = previous.messages.findIndex(message => message.id === first);
                  const rolled = evicted > 0 && previous.messages.slice(evicted)
                    .every((message, index) => message.id === messages[index]?.id);
                  if (rolled && historyHasLoadedOlder.current && !shouldFollowBottom.current) {
                    // Keep the ranges contiguous without changing the oldest loaded cursor or moving the reader.
                    const prefix = previous.messages.slice(0, evicted);
                    setOlderMessages(current => mergeTranscriptMessages(current, prefix));
                    retainedRolledHistory.current = true;
                  } else {
                    resetOlderHistory();
                  }
                }
              }
            } else {
              shrinkBaseline.current = null;
            }
            livePage.current = next;
            setDetail(next);
            if (!unavailable) {
              if (!historyInitialized.current || !historyHasLoadedOlder.current) {
                setHistoryCursor(next?.olderCursor ?? null);
                historyInitialized.current = true;
              }
            }
            setDetailError(selected ? '' : 'This session is unavailable.');
          } else {
            setDetailError(frame.message || 'Session data unavailable.');
          }
          attempt = 0;
        } catch { setDetailError('Received an unreadable response from the session service.'); }
      };
      socket.onclose = () => {
        if (!active) return;
        setDetailError('Disconnected. Reconnecting…');
        retry = setTimeout(connect, Math.min(500 * 2 ** attempt++, 8_000));
      };
      socket.onerror = () => { if (active) setDetailError('Session connection interrupted. Reconnecting…'); };
    }
    setDetail(null);
    connect();
    return () => { active = false; clearTimeout(retry); socket?.close(); };
  }, [sessionId]);

  async function loadOlderMessages(preserveScroll = true) {
    if (!sessionId || !historyCursor || loadingOlder.current) return;
    const generation = historyGeneration.current;
    loadingOlder.current = true;
    setHistoryLoading(true);
    setHistoryError('');
    try {
      const url = new URL(`${api}/sessions/${encodeURIComponent(sessionId)}/messages`, location.href);
      url.searchParams.set('cursor', historyCursor);
      const response = await fetch(url);
      const page = await response.json() as SessionMessagePage;
      if (generation !== historyGeneration.current) return;
      if (!response.ok) {
        const problem = page as unknown as { error?: string; detail?: string };
        throw new Error(problem.error || problem.detail || `Could not load older messages (${response.status}).`);
      }
      const body = bodyRef.current;
      if (preserveScroll && body) scrollAnchor.current = { height: body.scrollHeight, top: body.scrollTop };
      historyHasLoadedOlder.current = true;
      setOlderMessages(current => prependDistinctMessages(current, page.messages));
      setHistoryCursor(page.olderCursor === historyCursor && page.messages.length === 0 ? null : page.olderCursor);
    } catch (failure) {
      if (generation === historyGeneration.current) setHistoryError(errorMessage(failure, 'Could not load older messages.'));
    } finally {
      if (generation === historyGeneration.current) {
        loadingOlder.current = false;
        setHistoryLoading(false);
      }
    }
  }

  useLayoutEffect(() => {
    const body = bodyRef.current;
    if (!body) return;
    const anchor = scrollAnchor.current;
    if (anchor) {
      body.scrollTop = anchor.top + body.scrollHeight - anchor.height;
      scrollAnchor.current = null;
      return;
    }
    if (detail?.session.id === sessionId && initialScrollSession.current !== sessionId) {
      body.scrollTop = body.scrollHeight;
      initialScrollSession.current = sessionId ?? null;
      shouldFollowBottom.current = true;
    } else if (shouldFollowBottom.current) {
      body.scrollTop = body.scrollHeight;
    }
    if (historyCursor && !historyError && body.scrollHeight <= body.clientHeight + 70)
      void loadOlderMessages(false);
  }, [detail, olderMessages, sessionId, historyCursor, historyError]);

  const activeSession = detail?.session ?? session;
  if (!detail) return <div className="conversation-placeholder"><div className="conversation-symbol"><Icon name="terminal" /></div><h3>{detailError || error || 'Loading session…'}</h3><p>{activeSession?.title || 'Waiting for OpenCode session data.'}</p></div>;
  const readOnly = Boolean(detail.session.parentId);
  const blocks = buildTranscriptBlocks(mergeTranscriptMessages(olderMessages, detail.messages));
  const actionsDisabled = Boolean(detailError);
  const status = actionsDisabled ? '' : detail.session.status.toLowerCase();
  const statusLabel = detailError || (status === 'running' ? 'Agent running'
    : status === 'succeeded' ? 'Finished'
      : status === 'idle' ? 'Ready'
        : status.charAt(0).toUpperCase() + status.slice(1));
  return <div className="agent-window">
    <header className="conversation-head"><div className="conversation-title"><span className="terminal-badge"><Icon name="terminal" /></span><div><h3>{detail.session.title}</h3><p>{detail.session.directory}</p></div></div><span className={`run-pill conversation-status ${status === 'running' ? 'is-running' : ''} ${status === 'succeeded' ? 'is-finished' : ''} ${status === 'failed' ? 'is-failed' : ''}`} role="status" aria-label={statusLabel}><i />{statusLabel}</span></header>
    <div className="conversation-body" ref={bodyRef} onScroll={event => {
      const body = event.currentTarget;
      shouldFollowBottom.current = body.scrollHeight - body.clientHeight - body.scrollTop <= LATEST_MESSAGE_SCROLL_TOLERANCE;
      if (shouldFollowBottom.current && retainedRolledHistory.current) {
        resetOlderHistory();
        setHistoryCursor(livePage.current?.olderCursor ?? null);
        return;
      }
      if (initialScrollSession.current === sessionId && body.scrollTop < 70) {
        void loadOlderMessages();
      }
    }}>
      {messagesUnavailable && <div className="history-loader" role="alert">{messagesUnavailable}</div>}
      {(historyLoading || historyError) && <div className="history-loader">{historyLoading && <span role="status">Loading older messages…</span>}{historyError && <span role="alert">{historyError}</span>}</div>}
      {blocks.map(block => block.kind === 'message'
        ? <article className={`message ${block.message.role === 'user' ? 'from-user' : ''}`} key={block.message.id}>
          <div className="message-avatar">{block.message.role === 'user' ? 'Y' : 'O'}</div>
          <div className="message-content"><h3>{block.message.role === 'user' ? 'You' : 'OpenCode'}</h3>
             {block.message.kind === 'compaction'
               ? <CompactionSummary text={block.message.text} />
               : <MarkdownContent text={block.message.text} />}
             {block.message.images?.map((image, index) => <MessageImage key={`${image.name}-${index}`} image={image} role={block.message.role} />)}
          </div>
        </article>
        : <article className="message tool-group-message" key={`tools:${block.tools[0]?.key}`}>
          <div className="message-avatar">O</div>
          <div className="message-content">
            {block.tools.length === 1
              ? <ToolCallView tool={block.tools[0]!.tool} />
              : <ToolCallGroup tools={block.tools} />}
          </div>
        </article>)}
      {detail.requests?.map(request => readOnly
        ? <section className="action-request read-only-request" key={request.id}><span className="action-kind">{request.kind}</span><h3>{request.title}</h3><p>This request can only be answered from the parent session.</p></section>
        : <RequestAction key={request.id} request={request} sessionId={detail.session.id} actionsDisabled={actionsDisabled} />)}
    </div>
    {!readOnly && <SessionComposer session={detail.session} actionsDisabled={actionsDisabled}
      latestUsage={[...detail.messages].reverse().find(message => message.role === 'assistant' && message.usage)?.usage ?? undefined}
      subagentsControl={<SubagentsList subagents={subagents} unavailable={subagentsUnavailable} onOpenSession={onOpenSubagent} />} />}
  </div>;
}

function MessageImage({ image, role }: { image: { name: string; mime: string; url: string }; role: ChatMessage['role'] }) {
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (!open) return;
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') setOpen(false);
    }
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open]);
  return <>
    <button type="button" className={`message-image-button ${role === 'user' ? 'from-user' : 'from-agent'}`} aria-label={`View image ${image.name}`} onClick={() => setOpen(true)}>
      <img src={image.url} alt={image.name} />
    </button>
    {open && <div className="image-preview-backdrop" onMouseDown={event => {
      if (event.target === event.currentTarget) setOpen(false);
    }}>
      <section className="image-preview-dialog" role="dialog" aria-modal="true" aria-label={`Image preview: ${image.name}`}>
        <header><span title={image.name}>{image.name}</span><button type="button" aria-label="Close image preview" onClick={() => setOpen(false)}>×</button></header>
        <img src={image.url} alt={image.name} />
      </section>
    </div>}
  </>;
}

function SubagentsList({ subagents, unavailable, onOpenSession }: { subagents: SessionEntry[]; unavailable: boolean; onOpenSession?: (session: SessionEntry) => void }) {
  const popoverId = useId();
  const popover = useRef<HTMLElement>(null);
  return <>
    <button type="button" className="composer-tool" aria-haspopup="dialog" popoverTarget={popoverId}>Subagents{!unavailable && <span className="composer-tool-value">{subagents.length}</span>}</button>
    <section id={popoverId} ref={popover} className="composer-popover subagent-dialog" popover="auto" role="dialog" aria-labelledby={`${popoverId}-title`}>
      <header className="subagent-dialog-head"><div><strong id={`${popoverId}-title`}>Subagent sessions</strong><span>Select a session to open it in a workspace tab</span></div>
        <button type="button" aria-label="Close subagent sessions" popoverTarget={popoverId} popoverTargetAction="hide">×</button></header>
      <div className="subagent-list-body">
        {unavailable ? <p role="status">Subagent status is unavailable.</p>
          : subagents.length === 0 ? <p role="status">No subagents.</p>
            : <ul>{subagents.map(child => <li key={child.id}>
              <button type="button" className="subagent-open" disabled={!onOpenSession} onClick={() => { popover.current?.hidePopover(); onOpenSession?.(child); }}>
                <span>{child.title}</span><span className={`run-pill ${child.status === 'running' ? 'is-running' : ''}`}><i />{child.status}</span>
              </button>
            </li>)}</ul>}
      </div>
    </section>
  </>;
}

export function CompactionSummary({ text }: { text: string }) {
  return <details className="compaction-summary">
    <summary>Compaction summary</summary>
    <MarkdownContent text={text} />
  </details>;
}

export function ToolCallView({ tool }: { tool: ToolInvocation }) {
  return <details className="tool-call">
    <summary><Icon name="terminal" /><strong>{tool.name}</strong><span className={`tool-call-status ${tool.status}`}>{tool.status}</span></summary>
    <div className="tool-call-body">
      {tool.input && <><span>INPUT</span><pre><code>{tool.input}</code></pre></>}
      {tool.output && <><span>OUTPUT</span><pre><code>{tool.output}</code></pre></>}
    </div>
  </details>;
}

export function ToolCallGroup({ tools }: { tools: Array<{ key: string; tool: ToolInvocation }> }) {
  return <details className="tool-call-group">
    <summary><Icon name="terminal" /><strong>{tools.length} consecutive tool calls</strong><span>{tools.at(-1)?.tool.status}</span></summary>
    <div className="tool-call-group-body">
      {tools.map(({ key, tool }) => <ToolCallContent key={key} tool={tool} />)}
    </div>
  </details>;
}

function ToolCallContent({ tool }: { tool: ToolInvocation }) {
  return <details className="tool-call-content">
    <summary><strong>{tool.name}</strong><span className={`tool-call-status ${tool.status}`}>{tool.status}</span></summary>
    <div className="tool-call-body">
      {tool.input && <><span>INPUT</span><pre><code>{tool.input}</code></pre></>}
      {tool.output && <><span>OUTPUT</span><pre><code>{tool.output}</code></pre></>}
    </div>
  </details>;
}

function RequestAction({ request, sessionId, actionsDisabled }: { request: InputRequest; sessionId: string; actionsDisabled: boolean }) {
  const [pending, setPending] = useState('');
  const [submitted, setSubmitted] = useState(false);
  const [error, setError] = useState('');
  const [answer, setAnswer] = useState<Record<string, string | number | boolean | string[]>>({});
  const [activeQuestion, setActiveQuestion] = useState(0);
  const tabsId = useId();
  const requestRef = useRef<HTMLElement>(null);
  const previousQuestion = useRef(activeQuestion);
  const fields = Array.isArray(request.fields) ? request.fields : [];
  const isQuestion = String(request.kind).toLowerCase().includes('question') || Array.isArray(request.fields);
  const disabled = actionsDisabled || Boolean(pending) || submitted;
  useLayoutEffect(() => {
    if (previousQuestion.current === activeQuestion) return;
    previousQuestion.current = activeQuestion;
    const form = requestRef.current;
    const viewport = form?.closest<HTMLElement>('.conversation-body');
    if (!form || !viewport) return;
    const formBounds = form.getBoundingClientRect();
    const viewportBounds = viewport.getBoundingClientRect();
    if (formBounds.height > viewport.clientHeight || formBounds.top < viewportBounds.top)
      viewport.scrollTop += formBounds.top - viewportBounds.top;
    else if (formBounds.bottom > viewportBounds.top + viewport.clientHeight)
      viewport.scrollTop += formBounds.bottom - (viewportBounds.top + viewport.clientHeight);
  }, [activeQuestion]);
  async function sendReply(reply: string, message?: string) {
    if (disabled) return;
    setPending(reply); setError('');
    const url = isQuestion
      ? `${api}/sessions/${encodeURIComponent(sessionId)}/question/${encodeURIComponent(request.id)}/${reply === 'reject' ? 'reject' : 'reply'}`
      : `${api}/sessions/${encodeURIComponent(sessionId)}/permission/${encodeURIComponent(request.id)}/reply`;
    const body = isQuestion ? { answer } : { reply, ...(message ? { message } : {}) };
    try {
      const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!response.ok) {
        let detail = '';
        try { const result = await response.json(); detail = result.message || result.error || ''; } catch {}
        throw new Error(detail || `Request failed (${response.status}).`);
      }
      setSubmitted(true);
    } catch (failure) { setError(errorMessage(failure, 'Could not send this response.')); }
    finally { setPending(''); }
  }
  function setField(key: string, value: FormValue) { setAnswer(current => ({ ...current, [key]: value })); }
  const missingRequired = fields.some(field => {
    const value = answer[field.key];
    return field.required && (value === undefined || value === null || value === '' || Array.isArray(value) && value.length === 0);
  });
  const unsupportedField = fields.some(field => field.hidden || field.when);
  return <section className="action-request" ref={requestRef}>
    <div className="action-request-title">
      <span className="request-mark">!</span>
      <div><span className="action-kind">{isQuestion ? 'QUESTION' : 'PERMISSION REQUEST'}</span><h3>{request.title || request.kind}</h3></div>
    </div>
    {request.resources?.map((resource, index) => <p className="request-resource" key={index}>{resource}</p>)}
    {isQuestion ? <div className="question-inputs">
      {unsupportedField ? <p className="question-help" role="status">This form contains conditional or hidden fields that this client cannot safely answer yet.</p>
        : fields.length ? <>
          {fields.length > 1 && <div className="question-tabs" role="tablist" aria-label="Questions">
            {fields.map((field, index) => <button key={field.key || index} type="button" role="tab" id={`${tabsId}-tab-${index}`}
              aria-selected={index === activeQuestion} aria-controls={`${tabsId}-panel-${index}`} tabIndex={index === activeQuestion ? 0 : -1}
              onClick={() => setActiveQuestion(index)}
              onKeyDown={event => {
                const next = event.key === 'ArrowRight' ? (index + 1) % fields.length
                  : event.key === 'ArrowLeft' ? (index + fields.length - 1) % fields.length
                    : event.key === 'Home' ? 0 : event.key === 'End' ? fields.length - 1 : null;
                if (next === null) return;
                event.preventDefault();
                setActiveQuestion(next);
                document.getElementById(`${tabsId}-tab-${next}`)?.focus();
              }}>{field.title || `Question ${index + 1}`}</button>)}
          </div>}
          {fields.map((field, index) => <div key={field.key || index} hidden={fields.length > 1 && index !== activeQuestion}
            role={fields.length > 1 ? 'tabpanel' : undefined} id={`${tabsId}-panel-${index}`}
            aria-labelledby={fields.length > 1 ? `${tabsId}-tab-${index}` : undefined}>
            <QuestionField field={field} value={answer[field.key]} disabled={disabled} onChange={value => setField(field.key, value)} />
          </div>)}
          {fields.length > 1 && <div className="question-navigation">
            <button type="button" disabled={activeQuestion === 0} onClick={() => setActiveQuestion(index => index - 1)}>Previous</button>
            <span>Question {activeQuestion + 1} of {fields.length}</span>
            <button type="button" disabled={activeQuestion >= fields.length - 1} onClick={() => setActiveQuestion(index => index + 1)}>Next</button>
          </div>}
        </>
          : <p className="question-help">This question has no answer fields.</p>}
      {fields.length > 0 && !unsupportedField && <button className="request-submit" disabled={disabled || missingRequired} onClick={() => sendReply('answer')}>{pending ? 'Sending…' : 'Send answer'}</button>}
      <button className="request-submit" disabled={disabled} onClick={() => sendReply('reject')}>{pending === 'reject' ? 'Rejecting…' : 'Reject question'}</button>
      {submitted && <p role="status">Response sent. Waiting for the session to update…</p>}
    </div> : <div className="permission-actions">
      <button disabled={disabled} onClick={() => sendReply('once')}>{pending === 'once' ? 'Sending…' : 'Allow once'}</button>
      <button disabled={disabled} onClick={() => sendReply('always')}>{pending === 'always' ? 'Sending…' : 'Always allow'}</button>
      <button className="reject-button" disabled={disabled} onClick={() => sendReply('reject')}>{pending === 'reject' ? 'Sending…' : 'Reject'}</button>
    </div>}
    {error && <p className="action-error" role="alert">{error}</p>}
  </section>;
}

function QuestionField({ field, value, disabled, onChange }: { field: QuestionFieldModel; value: FormValue | undefined; disabled: boolean; onChange: (value: FormValue) => void }) {
  const [customSelected, setCustomSelected] = useState(false);
  const [customText, setCustomText] = useState('');
  const options = Array.isArray(field.options) ? field.options : [];
  const type = String(field.type || 'text').toLowerCase();
  const multi = field.multiple || type.includes('multi');
  const choice = options.length > 0;
  const customValues = Array.isArray(value) ? value.filter(item => !options.some(option => option.value === item)) : [];
  const isCustomValue = customSelected || (multi ? customValues.length > 0 : value !== undefined && value !== '' && !options.some(option => option.value === value));
  function toggleOption(optionValue: string) {
    if (!multi) { setCustomSelected(false); onChange(optionValue); return; }
    const current = Array.isArray(value) ? value : [];
    onChange(current.includes(optionValue) ? current.filter(item => item !== optionValue) : [...current, optionValue]);
  }
  function chooseCustom() {
    setCustomSelected(true);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(customText ? [customText] : [])]);
    else onChange(customText);
  }
  function updateCustom(text: string) {
    setCustomText(text);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(text ? [text] : [])]);
    else onChange(text);
  }
  const textType = type === 'number' || type === 'integer' ? 'number' : type === 'external' ? 'url' : 'text';
  const inputValue = typeof value === 'string' || typeof value === 'number' ? value : '';
  return <fieldset className="question-field" disabled={disabled}><legend>{field.title || field.key}{field.required && <span className="required-mark"> *</span>}</legend>{field.description && <p>{field.description}</p>}{type === 'boolean' ? <label className="boolean-field"><input type="checkbox" checked={Boolean(value)} onChange={event => onChange(event.target.checked)} />{field.title || 'Yes'}</label> : choice ? <div className="choice-options">{options.map(option => <label className="choice-option" key={option.value}><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={multi ? Array.isArray(value) && value.includes(option.value) : value === option.value} onChange={() => toggleOption(option.value)} /><span><strong>{option.label}</strong>{option.description && <small>{option.description}</small>}</span></label>)}{field.custom && <label className="choice-option"><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={isCustomValue} onChange={() => { if (multi && isCustomValue) { setCustomSelected(false); setCustomText(''); onChange((Array.isArray(value) ? value : []).filter(item => options.some(option => option.value === item))); } else chooseCustom(); }} /><span><strong>Other</strong><small>Enter a custom answer</small></span></label>}</div> : <input className="question-text-input" type={textType} inputMode={type === 'integer' ? 'numeric' : type === 'number' ? 'decimal' : undefined} step={type === 'integer' ? 1 : type === 'number' ? 'any' : undefined} value={inputValue} required={Boolean(field.required)} onChange={event => onChange(type === 'integer' || type === 'number' ? (event.target.value === '' ? '' : Number(event.target.value)) : event.target.value)} placeholder={field.custom ? 'Enter a custom answer' : 'Your answer'} />}{choice && field.custom && isCustomValue && <input className="question-text-input custom-answer-input" type="text" value={customText} onChange={event => updateCustom(event.target.value)} placeholder="Write your answer" />}</fieldset>;
}
