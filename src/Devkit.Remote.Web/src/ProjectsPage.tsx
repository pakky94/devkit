import { Icon } from './components/Icon';
import { WorktreeActionsMenu } from './WorktreeActionsMenu';
import type { ProjectTreeItem } from './types';

export type ProjectAction =
  | { kind: 'add'; path?: string }
  | { kind: 'edit'; project: ProjectTreeItem }
  | { kind: 'worktree'; project: ProjectTreeItem }
  | { kind: 'worktree-settings' };

type Props = {
  projects: ProjectTreeItem[] | null;
  message: string;
  readOnly: boolean;
  onAction: (action: ProjectAction) => void;
  onOpenWorkspace: (path: string) => void;
  onOpenTerminal: (path: string) => void;
  onReload: () => void;
  onRemoveWorktree: (project: ProjectTreeItem, path: string, deleteFolder: boolean) => void;
};

export function ProjectsPage({ projects, message, readOnly, onAction, onOpenWorkspace, onOpenTerminal, onReload, onRemoveWorktree }: Props) {
  return <section className="section-block" aria-label="Registered projects">
    <div className="section-heading">
      <h2>Registered projects {projects && <span className="muted-count">{projects.length}</span>}</h2>
      {!readOnly && <div className="project-card-actions">
        <button className="outline-button" onClick={() => onAction({ kind: 'worktree-settings' })}>Worktree settings</button>
        <button className="outline-button" onClick={() => onAction({ kind: 'add' })}><Icon name="plus" /> Add project</button>
      </div>}
    </div>
    {!projects ? <div className="empty-panel" role="status">
      {message} <button className="outline-button" onClick={onReload}>Refresh projects</button>
    </div> : projects.length === 0 ? <div className="empty-panel">
      <div>
        <h3>No projects registered</h3>
        <p>{readOnly ? 'Add projects on this host to see them here.' : 'Add a host folder or Git repository to open its workspaces here.'}</p>
      </div>
    </div> : <>
      {message && <p className="action-error" role="alert">{message} <button className="outline-button" onClick={onReload}>Retry</button></p>}
      <div className="project-grid registered-project-grid">
        {projects.map(project => <article className="project-card" key={project.path} aria-label={project.name || project.path}>
          <div className="project-card-top">
            <span className="project-icon"><Icon name="folder" /></span>
            <span className={`directory-tag ${project.isGit ? 'git-tag' : ''}`}>{project.isGit ? 'GIT REPOSITORY' : 'FOLDER'}</span>
          </div>
          <h3>{project.name || project.path}</h3>
          <p title={project.path}>{project.path}</p>
          <ul className="project-workspaces">
            {project.workspaces.map(workspace => <li key={workspace.path}>
              <button onClick={() => onOpenWorkspace(workspace.path)} title={workspace.path}>
                <Icon name={workspace.isMain ? 'folder' : 'branch'} />
                <span>{workspace.isMain ? (project.isGit ? 'Main workspace' : 'Open workspace') : workspace.name}</span>
                {workspace.branch && <small>{workspace.branch}</small>}
              </button>
              <button onClick={() => onOpenTerminal(workspace.path)} title="Open terminal" aria-label={`Open terminal in ${workspace.path}`}>
                <Icon name="terminal" />
              </button>
              {!readOnly && project.isGit && !workspace.isMain &&
                <WorktreeActionsMenu project={project} path={workspace.path} onRemove={onRemoveWorktree} />}
            </li>)}
          </ul>
          {!readOnly && <div className="project-card-actions">
            {project.isGit && <button className="outline-button" onClick={() => onAction({ kind: 'worktree', project })}>
              <Icon name="plus" /> New worktree
            </button>}
            <button className="outline-button" onClick={() => onAction({ kind: 'edit', project })}>Edit project</button>
          </div>}
        </article>)}
      </div>
    </>}
  </section>;
}
