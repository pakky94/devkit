import React, { useCallback, useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import './style.css';

const api = '/remote/v1';
const TerminalPanel = React.lazy(() => import('./TerminalPanel.jsx'));

function Icon({ name }) {
  const paths = {
    grid: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
    folder: <><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h5l2 2h8A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z" /></>,
    branch: <><circle cx="7" cy="5" r="2" /><circle cx="17" cy="19" r="2" /><circle cx="17" cy="5" r="2" /><path d="M7 7v5a7 7 0 0 0 7 7h1M17 7v4a4 4 0 0 1-4 4h-1" /></>,
    terminal: <><path d="m4 17 5-5-5-5M12 19h8" /></>,
    plus: <><path d="M12 5v14M5 12h14" /></>,
    search: <><circle cx="10.8" cy="10.8" r="6.8" /><path d="m16 16 4.5 4.5" /></>,
    arrow: <><path d="M5 12h14M13 6l6 6-6 6" /></>,
    dots: <><circle cx="5" cy="12" r="1" /><circle cx="12" cy="12" r="1" /><circle cx="19" cy="12" r="1" /></>,
  };
  return <svg className="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}

function App() {
  const [signedIn, setSignedIn] = useState(null);
  const [error, setError] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const checkSignIn = useCallback(async () => {
    try {
      const response = await fetch(`${api}/auth`);
      if (!response.ok) throw new Error();
      const status = await response.json();
      setSignedIn(status.signedIn);
      setError('');
      return status.signedIn;
    } catch {
      setError('Cannot reach the Devkit Remote host.');
      return null;
    }
  }, []);
  useEffect(() => { void checkSignIn(); }, [checkSignIn]);

  async function signIn(event) {
    event.preventDefault();
    const form = event.currentTarget;
    setSubmitting(true);
    setError('');
    try {
      const response = await fetch(`${api}/sign-in`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: new FormData(form).get('code') }) });
      if (response.status === 401) setError('That code did not match.');
      else if (response.status === 429) setError('Too many tries. Wait a minute before trying again.');
      else if (!response.ok) setError('Could not sign in.');
      else { form.reset(); await checkSignIn(); }
    } catch { setError('Cannot reach the Devkit Remote host.'); }
    finally { setSubmitting(false); }
  }
  async function signOut() {
    try {
      const response = await fetch(`${api}/sign-out`, { method: 'POST' });
      if (!response.ok) throw new Error();
      setSignedIn(false); setError('');
    } catch { setError('Could not sign out. Try again when the host is reachable.'); }
  }

  return (
    <div className="app-shell">
      <aside className="sidebar" aria-label="Workspace navigation">
        <a className="brand" href="#" aria-label="Devkit Remote home"><span className="brand-mark">d<span>.</span></span><span className="brand-name">devkit<span>remote</span></span></a>
        <div className="host-card"><span className={`host-dot ${signedIn === null ? 'checking' : signedIn ? '' : 'offline'}`} /><div><strong>{signedIn ? 'Private workspace' : 'Host connection'}</strong><small>{signedIn ? 'Connected securely' : signedIn === null ? 'Checking host…' : 'Sign-in required'}</small></div><span className="host-menu" aria-hidden="true">⌄</span></div>
        <nav className="primary-nav" aria-label="Main">
          <a className="nav-item active" href="#overview" aria-current="page"><Icon name="grid" />Overview</a>
          <a className="nav-item" href="#projects"><Icon name="folder" />Projects<span className="nav-soon">—</span></a>
          <a className="nav-item" href="#worktrees"><Icon name="branch" />Worktrees<span className="nav-soon">—</span></a>
          <a className="nav-item" href="#sessions"><Icon name="terminal" />Sessions</a>
        </nav>
        <div className="sidebar-bottom"><div className="secure-note"><span className="secure-icon">✳</span><p><strong>Your code stays yours.</strong><br />Private by design, on your host.</p></div><div className="profile"><div className="avatar">D</div><div className="profile-copy"><strong>Developer</strong><small>Personal workspace</small></div>{signedIn && <button className="icon-button" aria-label="Sign out" onClick={signOut}><Icon name="dots" /></button>}</div></div>
      </aside>
      <main className="main-content" id="overview">
        <header className="topbar"><div className="breadcrumb"><span>Workspace</span><span className="crumb-slash">/</span><strong>Overview</strong></div><div className="top-actions"><span className="secure-label"><span />{location.protocol === 'https:' ? 'Encrypted connection' : 'Local connection'}</span>{signedIn && <button className="quiet-button" onClick={signOut}>Sign out</button>}</div></header>
        <div className="page-wrap">
          <div className="welcome-row"><div><p className="eyebrow">YOUR DEVELOPMENT SPACE</p><h1>Good to have you here<span>.</span></h1><p className="subhead">A calm place to pick up where your code left off.</p></div><span className="date-chip">REMOTE WORKSPACE</span></div>
          {error && <div className="alert" role="alert"><span className="alert-icon">!</span><p>{error}</p>{signedIn === null && <button onClick={checkSignIn}>Retry connection</button>}</div>}
          {signedIn === false && <section className="signin-card" aria-labelledby="signin-title"><div className="signin-art"><div className="art-orbit orbit-one" /><div className="art-orbit orbit-two" /><div className="art-core"><Icon name="terminal" /></div><span className="art-star star-one">✳</span><span className="art-star star-two">✦</span></div><div className="signin-copy"><span className="section-kicker">WELCOME BACK</span><h2 id="signin-title">Sign in to your host</h2><p>Enter the one-time code shown in your Devkit Remote host terminal to open your private workspace.</p><form className="signin-form" onSubmit={signIn}><label htmlFor="code">Host sign-in code</label><input id="code" name="code" type="password" autoComplete="off" required maxLength={32} placeholder="Enter your code" /><button className="primary-button" disabled={submitting}>{submitting ? 'Signing in…' : 'Sign in'} <Icon name="arrow" /></button></form><p className="signin-foot"><span>⌑</span> Your code is only sent to your host.</p></div></section>}
          {signedIn === null && !error && <section className="loading-card" role="status"><span className="loading-spinner" />Connecting to your host…</section>}
          {signedIn && <Workspace onConnectionLost={checkSignIn} />}
          <footer className="page-footer"><span>DEVKIT REMOTE <i>·</i> BUILT FOR YOUR WORKFLOW</span><span>Private by design <b>✳</b></span></footer>
        </div>
      </main>
    </div>
  );
}

function selectedFromUrl() { return new URLSearchParams(location.search).get('session'); }

function Workspace({ onConnectionLost }) {
  const [sessionId, setSessionId] = useState(selectedFromUrl);
  const [connection, setConnection] = useState({ snapshot: null, message: 'Connecting to sessions…' });
  const [projects, setProjects] = useState({ items: null, message: 'Checking project availability…' });
  const [currentPath, setCurrentPath] = useState(null);
  const [listingVersion, setListingVersion] = useState(0);
  const [rootError, setRootError] = useState('');
  const [selectedProject, setSelectedProject] = useState(null);
  const [showDirectoryForm, setShowDirectoryForm] = useState(false);
  const [directoryName, setDirectoryName] = useState('');
  const [directoryPending, setDirectoryPending] = useState(false);
  const [directoryError, setDirectoryError] = useState('');
  const [terminalCwd, setTerminalCwd] = useState('');
  useEffect(() => {
    function openTerminal(event) {
      if (typeof event.detail?.cwd === 'string' && event.detail.cwd) setTerminalCwd(event.detail.cwd);
    }
    document.addEventListener('devkit-open-terminal', openTerminal);
    return () => document.removeEventListener('devkit-open-terminal', openTerminal);
  }, []);
  useEffect(() => {
    let active = true;
    fetch(`${api}/projects/root`).then(async response => {
      if (!response.ok) throw new Error(`Root location endpoint returned ${response.status}.`);
      const data = await response.json();
      if (!data?.path || typeof data.path !== 'string') throw new Error('Root location endpoint returned an unexpected response.');
      if (active) { setCurrentPath(data.path); setRootError(''); }
    }).catch(failure => { if (active) setRootError(failure.message || 'Could not load a safe browse location.'); });
    return () => { active = false; };
  }, []);
  useEffect(() => {
    let active = true;
    if (currentPath === null) return () => { active = false; };
    const url = new URL(`${api}/projects`, location.href);
    if (currentPath) url.searchParams.set('path', currentPath);
    fetch(url).then(async response => {
      if (!response.ok) throw new Error(`Projects endpoint returned ${response.status}.`);
      const data = await response.json();
      if (!Array.isArray(data)) throw new Error('Projects endpoint returned an unexpected response.');
      if (active) setProjects({ items: data, message: '' });
    }).catch(error => { if (active) setProjects({ items: null, message: `${error.message || 'Projects are unavailable.'}` }); });
    return () => { active = false; };
  }, [currentPath, listingVersion]);
  async function createDirectory(event) {
    event.preventDefault();
    const name = directoryName.trim();
    if (!name || !currentPath || directoryPending) return;
    setDirectoryPending(true); setDirectoryError('');
    try {
      const response = await fetch(`${api}/projects`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ parentPath: currentPath, name }) });
      if (!response.ok) throw new Error(`Could not create directory (${response.status}).`);
      setDirectoryName(''); setShowDirectoryForm(false);
      setListingVersion(value => value + 1);
    } catch (failure) { setDirectoryError(failure.message || 'Could not create directory.'); }
    finally { setDirectoryPending(false); }
  }
  useEffect(() => {
    function restoreSelection() { setSessionId(selectedFromUrl()); }
    window.addEventListener('popstate', restoreSelection);
    return () => window.removeEventListener('popstate', restoreSelection);
  }, []);
  useEffect(() => {
    let active = true; let currentSocket; let retry; let attempt = 0;
    function connect() {
      const url = new URL(`${api}/sessions`, location.href); url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      if (sessionId) url.searchParams.set('session', sessionId);
      const socket = new WebSocket(url, 'devkit.remote.v1'); currentSocket = socket;
      socket.onmessage = ({ data }) => {
        if (!active || socket !== currentSocket) return;
        try {
          const frame = JSON.parse(data); attempt = 0;
          setConnection(frame.type === 'snapshot' ? { snapshot: frame.snapshot, message: '' } : { snapshot: null, message: frame.message || 'Session data unavailable.' });
        } catch { setConnection({ snapshot: null, message: 'Received an unreadable response from the session service.' }); }
      };
      socket.onerror = () => { if (active && socket === currentSocket) setConnection(previous => ({ ...previous, message: 'Session connection interrupted. Reconnecting…' })); };
      socket.onclose = async () => {
        if (!active || socket !== currentSocket) return;
        setConnection(previous => ({ ...previous, message: 'Disconnected. Reconnecting…' }));
        const signedIn = await onConnectionLost(); if (!active || socket !== currentSocket || signedIn === false) return;
        retry = setTimeout(connect, Math.min(500 * 2 ** attempt++, 8_000));
      };
    }
    function reconnectWhenVisible() {
      if (document.visibilityState !== 'visible') return;
      clearTimeout(retry); currentSocket?.close(); setConnection(previous => ({ ...previous, message: 'Reconnecting…' })); connect();
    }
    setConnection(previous => ({ ...previous, message: 'Connecting to sessions…' }));
    document.addEventListener('visibilitychange', reconnectWhenVisible); window.addEventListener('online', reconnectWhenVisible); connect();
    return () => { active = false; clearTimeout(retry); document.removeEventListener('visibilitychange', reconnectWhenVisible); window.removeEventListener('online', reconnectWhenVisible); currentSocket?.close(); };
  }, [sessionId, onConnectionLost]);
  function select(id) { const url = new URL(location.href); url.searchParams.set('session', id); history.pushState(null, '', url); setSessionId(id); }
  const snapshot = connection.snapshot;
  const detail = snapshot?.selected?.session.id === sessionId ? snapshot.selected : null;
  return <div className="workspace-content">
    <section className="section-block" id="projects"><div className="section-heading"><div><span className="section-kicker">YOUR CODE</span><h2>Projects <span className="muted-count">{projects.items?.length ?? '—'}</span></h2></div><button className="outline-button" onClick={() => { setShowDirectoryForm(value => !value); setDirectoryError(''); }} disabled={!currentPath}><Icon name="plus" /> New directory</button></div>
      <div className="path-bar"><span className="path-label">BROWSING</span><code>{currentPath ?? 'Loading safe location…'}</code>{currentPath && <button onClick={async () => { try { const response = await fetch(`${api}/projects/root`); if (!response.ok) throw new Error(`Root location endpoint returned ${response.status}.`); const root = await response.json(); setCurrentPath(root.path); setSelectedProject(null); setRootError(''); } catch (failure) { setRootError(failure.message || 'Could not return to the root location.'); } }}>Home</button>}{currentPath && currentPath !== '/' && <button onClick={() => setCurrentPath(currentPath.replace(/\/[^/]+\/?$/, '') || '/')}>Up one level</button>}</div>
      {rootError && <p className="action-error" role="alert">{rootError}</p>}
      {showDirectoryForm && <form className="inline-create" onSubmit={createDirectory}><label htmlFor="directory-name">New directory name</label><input id="directory-name" value={directoryName} onChange={event => setDirectoryName(event.target.value)} required maxLength={120} placeholder="e.g. my-project" disabled={directoryPending} /><button className="primary-button" disabled={directoryPending || !directoryName.trim()}>{directoryPending ? 'Creating…' : 'Create directory'}</button>{directoryError && <p className="action-error" role="alert">{directoryError}</p>}</form>}
      {projects.items?.length ? <div className="project-grid">{projects.items.map(project => project.isGit
        ? <ProjectCard key={project.path} project={project} selected={selectedProject?.path === project.path} onOpen={() => { setCurrentPath(project.path); setSelectedProject(project); }} onSelect={() => setSelectedProject(project)} onTerminal={() => setTerminalCwd(project.path)} />
        : <DirectoryCard key={project.path} directory={project} onOpen={() => { setCurrentPath(project.path); setSelectedProject(null); }} onChoose={() => { setCurrentPath(project.path); setSelectedProject(null); }} />)}</div> : <div className="empty-panel"><div className="empty-graphic"><Icon name="folder" /><span>+</span></div><div><h3>{projects.items ? 'This directory is empty' : currentPath === null ? 'Finding a safe browse location' : 'Projects could not be loaded'}</h3><p>{projects.items ? 'Create a directory here or browse to an existing Git repository.' : projects.message || rootError || 'Loading the host-provided browse location…'}</p></div><button className="text-button" onClick={() => setListingVersion(value => value + 1)}>{projects.items ? 'Refresh listing' : 'Try again'} <Icon name="arrow" /></button></div>}
      {selectedProject && <div className="selected-repo"><span>SELECTED REPOSITORY</span><strong>{selectedProject.name}</strong><code>{selectedProject.path}</code></div>}
    </section>
    <WorktreeSection project={selectedProject} onOpenTerminal={setTerminalCwd} />
    {terminalCwd && <React.Suspense fallback={<div className="terminal-loading" role="status">Loading terminal…</div>}><TerminalPanel cwd={terminalCwd} onClose={() => setTerminalCwd('')} /></React.Suspense>}
    <section className="section-block sessions-block" id="sessions"><div className="section-heading"><div><span className="section-kicker">PICK UP WHERE YOU LEFT OFF</span><h2>Recent sessions <span className="live-tag"><span />LIVE</span></h2></div></div><p className="section-description">View session activity, send a prompt, or respond to a pending request. Actions are sent to the connected host.</p>
      <div className="sessions-layout"><aside className="session-list" aria-label="Recent sessions"><div className="list-heading"><span>SESSIONS</span><span>{snapshot?.sessions?.length ?? '—'}</span></div>{connection.message && <div className="session-state" role="status"><span className={connection.message.includes('Connecting') || connection.message.includes('reconnecting') || connection.message.includes('Reconnecting') ? 'loading-spinner small' : 'status-ring'} />{connection.message}</div>}{snapshot?.sessions.length === 0 && <div className="list-empty">No sessions yet.<small>Start a session in OpenCode on your host.</small></div>}<ul>{snapshot?.sessions.map(session => <li key={session.id}><button className="session-button" aria-current={session.id === sessionId ? 'true' : undefined} onClick={() => select(session.id)}><span className={`session-status ${session.status === 'running' ? 'running' : ''}`} /><span className="session-info"><strong>{session.title || 'Untitled session'}</strong><small>{session.directory}</small><small className="session-status-label">{session.status}</small></span><span className="session-chevron">›</span></button></li>)}</ul></aside>
        <section className="conversation" aria-label="Conversation">{detail ? <><div className="conversation-head"><div className="conversation-title"><span className="terminal-badge"><Icon name="terminal" /></span><div><h3>{detail.session.title}</h3><p>{detail.session.directory}</p></div></div><div className="conversation-head-actions"><button className="terminal-open-button" onClick={() => document.dispatchEvent(new CustomEvent('devkit-open-terminal', { detail: { cwd: detail.session.directory } }))}>Open terminal</button><span className={`run-pill ${detail.session.status === 'running' ? 'is-running' : ''}`}><i />{detail.session.status}</span></div></div><div className="conversation-body">{detail.requests?.map(request => <RequestAction key={request.id} request={request} sessionId={detail.session.id} />)}{detail.messages.filter(message => message.text).map(message => <article className={`message ${message.role === 'user' ? 'from-user' : ''}`} key={message.id}><div className="message-avatar">{message.role === 'user' ? 'Y' : 'O'}</div><div><h3>{message.role === 'user' ? 'You' : 'OpenCode'}</h3><p>{message.text}</p></div></article>)}</div><SessionComposer session={detail.session} /></> : <div className="conversation-placeholder"><div className="conversation-symbol"><Icon name="terminal" /></div><h3>{connection.message ? 'Your sessions are on the way' : snapshot?.selectionUnavailable ? 'This session is unavailable' : 'Select a session'}</h3><p>{connection.message ? 'We’ll show your recent OpenCode activity here once connected.' : 'Choose a session to preview its conversation and current status.'}</p>{!connection.message && <span className="key-hint">Select a session <kbd>↵</kbd></span>}</div>}</section></div>
    </section>
  </div>;
}

function RequestAction({ request, sessionId }) {
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  const [answer, setAnswer] = useState({});
  const fields = Array.isArray(request.fields) ? request.fields : [];
  const isQuestion = String(request.kind).toLowerCase().includes('question') || Array.isArray(request.fields);
  async function sendReply(reply, message) {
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
    } catch (failure) { setError(failure.message || 'Could not send this response.'); }
    finally { setPending(''); }
  }
  function setField(key, value) { setAnswer(current => ({ ...current, [key]: value })); }
  const missingRequired = fields.some(field => field.required && (answer[field.key] === undefined || answer[field.key] === null || answer[field.key] === '' || Array.isArray(answer[field.key]) && answer[field.key].length === 0));
  const unsupportedField = fields.some(field => field.hidden || field.when || field.condition || field.dependsOn || field.visibleWhen);
  return <section className="action-request"><div className="action-request-title"><span className="request-mark">!</span><div><span className="action-kind">{isQuestion ? 'QUESTION' : 'PERMISSION REQUEST'}</span><h3>{request.title || request.kind}</h3></div></div>{request.resources?.map((resource, index) => <p className="request-resource" key={index}>{resource}</p>)}{isQuestion ? <div className="question-inputs">{unsupportedField ? <p className="question-help" role="status">This form contains conditional or hidden fields that this client cannot safely answer yet.</p> : fields.length ? fields.map((field, index) => <QuestionField key={field.key || index} field={field} value={answer[field.key]} disabled={Boolean(pending)} onChange={value => setField(field.key, value)} />) : <p className="question-help">This question has no answer fields.</p>}{fields.length > 0 && !unsupportedField && <button className="request-submit" disabled={Boolean(pending) || missingRequired} onClick={() => sendReply('answer')}>{pending ? 'Sending…' : 'Send answer'}</button>}</div> : <div className="permission-actions"><button disabled={Boolean(pending)} onClick={() => sendReply('once')}>{pending === 'once' ? 'Sending…' : 'Allow once'}</button><button disabled={Boolean(pending)} onClick={() => sendReply('always')}>{pending === 'always' ? 'Sending…' : 'Always allow'}</button><button className="reject-button" disabled={Boolean(pending)} onClick={() => sendReply('reject')}>{pending === 'reject' ? 'Sending…' : 'Reject'}</button></div>}{error && <p className="action-error" role="alert">{error}</p>}</section>;
}

function QuestionField({ field, value, disabled, onChange }) {
  const [customSelected, setCustomSelected] = useState(false);
  const [customText, setCustomText] = useState('');
  const options = Array.isArray(field.options) ? field.options : [];
  const type = String(field.type || 'text').toLowerCase();
  const multi = field.multiple || type.includes('multi');
  const choice = options.length > 0;
  const customValues = Array.isArray(value) ? value.filter(item => !options.some(option => option.value === item)) : [];
  const isCustomValue = customSelected || (multi ? customValues.length > 0 : value !== undefined && value !== '' && !options.some(option => option.value === value));
  function toggleOption(optionValue) {
    if (!multi) { setCustomSelected(false); onChange(optionValue); return; }
    const current = Array.isArray(value) ? value : [];
    onChange(current.includes(optionValue) ? current.filter(item => item !== optionValue) : [...current, optionValue]);
  }
  function chooseCustom() {
    setCustomSelected(true);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(customText ? [customText] : [])]);
    else onChange(customText);
  }
  function updateCustom(text) {
    setCustomText(text);
    if (multi) onChange([...(Array.isArray(value) ? value.filter(item => options.some(option => option.value === item)) : []), ...(text ? [text] : [])]);
    else onChange(text);
  }
  const textType = type === 'number' || type === 'integer' ? 'number' : type === 'external' ? 'url' : 'text';
  return <fieldset className="question-field" disabled={disabled}><legend>{field.title || field.key}{field.required && <span className="required-mark"> *</span>}</legend>{field.description && <p>{field.description}</p>}{type === 'boolean' ? <label className="boolean-field"><input type="checkbox" checked={Boolean(value)} onChange={event => onChange(event.target.checked)} />{field.title || 'Yes'}</label> : choice ? <div className="choice-options">{options.map(option => <label className="choice-option" key={option.value}><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={multi ? Array.isArray(value) && value.includes(option.value) : value === option.value} onChange={() => toggleOption(option.value)} /><span><strong>{option.label}</strong>{option.description && <small>{option.description}</small>}</span></label>)}{field.custom && <label className="choice-option"><input type={multi ? 'checkbox' : 'radio'} name={`field-${field.key}`} checked={isCustomValue} onChange={() => { if (multi && isCustomValue) { setCustomSelected(false); setCustomText(''); onChange((Array.isArray(value) ? value : []).filter(item => options.some(option => option.value === item))); } else chooseCustom(); }} /><span><strong>Other</strong><small>Enter a custom answer</small></span></label>}</div> : <input className="question-text-input" type={textType} inputMode={type === 'integer' ? 'numeric' : type === 'number' ? 'decimal' : undefined} step={type === 'integer' ? '1' : type === 'number' ? 'any' : undefined} value={value ?? ''} required={Boolean(field.required)} onChange={event => onChange(type === 'integer' || type === 'number' ? (event.target.value === '' ? '' : Number(event.target.value)) : event.target.value)} placeholder={field.custom ? 'Enter a custom answer' : 'Your answer'} />}{choice && field.custom && isCustomValue && <input className="question-text-input custom-answer-input" type="text" value={customText} onChange={event => updateCustom(event.target.value)} placeholder="Write your answer" />}</fieldset>;
}

function SessionComposer({ session }) {
  const [text, setText] = useState('');
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  async function sendPrompt(event) {
    event.preventDefault();
    const prompt = text.trim(); if (!prompt || pending) return;
    setPending('prompt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/prompt`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: prompt }) });
      if (!response.ok) throw new Error(`Could not send prompt (${response.status}).`);
      setText('');
    } catch (failure) { setError(failure.message || 'Could not send prompt.'); }
    finally { setPending(''); }
  }
  async function interrupt() {
    setPending('interrupt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/interrupt`, { method: 'POST' });
      if (!response.ok) throw new Error(`Could not interrupt session (${response.status}).`);
    } catch (failure) { setError(failure.message || 'Could not interrupt session.'); }
    finally { setPending(''); }
  }
  const running = String(session.status).toLowerCase() === 'running';
  return <div className="composer-wrap"><form className="composer" onSubmit={sendPrompt}><label className="sr-only" htmlFor={`prompt-${session.id}`}>Send a prompt to this session</label><textarea id={`prompt-${session.id}`} value={text} onChange={event => setText(event.target.value)} placeholder="Send a prompt to this session…" rows="2" disabled={Boolean(pending)} onKeyDown={event => { if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); event.currentTarget.form.requestSubmit(); } }} /><div className="composer-actions"><span>Enter to send <kbd>shift ↵</kbd> for a new line</span><div>{running && <button className="interrupt-button" type="button" onClick={interrupt} disabled={Boolean(pending)}>{pending === 'interrupt' ? 'Interrupting…' : 'Interrupt'}</button>}<button className="send-button" type="submit" disabled={!text.trim() || Boolean(pending)}>{pending === 'prompt' ? 'Sending…' : 'Send'} <Icon name="arrow" /></button></div></div></form>{error && <p className="action-error composer-error" role="alert">{error}</p>}</div>;
}

function DirectoryCard({ directory, onOpen, onChoose }) {
  return <article className="project-card directory-card"><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag">DIRECTORY</span></div><h3>{directory.name}</h3><p>{directory.path}</p><div className="project-meta"><button onClick={onOpen}>Browse inside <Icon name="arrow" /></button><button onClick={onChoose}>Use as location</button></div></article>;
}

function ProjectCard({ project, selected, onOpen, onSelect, onTerminal }) {
  return <article className={`project-card ${selected ? 'selected-project' : ''}`}><div className="project-card-top"><span className="project-icon"><Icon name="folder" /></span><span className="directory-tag git-tag">GIT REPOSITORY</span></div><h3>{project.name}</h3><p>{project.path}</p><div className="project-meta"><button onClick={onOpen}>Open <Icon name="arrow" /></button><button className="project-open" onClick={onSelect}>{selected ? 'Worktrees' : 'View worktrees'} <Icon name="branch" /></button></div><button className="card-terminal-button" onClick={onTerminal}><Icon name="terminal" /> Terminal</button></article>;
}

function WorktreeSection({ project, onOpenTerminal }) {
  const [worktrees, setWorktrees] = useState({ items: null, error: '', loading: false });
  const [showForm, setShowForm] = useState(false);
  const [name, setName] = useState('');
  const [branch, setBranch] = useState('');
  const [createBranch, setCreateBranch] = useState(true);
  const [parentPath, setParentPath] = useState('');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    if (!project) { setWorktrees({ items: null, error: '', loading: false }); return () => { active = false; }; }
    setWorktrees({ items: null, error: '', loading: true });
    const url = new URL(`${api}/worktrees`, location.href); url.searchParams.set('projectPath', project.path);
    fetch(url).then(async response => {
      if (!response.ok) throw new Error(`Worktrees endpoint returned ${response.status}.`);
      const data = await response.json(); if (!Array.isArray(data)) throw new Error('Worktrees endpoint returned an unexpected response.');
      if (active) setWorktrees({ items: data, error: '', loading: false });
    }).catch(failure => { if (active) setWorktrees({ items: null, error: failure.message || 'Could not load worktrees.', loading: false }); });
    return () => { active = false; };
  }, [project?.path]);
  async function createWorktree(event) {
    event.preventDefault();
    if (!project || pending || !name.trim() || !branch.trim()) return;
    setPending(true); setError('');
    try {
      const response = await fetch(`${api}/worktrees`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ projectPath: project.path, name: name.trim(), branch: branch.trim(), createBranch, ...(parentPath.trim() ? { parentPath: parentPath.trim() } : {}) }) });
      if (!response.ok) throw new Error(`Could not create worktree (${response.status}).`);
      setName(''); setBranch(''); setShowForm(false);
      const url = new URL(`${api}/worktrees`, location.href); url.searchParams.set('projectPath', project.path);
      const refreshed = await fetch(url); if (!refreshed.ok) throw new Error(`Worktree created, but the list could not be refreshed (${refreshed.status}).`);
      const data = await refreshed.json(); if (!Array.isArray(data)) throw new Error('Worktree created, but the list response was unexpected.');
      setWorktrees({ items: data, error: '', loading: false });
    } catch (failure) { setError(failure.message || 'Could not create worktree.'); }
    finally { setPending(false); }
  }
  return <section className="section-block" id="worktrees"><div className="section-heading"><div><span className="section-kicker">CHECKOUTS</span><h2>Worktrees <span className="muted-count">{worktrees.items?.length ?? (project ? '—' : '0')}</span></h2></div>{project && <button className="outline-button" onClick={() => { setShowForm(value => !value); setError(''); }}><Icon name="plus" /> New worktree</button>}</div>
    {!project ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Choose a Git repository first</h3><p>Select a repository above to load its worktrees.</p></div></div>
      : <>{showForm && <form className="inline-create worktree-form" onSubmit={createWorktree}><label>Worktree name<input value={name} onChange={event => setName(event.target.value)} required placeholder="feature-search" disabled={pending} /></label><label>Branch<input value={branch} onChange={event => setBranch(event.target.value)} required placeholder="feature/search" disabled={pending} /></label><label className="checkbox-label"><input type="checkbox" checked={createBranch} onChange={event => setCreateBranch(event.target.checked)} disabled={pending} /> Create a new branch</label><label>Parent directory <span className="optional">(optional)</span><input value={parentPath} onChange={event => setParentPath(event.target.value)} placeholder="Defaults to host behavior" disabled={pending} /></label><button className="primary-button" disabled={pending || !name.trim() || !branch.trim()}>{pending ? 'Creating…' : 'Create worktree'}</button>{error && <p className="action-error" role="alert">{error}</p>}</form>}
        {worktrees.loading ? <div className="compact-empty"><span className="loading-spinner small" />Loading worktrees…</div> : worktrees.error ? <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>Worktrees could not be loaded</h3><p>{worktrees.error}</p></div></div> : worktrees.items?.length ? <div className="worktree-list">{worktrees.items.map(item => <article className="worktree-item" key={item.path}><span className="mini-icon"><Icon name="branch" /></span><div><strong>{item.branch || 'Detached worktree'}</strong><code>{item.path}</code></div><button onClick={() => onOpenTerminal(item.path)}><Icon name="terminal" /> Open terminal</button></article>)}</div> : <div className="compact-empty"><span className="mini-icon"><Icon name="branch" /></span><div><h3>No worktrees found</h3><p>Create a worktree for {project.name} when you’re ready.</p></div></div>}</>}
  </section>;
}

createRoot(document.getElementById('root')).render(<App />);
