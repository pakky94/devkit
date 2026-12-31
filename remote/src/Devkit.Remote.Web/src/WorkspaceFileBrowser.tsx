import { useEffect, useState } from 'react';
import { api } from './api';
import { Icon } from './components/Icon';

type Entry = { name: string; isDirectory: boolean; readable: boolean };
type Directory = { entries?: Entry[]; error?: string };
type Props = {
  workspacePath: string;
  isCurrent: (path: string) => boolean;
  onOpen: (path: string) => void;
};

export function WorkspaceFileBrowser(props: Props) {
  const [refresh, setRefresh] = useState(0);
  return <>
    <header className="workspace-tool-heading">
      <strong>Workspace files</strong>
      <small>Root</small>
      <button type="button" className="outline-button" onClick={() => setRefresh(value => value + 1)}>Refresh</button>
    </header>
    <FileTree key={refresh} {...props} />
  </>;
}

function FileTree({ workspacePath, isCurrent, onOpen }: Props) {
  const [directories, setDirectories] = useState(() => new Map<string, Directory>());
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set());

  async function load(path: string) {
    setDirectories(current => new Map(current).set(path, {}));
    try {
      const url = new URL(`${api}/workspace-files`, location.href);
      url.searchParams.set('workspacePath', workspacePath);
      url.searchParams.set('directory', path);
      const response = await fetch(url);
      const body = await response.json();
      if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not list directory.');
      setDirectories(current => new Map(current).set(path, { entries: body.entries ?? [] }));
    } catch (reason) {
      setDirectories(current => new Map(current).set(path, {
        error: reason instanceof Error ? reason.message : 'Could not list directory.',
      }));
    }
  }

  useEffect(() => { void load(''); }, [workspacePath]);

  function toggleFolder(path: string) {
    const open = expanded.has(path);
    const directory = directories.get(path);
    if (!open && (!directory || directory.error)) void load(path);
    setExpanded(current => {
      const next = new Set(current);
      if (open) next.delete(path);
      else next.add(path);
      return next;
    });
  }

  function renderDirectory(parent: string, depth = 0): React.ReactNode {
    const directory = directories.get(parent);
    if (directory?.error) return <p className="action-error" role="alert">{directory.error} <button className="text-button" onClick={() => void load(parent)}>Retry</button></p>;
    if (!directory?.entries) return <p role="status">Loading directory…</p>;
    if (!directory.entries.length) return <p role="status">Empty directory.</p>;
    return directory.entries.map(entry => {
      const path = parent ? `${parent}/${entry.name}` : entry.name;
      const unavailable = !entry.isDirectory && !entry.readable;
      const open = expanded.has(path);
      return <div key={path}>
        <div className="workspace-browser-row" style={{ paddingLeft: 8 + depth * 14 }}>
          {entry.isDirectory && <button type="button" className="workspace-tree-toggle" aria-label={`${open ? 'Collapse' : 'Expand'} ${entry.name}`} aria-expanded={open}
            onClick={() => toggleFolder(path)}>{open ? '⌄' : '›'}</button>}
          <button type="button" className="workspace-entry-button" title={path} disabled={unavailable}
            aria-expanded={entry.isDirectory ? open : undefined} aria-current={!entry.isDirectory && isCurrent(path) ? 'true' : undefined}
            onClick={() => entry.isDirectory ? toggleFolder(path) : onOpen(path)}>
            <Icon name={entry.isDirectory ? 'folder' : 'file'} /><span>{entry.name}</span>{unavailable && <small>Unavailable</small>}
          </button>
        </div>
        {entry.isDirectory && open && renderDirectory(path, depth + 1)}
      </div>;
    });
  }

  return <nav className="workspace-tool-list" aria-label="Workspace entries">{renderDirectory('')}</nav>;
}
