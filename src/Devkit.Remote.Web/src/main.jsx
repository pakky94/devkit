import React, { useCallback, useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import './style.css';

const api = '/remote/v1';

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
      const response = await fetch(`${api}/sign-in`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ code: new FormData(form).get('code') }),
      });
      if (response.status === 401) {
        setError('That code did not match.');
      } else if (response.status === 429) {
        setError('Too many tries. Wait a minute before trying again.');
      } else if (!response.ok) {
        setError('Could not sign in.');
      } else {
        form.reset();
        await checkSignIn();
      }
    } catch {
      setError('Cannot reach the Devkit Remote host.');
    } finally {
      setSubmitting(false);
    }
  }

  async function signOut() {
    try {
      const response = await fetch(`${api}/sign-out`, { method: 'POST' });
      if (!response.ok) throw new Error();
      setSignedIn(false);
      setError('');
    } catch {
      setError('Could not sign out. Try again when the host is reachable.');
    }
  }

  return (
    <main>
      <header>
        <h1>Devkit Remote</h1>
        {signedIn && <button onClick={signOut}>Sign out</button>}
      </header>
      {error && <p role="alert">{error}</p>}
      {signedIn === null && <button onClick={checkSignIn}>Check connection</button>}
      {signedIn === false && (
        <form className="signin" onSubmit={signIn}>
          <label htmlFor="code">Sign-in code from the host terminal</label>
          <input id="code" name="code" type="password" autoComplete="off" required maxLength={32} />
          <button disabled={submitting}>Sign in</button>
        </form>
      )}
      {signedIn && <SessionView onConnectionLost={checkSignIn} />}
    </main>
  );
}

function selectedFromUrl() {
  return new URLSearchParams(location.search).get('session');
}

function SessionView({ onConnectionLost }) {
  const [sessionId, setSessionId] = useState(selectedFromUrl);
  const [connection, setConnection] = useState({ snapshot: null, message: 'Connecting…' });

  useEffect(() => {
    function restoreSelection() { setSessionId(selectedFromUrl()); }
    window.addEventListener('popstate', restoreSelection);
    return () => window.removeEventListener('popstate', restoreSelection);
  }, []);

  useEffect(() => {
    let active = true;
    let currentSocket;
    let retry;
    let attempt = 0;

    function connect() {
      const url = new URL(`${api}/sessions`, location.href);
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      if (sessionId) url.searchParams.set('session', sessionId);

      const socket = new WebSocket(url, 'devkit.remote.v1');
      currentSocket = socket;
      socket.onmessage = ({ data }) => {
        if (!active || socket !== currentSocket) return;
        const frame = JSON.parse(data);
        attempt = 0;
        setConnection(frame.type === 'snapshot'
          ? { snapshot: frame.snapshot, message: '' }
          : { snapshot: null, message: frame.message });
      };
      socket.onclose = async () => {
        if (!active || socket !== currentSocket) return;
        setConnection(previous => ({ ...previous, message: 'Disconnected. Reconnecting…' }));
        const signedIn = await onConnectionLost();
        if (!active || socket !== currentSocket || signedIn === false) return;
        const delay = Math.min(500 * 2 ** attempt++, 8_000);
        retry = setTimeout(connect, delay);
      };
    }

    function reconnectWhenVisible() {
      if (document.visibilityState !== 'visible') return;
      clearTimeout(retry);
      currentSocket?.close();
      setConnection(previous => ({ ...previous, message: 'Reconnecting…' }));
      connect();
    }

    setConnection(previous => ({ ...previous, message: 'Connecting…' }));
    document.addEventListener('visibilitychange', reconnectWhenVisible);
    window.addEventListener('online', reconnectWhenVisible);
    connect();
    return () => {
      active = false;
      clearTimeout(retry);
      document.removeEventListener('visibilitychange', reconnectWhenVisible);
      window.removeEventListener('online', reconnectWhenVisible);
      currentSocket?.close();
    };
  }, [sessionId, onConnectionLost]);

  function select(id) {
    const url = new URL(location.href);
    url.searchParams.set('session', id);
    history.pushState(null, '', url);
    setSessionId(id);
  }

  const snapshot = connection.snapshot;
  const detail = snapshot?.selected?.session.id === sessionId ? snapshot.selected : null;
  return (
    <>
      {connection.message && <p role="status">{connection.message}</p>}
      <p>Read-only preview. Continue the conversation and answer requests in OpenCode.</p>
      <div className="workspace">
        <nav aria-label="Recent sessions">
          <h2>Recent sessions</h2>
          {snapshot?.sessions.length === 0 && <p>No sessions yet.</p>}
          <ul>
            {snapshot?.sessions.map(session => (
              <li key={session.id}>
                <button aria-current={session.id === sessionId ? 'true' : undefined} onClick={() => select(session.id)}>
                  <strong>{session.title}</strong>
                  <span>{session.directory}</span>
                  <small>{session.status}</small>
                </button>
              </li>
            ))}
          </ul>
        </nav>
        <section aria-label="Conversation">
          {detail ? (
            <>
              <h2>{detail.session.title}</h2>
              <p>{detail.session.directory} · {detail.session.status}</p>
              {detail.requests.length > 0 && (
                <section className="requests">
                  <h3>Needs input in OpenCode</h3>
                  <ul>
                    {detail.requests.map(request => (
                      <li key={request.id}>
                        {request.kind}: {request.title}
                        {request.resources.map((resource, index) => <div key={index}>{resource}</div>)}
                      </li>
                    ))}
                  </ul>
                </section>
              )}
              {detail.messages.filter(message => message.text).map(message => (
                <article key={message.id}>
                  <h3>{message.role === 'user' ? 'You' : 'OpenCode'}</h3>
                  <p>{message.text}</p>
                </article>
              ))}
            </>
          ) : !connection.message && <p>{snapshot?.selectionUnavailable ? 'This session is unavailable.' : 'Select a session.'}</p>}
        </section>
      </div>
    </>
  );
}

createRoot(document.getElementById('root')).render(<App />);
