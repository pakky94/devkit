import { useEffect, useMemo, useRef, useState } from 'react';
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
      let node = nodes.find(item => item.name === name);
      if (!node) { node = { name, path, children: [] }; nodes.push(node); }
      if (index === parts.length - 1) node.file = file;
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

export function WorkspaceDiff({ workspacePath }: { workspacePath: string }) {
  const [files, setFiles] = useState<ChangedFile[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [diff, setDiff] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const [view, setView] = useState<'list' | 'tree'>('list');
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set());
  const [wrapLines, setWrapLines] = useState(false);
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
  const tree = useMemo(() => fileTree(files), [files]);
  function renderTree(nodes: FileNode[], depth = 0): React.ReactNode {
    return nodes.map(node => {
      const isFile = !!node.file;
      const open = expanded.has(node.path);
      return <div key={node.path}>
        <button type="button" className="workspace-tree-row" style={{ paddingLeft: 8 + depth * 14 }}
          aria-expanded={isFile ? undefined : open} aria-current={isFile && node.path === selected ? 'true' : undefined}
          onClick={() => isFile
            ? (setSelected(node.path), void load(node.path))
            : setExpanded(current => { const next = new Set(current); if (next.has(node.path)) next.delete(node.path); else next.add(node.path); return next; })}>
          <Icon name={isFile ? 'file' : 'folder'} />
          <span className="workspace-change-label">{node.name}
            {node.file && <span className="workspace-change-badges">
              {node.file.staged && <small className="change-staged">Staged</small>}
              {node.file.unstaged && <small className="change-unstaged">Unstaged</small>}
              {node.file.untracked && <small>Untracked</small>}
            </span>}
          </span>
        </button>
        {!isFile && open && renderTree(node.children, depth + 1)}
      </div>;
    });
  }

  return <section className="workspace-tool" aria-label="Review workspace changes">
    <div className="workspace-tool-body">
      <aside className="workspace-tool-sidebar">
        <header className="workspace-tool-heading">
          <strong>Changed files <small className="workspace-tool-count">{files.length}</small></strong>
          <div className="workspace-tool-actions">
            <button type="button" className="text-button" aria-pressed={view === 'list'} onClick={() => setView('list')}>List</button>
            <button type="button" className="text-button" aria-pressed={view === 'tree'} onClick={() => setView('tree')}>Tree</button>
            <button type="button" className="outline-button" disabled={loading} onClick={() => void load(undefined, selected)}>Refresh</button>
          </div>
        </header>
        <nav className="workspace-tool-list" aria-label="Changed files">
          {view === 'list' && files.map(file => <button key={file.path} type="button" aria-current={file.path === selected ? 'true' : undefined}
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
          {view === 'tree' && renderTree(tree)}
          {!files.length && <p role="status">{loading ? 'Checking for changes…' : !error && 'No changed files.'}</p>}
        </nav>
      </aside>
      <div className="workspace-tool-preview">
        {selected && <header className="workspace-tool-heading"><div className="workspace-tool-filename"><Icon name="diff" /><strong title={selected}>{selected}</strong></div>
          <div className="workspace-tool-actions">
            <button type="button" className="text-button" aria-pressed={wrapLines} onClick={() => setWrapLines(value => !value)}>Wrap lines</button>
            <small>Unified diff</small>
          </div>
        </header>}
        {error && <p className="action-error" role="alert">{error}</p>}
        {selected ? <pre ref={preview} tabIndex={0} className={`workspace-tool-code workspace-diff-code${wrapLines ? ' wrap-lines' : ''}`} aria-label="Unified diff">{loading ? 'Loading diff…' : !error && (diff ? coloredDiff : 'No text changes.')}</pre>
          : <div className="workspace-tool-empty"><Icon name="diff" /><strong>{loading ? 'Checking for changes…' : error ? 'Changes unavailable' : 'Working tree is clean'}</strong><p>Staged, unstaged, and untracked files appear here.</p></div>}
      </div>
    </div>
  </section>;
}
