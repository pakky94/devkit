import { useEffect, useState } from 'react';
import { clientApi, errorMessage } from './api';

export type RemoteHost = { id: string; name: string; address: string; connected?: boolean };

export function ClientHostsPage({ onOpenHost }: { onOpenHost?: (host: RemoteHost) => void } = {}) {
  const [hosts, setHosts] = useState<RemoteHost[]>([]);
  const [loading, setLoading] = useState(true);
  const [address, setAddress] = useState('');
  const [name, setName] = useState('');
  const [code, setCode] = useState('');
  const [hostFingerprint, setHostFingerprint] = useState('');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  const openHost = onOpenHost ?? ((host: RemoteHost) => window.location.assign(`/?client=1&host=${encodeURIComponent(host.id)}`));

  async function refreshHosts() {
    try {
      const response = await fetch(`${clientApi}/hosts`);
      if (!response.ok) throw new Error(`Host list returned ${response.status}.`);
      const result = await response.json() as RemoteHost[];
      setHosts(Array.isArray(result) ? result : []);
    } catch (failure) {
      setError(errorMessage(failure, 'Could not load saved hosts.'));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void refreshHosts(); }, []);

  async function pairHost(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    setPending(true);
    setError('');
    try {
      const response = await fetch(`${clientApi}/hosts/pair`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ address: address.trim(), name: name.trim(), code: code.trim(), hostFingerprint: hostFingerprint.replaceAll(':', '').trim() }),
      });
      if (!response.ok) {
        const detail = await response.json().catch(() => ({}));
        throw new Error(detail.error || detail.detail || detail.title || `Pairing failed (${response.status}).`);
      }
      const host = await response.json() as RemoteHost;
      setCode('');
      setHostFingerprint('');
      openHost(host);
    } catch (failure) {
      setError(errorMessage(failure, 'Could not pair with this host.'));
    } finally {
      setPending(false);
    }
  }

  async function removeHost(host: RemoteHost) {
    if (!window.confirm(`Forget ${host.name}? This removes its local client credential.`)) return;
    try {
      const response = await fetch(`${clientApi}/hosts/${encodeURIComponent(host.id)}`, { method: 'DELETE' });
      if (!response.ok) throw new Error(`Could not remove host (${response.status}).`);
      setHosts(previous => previous.filter(item => item.id !== host.id));
    } catch (failure) {
      setError(errorMessage(failure, 'Could not remove this host.'));
    }
  }

  return <main className="client-home">
    <header className="client-home-header">
      <a className="brand client-brand" href="/?client=1" aria-label="Devkit Remote client home"><span className="brand-mark">d<span>.</span></span><span className="brand-name">devkit<span>remote</span></span></a>
      <span className="client-local-status"><i /> Local client agent</span>
    </header>
    <div className="client-home-content">
      <p className="eyebrow">YOUR REMOTE WORKSPACES</p>
      <h1>Connect to a host<span>.</span></h1>
      <p className="client-intro">Pair remote Devkit Remote hosts directly. Your client connects over verified TLS; host certificates are checked against the fingerprint you enter.</p>
      <section className="client-host-list" aria-labelledby="saved-hosts-heading">
        <div className="section-heading"><div><span className="section-kicker">ENROLLED HOSTS</span><h2 id="saved-hosts-heading">Hosts <span className="muted-count">{hosts.length}</span></h2></div></div>
        {loading ? <div className="loading-card"><span className="loading-spinner" /> Loading saved hosts…</div> : hosts.length ? <div className="client-host-grid">
          {hosts.map(host => <article className="client-host-card" key={host.id}>
            <span className={`host-dot ${host.connected ? '' : 'offline'}`} />
            <div className="client-host-details"><strong>{host.name}</strong><code>{host.address}</code></div>
            <span className={`client-host-state ${host.connected ? 'online' : 'offline'}`}>{host.connected ? 'Online' : 'Offline'}</span>
            <button className="primary-button" onClick={() => openHost(host)}>Open</button>
            <button className="client-forget-button" aria-label={`Forget ${host.name}`} onClick={() => void removeHost(host)}>Forget</button>
          </article>)}
        </div> : <div className="empty-panel"><div className="empty-graphic"><span>+</span></div><div><h3>No hosts paired yet</h3><p>Enter a host address, its one-time pairing code, and the certificate fingerprint shown by that host’s UI.</p></div></div>}
      </section>
      <section className="client-pair-section" aria-labelledby="pair-host-heading">
        <div className="section-heading"><div><span className="section-kicker">DIRECT TLS ENROLLMENT</span><h2 id="pair-host-heading">Pair a remote host</h2></div></div>
        <form className="client-pair-form" onSubmit={pairHost}>
          <label>Host address<input type="url" required value={address} onChange={event => setAddress(event.target.value)} placeholder="https://devbox.example:5075" autoComplete="url" /></label>
          <label>Display name <span>(optional)</span><input value={name} onChange={event => setName(event.target.value)} maxLength={100} placeholder="Build server" /></label>
          <label>One-time pairing code<input required value={code} onChange={event => setCode(event.target.value)} autoComplete="off" spellCheck={false} /></label>
          <label>Host certificate SHA-256 fingerprint<input required value={hostFingerprint} onChange={event => setHostFingerprint(event.target.value)} autoComplete="off" spellCheck={false} placeholder="64 hexadecimal characters" /></label>
          {error && <p className="client-error" role="alert">{error}</p>}
          <button className="primary-button" disabled={pending || !address.trim() || !code.trim() || !hostFingerprint.trim()}>{pending ? 'Pairing…' : 'Verify and pair host'}</button>
          <p className="client-pair-note">The client verifies the TLS certificate fingerprint before sending the one-time code. The host credential is stored by the local client agent, not in browser storage.</p>
        </form>
      </section>
    </div>
  </main>;
}
