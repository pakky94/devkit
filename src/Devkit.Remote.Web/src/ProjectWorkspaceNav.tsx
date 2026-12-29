import { Icon } from './components/Icon';
import type { ProjectAction } from './ProjectsPage';
import type { ConnectionState, ProjectTreeItem, SessionEntry, SessionSnapshot } from './types';

type Props = {
  snapshot: SessionSnapshot | null;
  connection: ConnectionState;
  sessionId: string | null;
  projects: ProjectTreeItem[];
  workspacePath: string | null;
  onSelectWorkspace: (path: string) => void;
  onSelectSession: (session: SessionEntry) => void;
  onProjectAction: (action: ProjectAction) => void;
  readOnly?: boolean;
};

export function ProjectWorkspaceNav({ snapshot, connection, sessionId, projects, workspacePath, onSelectWorkspace, onSelectSession, onProjectAction, readOnly = false }: Props) {
  const sessions = snapshot?.sessions ?? [];
  const workspaces = projects.flatMap(project => project.workspaces.map(workspace => ({ ...workspace, project })));
  const unassigned = sessions.filter(session => !workspaces.some(workspace => workspace.path === session.directory));
  return (
    <nav className="project-workspace-nav" aria-label="Projects and workspaces">
      <div className="list-heading">
        <span>PROJECT WORKSPACES</span>
        {!readOnly && <button className="sidebar-project-action" aria-label="Add project" title="Add project" onClick={() => onProjectAction({ kind: 'add' })}><Icon name="plus" /></button>}
      </div>
      {connection.message && <div className="session-state" role="status"><span className="loading-spinner small" />{connection.message}</div>}
      {projects.map(project => (
        <section className="project-tree" key={project.path}>
          <div className="project-tree-heading">
            <Icon name="folder" />
            <strong title={project.path}>{project.name || project.path}</strong>
            {!readOnly && project.isGit && <button className="sidebar-project-action" aria-label={`New worktree for ${project.name || project.path}`} title="New worktree" onClick={() => onProjectAction({ kind: 'worktree', project })}><Icon name="plus" /></button>}
            {!readOnly && <button className="sidebar-project-action" aria-label={`Edit ${project.name || project.path}`} title="Edit project" onClick={() => onProjectAction({ kind: 'edit', project })}><Icon name="dots" /></button>}
          </div>
          <ul>{project.workspaces.map(workspace => (
            <li key={workspace.path}>
              <button className={`workspace-tree-button ${workspacePath === workspace.path ? 'active' : ''}`} aria-current={workspacePath === workspace.path ? 'page' : undefined} onClick={() => onSelectWorkspace(workspace.path)}>
                <span className={`workspace-tree-mark ${workspace.isMain ? 'main' : ''}`} />
                <span><strong>{workspace.isMain ? 'Main' : workspace.name}</strong><small>{workspace.isMain ? project.path : workspace.branch || workspace.path}</small></span>
                <span className="workspace-tree-count">{sessions.filter(session => session.directory === workspace.path).length || ''}</span>
              </button>
            </li>
          ))}</ul>
        </section>
      ))}
      {!projects.length && !connection.message && <div className="list-empty">{readOnly ? 'No registered projects on this host.' : 'No projects yet.'}{!readOnly && <small>Open Projects to register a folder or repository.</small>}</div>}
      <section className="unassigned-tree">
        <div className="project-tree-heading"><Icon name="terminal" /><strong>Unassigned</strong><span>{snapshot ? unassigned.length : '—'}</span></div>
        {!snapshot && <div className="session-state"><span className="loading-spinner small" />Loading sessions…</div>}
        {snapshot && unassigned.length === 0 && <p className="unassigned-empty">Sessions outside registered workspaces will appear here.</p>}
        <ul>{unassigned.map(session => (
          <li key={session.id}>
            <div className="unassigned-session">
              <button className="workspace-tree-button" aria-current={session.id === sessionId ? 'true' : undefined} onClick={() => onSelectSession(session)}>
                <span className={`session-status ${session.status === 'running' ? 'running' : ''}`} />
                <span><strong>{session.title || 'Untitled session'}</strong><small>{session.directory}</small></span>
              </button>
              {!readOnly && <button className="unassigned-register" aria-label={`Add project for ${session.title || session.directory}`} title="Add this session’s folder as a project" onClick={() => onProjectAction({ kind: 'add', path: session.directory })}>＋</button>}
            </div>
          </li>
        ))}</ul>
      </section>
    </nav>
  );
}

