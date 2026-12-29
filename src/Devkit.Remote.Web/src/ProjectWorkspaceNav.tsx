import { Icon } from './components/Icon';
import type { ConnectionState, ProjectTreeItem, SessionEntry, SessionSnapshot } from './types';

type Props = {
  snapshot: SessionSnapshot | null;
  connection: ConnectionState;
  sessionId: string | null;
  projects: ProjectTreeItem[];
  workspacePath: string | null;
  onSelectWorkspace: (path: string) => void;
  onSelectSession: (session: SessionEntry) => void;
  onRegisterProject: (path: string) => Promise<boolean>;
  onUnregisterProject: (path: string) => Promise<void>;
  readOnly?: boolean;
};

export function ProjectWorkspaceNav({ snapshot, connection, sessionId, projects, workspacePath, onSelectWorkspace, onSelectSession, onRegisterProject, onUnregisterProject, readOnly = false }: Props) {
  const sessions = snapshot?.sessions ?? [];
  const workspaces = projects.flatMap(project => project.workspaces.map(workspace => ({ ...workspace, project })));
  const unassigned = sessions.filter(session => !workspaces.some(workspace => workspace.path === session.directory));
  return (
    <nav className="project-workspace-nav" aria-label="Projects and workspaces">
      <div className="list-heading"><span>PROJECT WORKSPACES</span><span>{projects.length}</span></div>
      {connection.message && <div className="session-state" role="status"><span className="loading-spinner small" />{connection.message}</div>}
      {projects.map(project => (
        <section className="project-tree" key={project.path}>
          <div className="project-tree-heading">
            <Icon name="folder" />
            <strong title={project.path}>{project.name}</strong>
            {!readOnly && <button type="button" aria-label={`Unregister ${project.name}`} title="Remove from project list" onClick={() => onUnregisterProject(project.path)}>×</button>}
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
              {!readOnly && <button className="unassigned-register" title="Register this session's folder as a project" onClick={() => void onRegisterProject(session.directory)}>＋</button>}
            </div>
          </li>
        ))}</ul>
      </section>
    </nav>
  );
}

