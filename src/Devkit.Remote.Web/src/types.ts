export interface ProjectEntry {
  name: string;
  path: string;
  isGit: boolean;
}

export interface WorkspaceEntry {
  path: string;
  name: string;
  branch: string | null;
  isMain: boolean;
}

export interface ProjectTreeItem {
  name: string;
  path: string;
  isGit: boolean;
  workspaces: WorkspaceEntry[];
}

export interface WorktreeEntry {
  path: string;
  branch: string | null;
}

export interface SessionEntry {
  id: string;
  title: string;
  directory: string;
  status: string;
}

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant';
  text: string;
  tools?: ToolInvocation[];
  kind?: 'compaction';
}

export interface ToolInvocation {
  id: string;
  name: string;
  status: string;
  input: string;
  output: string;
}

export interface InputRequest {
  id: string;
  kind: string;
  title: string;
  resources: string[];
  fields?: QuestionField[];
}

export interface QuestionOption {
  value: string;
  label: string;
  description?: string | null;
}

export interface QuestionField {
  key: string;
  type: string;
  title?: string | null;
  description?: string | null;
  required?: boolean | null;
  multiple: boolean;
  custom?: boolean | null;
  hidden: boolean;
  when: boolean;
  options: QuestionOption[];
}
export type FormValue = string | number | boolean | string[];

export interface SessionDetails {
  session: SessionEntry;
  messages: ChatMessage[];
  requests: InputRequest[];
  olderCursor: string | null;
}

export interface SessionMessagePage {
  messages: ChatMessage[];
  olderCursor: string | null;
}

export interface SessionSnapshot {
  sessions: SessionEntry[];
  selected: SessionDetails | null;
  selectionUnavailable: boolean;
}

export interface ConnectionState {
  snapshot: SessionSnapshot | null;
  message: string;
}

export interface WorkspaceWindow {
  id: string;
  kind: 'session' | 'terminal';
  sessionId: string | null;
  shellId: string | null;
  title: string | null;
}

export interface WorkspacePane {
  id: string;
  windowIds: string[];
  activeWindowId: string | null;
}

export interface WorkspaceLayout {
  windows: WorkspaceWindow[];
  panes: WorkspacePane[];
  closedSessionIds: string[];
  splitDirection: 'horizontal' | 'vertical' | null;
  splitRatio: number;
}
