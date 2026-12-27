import { useEffect, useState, type FormEvent } from 'react';
import { api, errorMessage } from './api';
import { Icon } from './components/Icon';
import type { FormValue, InputRequest, QuestionField as QuestionFieldModel, SessionDetails, SessionEntry } from './types';

type AgentProps = { session?: SessionEntry; sessionId?: string; error?: string };
export function AgentWindow({ session, sessionId, error }: AgentProps) {
  const [detail, setDetail] = useState<SessionDetails | null>(null);
  const [detailError, setDetailError] = useState('');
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
          const frame = JSON.parse(data) as { type: string; snapshot?: { selected?: SessionDetails | null; selectionUnavailable?: boolean }; message?: string };
          if (frame.type === 'snapshot') {
            setDetail(frame.snapshot?.selected ?? null);
            setDetailError(frame.snapshot?.selectionUnavailable ? 'This session is unavailable.' : '');
          } else {
            setDetail(null);
            setDetailError(frame.message || 'Session data unavailable.');
          }
          attempt = 0;
        } catch { setDetailError('Received an unreadable response from the session service.'); }
      };
      socket.onclose = () => {
        if (active) retry = setTimeout(connect, Math.min(500 * 2 ** attempt++, 8_000));
      };
      socket.onerror = () => { if (active) setDetailError('Session connection interrupted. Reconnecting…'); };
    }
    setDetail(null);
    connect();
    return () => { active = false; clearTimeout(retry); socket?.close(); };
  }, [sessionId]);
  const activeSession = detail?.session ?? session;
  if (!detail) return <div className="conversation-placeholder"><div className="conversation-symbol"><Icon name="terminal" /></div><h3>{detailError || error || 'Loading session…'}</h3><p>{activeSession?.title || 'Waiting for OpenCode session data.'}</p></div>;
  return <div className="agent-window">
    <header className="conversation-head"><div className="conversation-title"><span className="terminal-badge"><Icon name="terminal" /></span><div><h3>{detail.session.title}</h3><p>{detail.session.directory}</p></div></div><span className={`run-pill ${detail.session.status === 'running' ? 'is-running' : ''}`}><i />{detail.session.status}</span></header>
    <div className="conversation-body">{detail.requests?.map(request => <RequestAction key={request.id} request={request} sessionId={detail.session.id} />)}{detail.messages.filter(message => message.text).map(message => <article className={`message ${message.role === 'user' ? 'from-user' : ''}`} key={message.id}><div className="message-avatar">{message.role === 'user' ? 'Y' : 'O'}</div><div><h3>{message.role === 'user' ? 'You' : 'OpenCode'}</h3><p>{message.text}</p></div></article>)}</div>
    <SessionComposer session={detail.session} />
  </div>;
}

function RequestAction({ request, sessionId }: { request: InputRequest; sessionId: string }) {
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  const [answer, setAnswer] = useState<Record<string, string | number | boolean | string[]>>({});
  const fields = Array.isArray(request.fields) ? request.fields : [];
  const isQuestion = String(request.kind).toLowerCase().includes('question') || Array.isArray(request.fields);
  async function sendReply(reply: string, message?: string) {
    setPending(reply); setError('');
    const url = isQuestion
      ? `${api}/sessions/${encodeURIComponent(sessionId)}/question/${encodeURIComponent(request.id)}/reply`
      : `${api}/sessions/${encodeURIComponent(sessionId)}/permission/${encodeURIComponent(request.id)}/reply`;
    const body = isQuestion ? { answer } : { reply, ...(message ? { message } : {}) };
    try {
      const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!response.ok) {
        let detail = '';
        try { const result = await response.json(); detail = result.message || result.error || ''; } catch {}
        throw new Error(detail || `Request failed (${response.status}).`);
      }
    } catch (failure) { setError(errorMessage(failure, 'Could not send this response.')); }
    finally { setPending(''); }
  }
  function setField(key: string, value: FormValue) { setAnswer(current => ({ ...current, [key]: value })); }
  const missingRequired = fields.some(field => {
    const value = answer[field.key];
    return field.required && (value === undefined || value === null || value === '' || Array.isArray(value) && value.length === 0);
  });
  const unsupportedField = fields.some(field => field.hidden || field.when);
  return <section className="action-request"><div className="action-request-title"><span className="request-mark">!</span><div><span className="action-kind">{isQuestion ? 'QUESTION' : 'PERMISSION REQUEST'}</span><h3>{request.title || request.kind}</h3></div></div>{request.resources?.map((resource, index) => <p className="request-resource" key={index}>{resource}</p>)}{isQuestion ? <div className="question-inputs">{unsupportedField ? <p className="question-help" role="status">This form contains conditional or hidden fields that this client cannot safely answer yet.</p> : fields.length ? fields.map((field, index) => <QuestionField key={field.key || index} field={field} value={answer[field.key]} disabled={Boolean(pending)} onChange={value => setField(field.key, value)} />) : <p className="question-help">This question has no answer fields.</p>}{fields.length > 0 && !unsupportedField && <button className="request-submit" disabled={Boolean(pending) || missingRequired} onClick={() => sendReply('answer')}>{pending ? 'Sending…' : 'Send answer'}</button>}</div> : <div className="permission-actions"><button disabled={Boolean(pending)} onClick={() => sendReply('once')}>{pending === 'once' ? 'Sending…' : 'Allow once'}</button><button disabled={Boolean(pending)} onClick={() => sendReply('always')}>{pending === 'always' ? 'Sending…' : 'Always allow'}</button><button className="reject-button" disabled={Boolean(pending)} onClick={() => sendReply('reject')}>{pending === 'reject' ? 'Sending…' : 'Reject'}</button></div>}{error && <p className="action-error" role="alert">{error}</p>}</section>;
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

function SessionComposer({ session }: { session: SessionEntry }) {
  const [text, setText] = useState('');
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  async function sendPrompt(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const prompt = text.trim(); if (!prompt || pending) return;
    setPending('prompt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/prompt`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: prompt }) });
      if (!response.ok) throw new Error(`Could not send prompt (${response.status}).`);
      setText('');
    } catch (failure) { setError(errorMessage(failure, 'Could not send prompt.')); }
    finally { setPending(''); }
  }
  async function interrupt() {
    setPending('interrupt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/interrupt`, { method: 'POST' });
      if (!response.ok) throw new Error(`Could not interrupt session (${response.status}).`);
    } catch (failure) { setError(errorMessage(failure, 'Could not interrupt session.')); }
    finally { setPending(''); }
  }
  const running = String(session.status).toLowerCase() === 'running';
  return <div className="composer-wrap"><form className="composer" onSubmit={sendPrompt}><label className="sr-only" htmlFor={`prompt-${session.id}`}>Send a prompt to this session</label><textarea id={`prompt-${session.id}`} value={text} onChange={event => setText(event.target.value)} placeholder="Send a prompt to this session…" rows={2} disabled={Boolean(pending)} onKeyDown={event => { if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); event.currentTarget.form?.requestSubmit(); } }} /><div className="composer-actions"><span>Enter to send <kbd>shift ↵</kbd> for a new line</span><div>{running && <button className="interrupt-button" type="button" onClick={interrupt} disabled={Boolean(pending)}>{pending === 'interrupt' ? 'Interrupting…' : 'Interrupt'}</button>}<button className="send-button" type="submit" disabled={!text.trim() || Boolean(pending)}>{pending === 'prompt' ? 'Sending…' : 'Send'} <Icon name="arrow" /></button></div></div></form>{error && <p className="action-error composer-error" role="alert">{error}</p>}</div>;
}

