import { useState } from 'react';
import { api, errorMessage } from './api';

type PairingCode = { code: string; expiresAt: string; hostFingerprint: string };

export function PairClientDialog({ onClose }: { onClose: () => void }) {
  const [pairing, setPairing] = useState<PairingCode | null>(null);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');

  async function generate() {
    if (pending) return;
    setPending(true);
    setError('');
    setPairing(null);
    try {
      const response = await fetch(`${api}/pairing-codes`, { method: 'POST' });
      if (!response.ok) {
        const detail = await response.json().catch(() => ({}));
        throw new Error(detail.detail || detail.title || `Pairing endpoint returned ${response.status}.`);
      }
      const result = await response.json() as PairingCode;
      if (!result.code || !result.expiresAt || !result.hostFingerprint)
        throw new Error('Pairing endpoint returned an incomplete response.');
      setPairing(result);
    } catch (failure) {
      setError(errorMessage(failure, 'Could not generate a pairing code.'));
    } finally {
      setPending(false);
    }
  }

  return <div className="pair-dialog-backdrop" onMouseDown={event => { if (event.target === event.currentTarget) onClose(); }}>
    <section className="pair-dialog" role="dialog" aria-modal="true" aria-labelledby="pair-dialog-title">
      <button className="pair-dialog-close" aria-label="Close pairing dialog" onClick={onClose}>×</button>
      <p className="eyebrow">REMOTE ACCESS</p>
      <h2 id="pair-dialog-title">Pair a client</h2>
      <p className="pair-dialog-copy">Generate a one-time code, then enter it with this host’s address in the Devkit Remote client. Verify the certificate fingerprint there before pairing.</p>
      {pairing ? <div className="pair-code-result">
        <span>ONE-TIME CODE · EXPIRES {new Date(pairing.expiresAt).toLocaleTimeString()}</span>
        <code>{pairing.code}</code>
        <span className="pair-fingerprint-label">HOST TLS CERTIFICATE · SHA-256</span>
        <code className="pair-fingerprint">{pairing.hostFingerprint}</code>
        <div className="pair-copy-actions">
          <button className="quiet-button" onClick={() => void navigator.clipboard?.writeText(pairing.code)}>Copy code</button>
          <button className="quiet-button" onClick={() => void navigator.clipboard?.writeText(pairing.hostFingerprint)}>Copy fingerprint</button>
        </div>
      </div> : null}
      {error && <p className="pair-dialog-error" role="alert">{error}</p>}
      <div className="pair-dialog-actions">
        <button className="quiet-button" onClick={onClose}>Close</button>
        <button className="primary-button" disabled={pending} onClick={() => void generate()}>{pending ? 'Generating…' : pairing ? 'Generate another code' : 'Generate pairing code'}</button>
      </div>
      <p className="pair-dialog-foot">Only the TLS fingerprint is reusable. The code expires after five minutes and can be used once.</p>
    </section>
  </div>;
}
