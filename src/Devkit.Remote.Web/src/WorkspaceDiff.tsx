import { useEffect, useMemo, useRef, useState } from 'react';
import { api } from './api';
import { Icon } from './components/Icon';

type ChangedFile = { path: string; staged: boolean; unstaged: boolean; untracked: boolean };

function colorDiff(diff: string) {
  const lines = diff.split(/(?<=\n)/);
  if (lines.length > 10_000) return diff;
  let inHunk = false;
  return lines.map((line, index) => {
    if (line.startsWith('diff --git ')) inHunk = false;
    if (line.startsWith('@@')) {
      inHunk = true;
      return <span key={index} className="diff-hunk">{line}</span>;
    }
    const kind = !inHunk ? 'diff-meta' : line.startsWith('+') ? 'diff-added' : line.startsWith('-') ? 'diff-removed' : undefined;
    return kind ? <span key={index} className={kind}>{line}</span> : line;
  });
}

export function WorkspaceDiff({ workspacePath }: { workspacePath: string }) {
  const [files, setFiles] = useState<ChangedFile[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [diff, setDiff] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const request = useRef<AbortController | null>(null);
  const preview = useRef<HTMLPreElement>(null);

  async function load(file?: string, preferred?: string | null) {
    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    setLoading(true);
    setError('');
    try {
      const url = new URL(`${api}/workspace-diff`, location.href);
      url.searchParams.set('workspacePath', workspacePath);
      if (file) url.searchParams.set('file', file);
      const response = await fetch(url, { signal: controller.signal });
      const body = await response.json();
      if (controller.signal.aborted) return;
      if (!response.ok) throw new Error(body.error ?? body.detail ?? body.title ?? 'Could not load workspace changes.');
      if (file) {
        setDiff(body.diff ?? '');
      } else {
        const nextFiles: ChangedFile[] = body.files ?? [];
        setFiles(nextFiles);
        const next = nextFiles.find(item => item.path === preferred) ?? nextFiles[0];
        setSelected(next?.path ?? null);
        if (next) await load(next.path);
      }
    } catch (reason) {
      if (!controller.signal.aborted) setError(reason instanceof Error ? reason.message : 'Could not load workspace changes.');
    } finally {
      if (!controller.signal.aborted) setLoading(false);
    }
  }

  useEffect(() => {
    void load();
    return () => request.current?.abort();
  }, [workspacePath]);
  useEffect(() => { preview.current?.scrollTo?.(0, 0); }, [selected]);
  const coloredDiff = useMemo(() => colorDiff(diff), [diff]);

  return <section className="workspace-tool" aria-label="Review workspace changes">
    <div className="workspace-tool-body">
      <aside className="workspace-tool-sidebar">
        <header className="workspace-tool-heading">
          <strong>Changed files <small className="workspace-tool-count">{files.length}</small></strong>
          <button type="button" className="outline-button" disabled={loading} onClick={() => void load(undefined, selected)}>Refresh</button>
        </header>
        <nav className="workspace-tool-list" aria-label="Changed files">
          {files.map(file => <button key={file.path} type="button" aria-current={file.path === selected ? 'true' : undefined}
            onClick={() => { setSelected(file.path); void load(file.path); }}>
            <Icon name="file" />
            <span className="workspace-change-label">{file.path}
              <span className="workspace-change-badges">
                {file.staged && <small className="change-staged">Staged</small>}
                {file.unstaged && <small className="change-unstaged">Unstaged</small>}
                {file.untracked && <small>Untracked</small>}
              </span>
            </span>
          </button>)}
          {!files.length && <p role="status">{loading ? 'Checking for changes…' : !error && 'No changed files.'}</p>}
        </nav>
      </aside>
      <div className="workspace-tool-preview">
        {selected && <header className="workspace-tool-heading"><div className="workspace-tool-filename"><Icon name="diff" /><strong title={selected}>{selected}</strong></div><small>Unified diff</small></header>}
        {error && <p className="action-error" role="alert">{error}</p>}
        {selected ? <pre ref={preview} tabIndex={0} className="workspace-tool-code workspace-diff-code" aria-label="Unified diff">{loading ? 'Loading diff…' : !error && (diff ? coloredDiff : 'No text changes.')}</pre>
          : <div className="workspace-tool-empty"><Icon name="diff" /><strong>{loading ? 'Checking for changes…' : error ? 'Changes unavailable' : 'Working tree is clean'}</strong><p>Staged, unstaged, and untracked files appear here.</p></div>}
      </div>
    </div>
  </section>;
}
