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

export interface SessionEntry {
  id: string;
  title: string;
  directory: string;
  status: string;
  model?: ModelSelection | null;
  agent?: string | null;
  parentId?: string | null;
  completionRules?: ComposerCompletionRule[] | null;
}

export interface ComposerCompletionRule {
  trigger: string;
  position: 'start' | 'word';
  suffix: string;
}

export interface ComposerSuggestion {
  name: string;
  insertText: string;
  kind: string;
  description?: string | null;
}

export interface ModelSelection {
  id: string;
  providerId: string;
  variant?: string | null;
}

export interface ModelOption extends ModelSelection {
  modelId: string;
  name: string;
  contextLimit: number;
  variants: string[];
}

export interface AgentOption {
  id: string;
  name: string;
  mode: string;
  description: string | null;
}

export interface SessionComposerOptions {
  models: ModelOption[];
  agents: AgentOption[];
  defaultModel?: ModelSelection | null;
  defaultAgent?: string | null;
  completionRules?: ComposerCompletionRule[] | null;
}

export type ComposerAttachment = { name: string; mime: string; url: string; kind: 'image' | 'file' };

export interface SessionDraft {
  text: string;
  attachments: ComposerAttachment[];
  model: ModelSelection | null;
  agent: string | null;
  sending: boolean;
  error: string;
  unconfirmedSession: SessionEntry | null;
  inspectionOpened?: boolean;
}

export interface SessionContextUsage {
  measured: number;
  limit: number;
  cacheInput: number;
  cacheRead: number;
  cacheWrite: number;
}

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant';
  text: string;
  tools?: ToolInvocation[];
  kind?: 'compaction';
  usage?: TokenUsage | null;
  images?: Array<{ name: string; mime: string; url: string }>;
}

export interface TokenUsage {
  input: number;
  output: number;
  reasoning: number;
  cacheRead: number;
  cacheWrite: number;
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

export interface WorkspaceSessionPage {
  sessions: SessionEntry[];
  nextCursor: string | null;
}

export interface SessionSnapshot {
  sessions: SessionEntry[];
  selected: SessionDetails | null;
  selectionUnavailable: boolean;
  children?: SessionEntry[];
  childrenUnavailable?: boolean;
  messagesUnavailable?: string;
}

export interface ConnectionState {
  snapshot: SessionSnapshot | null;
  message: string;
}

export interface WorkspaceWindow {
  filePath?: string | null;
  id: string;
  kind: 'session' | 'draft' | 'terminal' | 'files' | 'changes';
  sessionId: string | null;
  shellId: string | null;
  title: string | null;
  explicitlyOpened?: boolean;
  draft?: SessionDraft;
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
