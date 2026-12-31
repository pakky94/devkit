import { useRef, useState, type RefObject } from 'react';
import { WorkspaceWindows } from '../src/WorkspaceWindows';
import type { FileEditorHandle } from '../src/WorkspaceFileEditor';
import type { WorkspaceLayout } from '../src/types';
import { createEmptyWorkspaceLayout } from '../src/workspaceLayout';

export function WorkspaceFixture({ path = '/repo', fileBrowser }: {
  path?: string;
  fileBrowser?: RefObject<FileEditorHandle | null>;
}) {
  const [layout, setLayout] = useState<WorkspaceLayout | null>(createEmptyWorkspaceLayout);
  const localFileBrowser = useRef<FileEditorHandle>(null);
  return <WorkspaceWindows workspacePath={path} layout={layout} setLayout={setLayout}
    connection={{ snapshot: null, message: '' }} sessions={[]} selectedSessionId={null} layoutError=""
    onOpenSession={() => undefined} terminalCwd={null} onClearTerminal={() => undefined}
    onCreateSession={async () => { throw new Error('Unexpected session creation'); }}
    fileBrowser={fileBrowser ?? localFileBrowser} canReviewChanges />;
}
