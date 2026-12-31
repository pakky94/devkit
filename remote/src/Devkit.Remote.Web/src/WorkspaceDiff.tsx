import { useEffect, useMemo, useState } from 'react';
import { api } from './api';
import { Icon } from './components/Icon';

type ChangedFile = { path: string; staged: boolean; unstaged: boolean; untracked: boolean };
type FileNode = { name: string; path: string; children: FileNode[]; file?: ChangedFile };

function fileTree(files: ChangedFile[]): FileNode[] {
  const roots: FileNode[] = [];
  for (const file of files) {
    const parts = file.path.split('/');
    let nodes = roots;
    let path = '';
    parts.forEach((name, index) => {
      path = path ? `${path}/${name}` : name;
      const isFile = index === parts.length - 1;
      // Git can report a deleted file and new children under the same path.
      let node = nodes.find(item => item.name === name && Boolean(item.file) === isFile);
      if (!node) {
        node = { name, path, children: [], file: isFile ? file : undefined };
        nodes.push(node);
      }
      nodes = node.children;
    });
  }
  return roots;
}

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

async function fetchDiff(workspacePath: string, signal: AbortSignal, file?: string) {
  const url = new URL(`${api}/workspace-diff`, location.href);
  url.searchParams.set('workspacePath', workspacePath);
  if (file) url.searchParams.set('file', file);
  const response = await fetch(url, { signal });
  const body = await response.json();
  if (!response.ok) throw new Error(body.error ?? body.detail ?? body.title ?? 'Could not load workspace changes.');
  return body;
}

export function WorkspaceChanges({ workspacePath, isCurrent, onOpen, refresh, onRefresh }: {
  workspacePath: string;
  isCurrent: (path: string) => boolean;
  onOpen: (path: string) => void;
  refresh: number;
  onRefresh: () => void;
}) {
  const [files, setFiles] = useState<ChangedFile[]>([]);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set());

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError('');
    void fetchDiff(workspacePath, controller.signal).then(body => {
      if (!controller.signal.aborted) setFiles(body.files ?? []);
    }).catch(reason => {
      if (!controller.signal.aborted) setError(reason instanceof Error ? reason.message : 'Could not load workspace changes.');
    }).finally(() => {
      if (!controller.signal.aborted) setLoading(false);
    });
    return () => controller.abort();
  }, [workspacePath, refresh]);
  const tree = useMemo(() => fileTree(files), [files]);
  function renderTree(nodes: FileNode[], depth = 0): React.ReactNode {
    return nodes.map(node => {
      const isFile = !!node.file;
      const open = expanded.has(node.path);
      return <div key={`${isFile ? 'file' : 'folder'}:${node.path}`}>
        <button type="button" className="workspace-tree-row" style={{ paddingLeft: 8 + depth * 14 }}
          aria-expanded={isFile ? undefined : open} aria-current={isFile && isCurrent(node.path) ? 'true' : undefined}
          onClick={() => isFile
            ? onOpen(node.path)
            : setExpanded(current => { const next = new Set(current); if (next.has(node.path)) next.delete(node.path); else next.add(node.path); return next; })}>
          <span className="workspace-change-chevron" aria-hidden="true">{!isFile && (open ? '⌄' : '›')}</span>
          <Icon name={isFile ? 'file' : 'folder'} />
          <span className="workspace-change-name" title={node.path}>{node.name}</span>{' '}
          {node.file && <span className="workspace-change-markers">
            {node.file.staged && <span className="change-staged" role="img" aria-label="Staged" title="Staged">✓</span>}{' '}
            {node.file.unstaged && <span className="change-unstaged" role="img" aria-label="Unstaged" title="Unstaged">~</span>}{' '}
            {node.file.untracked && <span role="img" aria-label="Untracked" title="Untracked">?</span>}
          </span>}
        </button>
        {!isFile && open && renderTree(node.children, depth + 1)}
      </div>;
    });
  }

  return <>
    <header className="workspace-tool-heading">
      <strong>Changed files <small className="workspace-tool-count">{files.length}</small></strong>
      <button type="button" className="outline-button" disabled={loading} onClick={onRefresh}>Refresh</button>
    </header>
    <nav className="workspace-tool-list" aria-label="Changed files">
      {renderTree(tree)}
      {error && <p className="action-error" role="alert">{error}</p>}
      {!files.length && !error && <p role="status">{loading ? 'Checking for changes…' : 'Working tree is clean'}</p>}
    </nav>
  </>;
}

export function WorkspaceDiff({ workspacePath, file, refresh, active }: {
  workspacePath: string; file: string; refresh: number; active: boolean;
}) {
  const [loaded, setLoaded] = useState<{ file: string; refresh: number; diff: string; error?: string } | null>(null);
  const [wrapLines, setWrapLines] = useState(false);
  const current = loaded?.file === file && loaded.refresh === refresh ? loaded : null;
  useEffect(() => {
    if (!active || current) return;
    const controller = new AbortController();
    void fetchDiff(workspacePath, controller.signal, file).then(body => {
      if (!controller.signal.aborted) setLoaded({ file, refresh, diff: body.diff ?? '' });
    }).catch(reason => {
      if (controller.signal.aborted) return;
      setLoaded({ file, refresh, diff: '', error: reason instanceof Error ? reason.message : 'Could not load workspace changes.' });
    });
    return () => controller.abort();
  }, [workspacePath, file, refresh, active, current]);
  const diff = current?.diff ?? '';
  const coloredDiff = useMemo(() => colorDiff(diff), [diff]);
  return <section className="workspace-tool-preview" aria-label={`Changes to ${file}`}>
    <header className="workspace-tool-heading">
      <div className="workspace-tool-filename"><Icon name="diff" /><strong title={file}>{file}</strong></div>
      <div className="workspace-tool-actions">
        <button type="button" className="text-button" aria-pressed={wrapLines} onClick={() => setWrapLines(value => !value)}>Wrap lines</button>
        <small>Unified diff</small>
      </div>
    </header>
    {current?.error && <p className="action-error" role="alert">{current.error}</p>}
    <pre key={file} tabIndex={0} className={`workspace-tool-code workspace-diff-code${wrapLines ? ' wrap-lines' : ''}`} aria-label="Unified diff">
      {!current ? 'Loading diff…' : !current.error && (diff ? coloredDiff : 'No text changes.')}
    </pre>
  </section>;
}
