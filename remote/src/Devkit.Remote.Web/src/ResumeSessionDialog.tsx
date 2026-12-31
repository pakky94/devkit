import { useEffect, useState } from 'react';
import { api, errorMessage } from './api';
import { Icon } from './components/Icon';
import type { SessionEntry, WorkspaceSessionPage } from './types';

type Props = {
  workspacePath: string;
  onResume: (session: SessionEntry) => void;
  onClose: () => void;
};

export function ResumeSessionDialog({ workspacePath, onResume, onClose }: Props) {
  const [search, setSearch] = useState('');
  const [sessions, setSessions] = useState<SessionEntry[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState('');
  const [searchVersion, setSearchVersion] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      setLoading(true);
      setSessions([]);
      setNextCursor(null);
      setError('');
      try {
        const url = new URL(`${api}/workspace-sessions`, location.href);
        url.searchParams.set('workspacePath', workspacePath);
        if (search.trim()) url.searchParams.set('search', search.trim());
        const response = await fetch(url, { signal: controller.signal });
        const page = await response.json() as WorkspaceSessionPage & { error?: string; title?: string };
        if (!response.ok) throw new Error(page.error || page.title || `Session search failed (${response.status}).`);
        if (!controller.signal.aborted) {
          setSessions(page.sessions);
          setNextCursor(page.nextCursor);
        }
      } catch (failure) {
        if (!controller.signal.aborted)
          setError(errorMessage(failure, 'Could not search this workspace’s sessions.'));
      } finally {
        if (!controller.signal.aborted) setLoading(false);
      }
    }, searchVersion === 0 && !search ? 0 : 180);
    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [search, searchVersion, workspacePath]);

  async function loadMore() {
    if (!nextCursor || loadingMore) return;
    setLoadingMore(true);
    setError('');
    try {
      const url = new URL(`${api}/workspace-sessions`, location.href);
      url.searchParams.set('workspacePath', workspacePath);
      url.searchParams.set('cursor', nextCursor);
      const response = await fetch(url);
      const page = await response.json() as WorkspaceSessionPage & { error?: string; title?: string };
      if (!response.ok) throw new Error(page.error || page.title || `Session search failed (${response.status}).`);
      setSessions(current => [...current, ...page.sessions.filter(session => !current.some(item => item.id === session.id))]);
      setNextCursor(page.nextCursor);
    } catch (failure) {
      setError(errorMessage(failure, 'Could not load more workspace sessions.'));
    } finally {
      setLoadingMore(false);
    }
  }

  return <div className="pair-dialog-backdrop resume-dialog-backdrop" onMouseDown={event => {
    if (event.target === event.currentTarget) onClose();
  }}>
    <section className="pair-dialog resume-dialog" role="dialog" aria-modal="true" aria-labelledby="resume-dialog-title">
      <button className="pair-dialog-close" aria-label="Close resume session dialog" onClick={onClose}>×</button>
      <p className="eyebrow">WORKSPACE SESSION</p>
      <h2 id="resume-dialog-title">Resume a session</h2>
      <p className="pair-dialog-copy">Search OpenCode sessions in this workspace folder. Only sessions you choose will be added to its tabs.</p>
      <label className="resume-search">
        <span>Search sessions in this folder</span>
        <div><Icon name="search" /><input
          type="search"
          value={search}
          onChange={event => { setSearch(event.target.value); setSearchVersion(version => version + 1); }}
          placeholder="Search session titles…"
          autoFocus
        /></div>
      </label>
      <p className="resume-workspace-path" title={workspacePath}>{workspacePath}</p>
      <div className="resume-session-results" aria-live="polite">
        {loading && <p className="resume-state">Searching sessions…</p>}
        {!loading && !error && sessions.length === 0 && <p className="resume-state">No matching sessions in this workspace.</p>}
        {sessions.map(session => <button className="resume-session-row" key={session.id} onClick={() => onResume(session)}>
          <span className={`session-status ${session.status === 'running' ? 'running' : ''}`} />
          <span><strong>{session.title || 'Untitled session'}</strong><small>{session.status}</small></span>
          <span className="resume-session-action">Resume</span>
        </button>)}
      </div>
      {error && <p className="pair-dialog-error" role="alert">{error}</p>}
      <div className="pair-dialog-actions">
        <button className="quiet-button" onClick={onClose}>Cancel</button>
        {nextCursor && <button className="primary-button" disabled={loadingMore} onClick={() => void loadMore()}>{loadingMore ? 'Loading…' : 'Load more'}</button>}
      </div>
    </section>
  </div>;
}
