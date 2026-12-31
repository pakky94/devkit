import { useEffect, useRef, useState } from 'react';
import { Icon } from './components/Icon';
import type { ProjectTreeItem } from './types';

type Props = {
  project: ProjectTreeItem;
  path: string;
  sidebar?: boolean;
  contextMenuVersion?: number;
  onRemove: (project: ProjectTreeItem, path: string, deleteFolder: boolean) => void;
};

export function WorktreeActionsMenu({ project, path, sidebar = false, contextMenuVersion, onRemove }: Props) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (contextMenuVersion !== undefined && contextMenuVersion > 0) setOpen(true);
  }, [contextMenuVersion]);

  useEffect(() => {
    if (!open) return;
    function dismiss(event: PointerEvent | KeyboardEvent) {
      if (event instanceof KeyboardEvent && event.key === 'Escape') setOpen(false);
      if (event instanceof PointerEvent && event.target instanceof Node && !root.current?.contains(event.target))
        setOpen(false);
    }
    document.addEventListener('pointerdown', dismiss);
    document.addEventListener('keydown', dismiss);
    return () => {
      document.removeEventListener('pointerdown', dismiss);
      document.removeEventListener('keydown', dismiss);
    };
  }, [open]);

  return <div ref={root} className={`worktree-actions ${sidebar ? 'sidebar-worktree-actions' : ''}`}
    onContextMenu={event => { event.preventDefault(); setOpen(true); }}>
    <button type="button" className={sidebar ? 'sidebar-project-action' : 'workspace-actions-trigger'}
      aria-label={`Worktree actions for ${path}`} title="Worktree actions" aria-haspopup="menu" aria-expanded={open}
      onClick={() => setOpen(value => !value)}>
      <Icon name="dots" />
    </button>
    {open && <div className="worktree-actions-menu" role="menu" aria-label={`Worktree actions for ${path}`}>
      <button type="button" role="menuitem" onClick={() => { setOpen(false); onRemove(project, path, false); }}>
        Remove link <small>Keep folder and files</small>
      </button>
      <button type="button" role="menuitem" className="worktree-delete-action"
        onClick={() => { setOpen(false); onRemove(project, path, true); }}>
        Remove &amp; delete folder <small>Delete the worktree files</small>
      </button>
    </div>}
  </div>;
}
