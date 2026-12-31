import { useEffect, useRef, useState, type SetStateAction } from 'react';
import { api, errorMessage } from './api';
import type { WorkspaceLayout } from './types';
import { persistedWorkspaceLayout, removeImplicitSessionWindows, restoreBrowserTabs, restoreWorkspaceTools } from './workspaceLayout';

const SAVE_DELAY_MS = 120;

type Entry = {
  layout: WorkspaceLayout;
  persisted: WorkspaceLayout;
  supportsFileTabs: boolean;
  saving: boolean;
  saveTimer?: ReturnType<typeof setTimeout>;
  saveError: string;
  refreshing?: boolean;
  deferred?: SetStateAction<WorkspaceLayout | null>[];
};

type LayoutView = {
  path: string;
  layout: WorkspaceLayout | null;
  loadError: string;
  saveError: string;
  supportsFileTabs?: boolean;
};

export function useWorkspaceLayout(path: string | null) {
  const entries = useRef(new Map<string, Entry>());
  const [view, setView] = useState<LayoutView | null>(null);
  const [loadAttempt, retryLoad] = useState(0);

  function publish(path: string, entry: Entry) {
    const { layout, saveError, supportsFileTabs } = entry;
    setView(current => current?.path === path ? { path, layout, loadError: '', saveError, supportsFileTabs } : current);
  }

  useEffect(() => {
    if (!path) {
      setView(null);
      return;
    }

    let active = true;
    const previous = entries.current.get(path);
    if (previous && (previous.saving || previous.saveTimer !== undefined || previous.saveError)) {
      setView({ path, layout: previous.layout, loadError: '', saveError: previous.saveError, supportsFileTabs: previous.supportsFileTabs });
      return;
    }

    setView({ path, layout: null, loadError: '', saveError: '' });
    if (previous?.refreshing) return;
    if (previous) {
      previous.refreshing = true;
      previous.deferred ??= [];
    }
    const url = new URL(`${api}/workspace-layout`, location.href);
    url.searchParams.set('workspacePath', path);
    void (async () => {
      let layout: WorkspaceLayout | null = null;
      let supportsFileTabs = false;
      let loadError = '';
      try {
        const response = await fetch(url);
        if (!response.ok) {
          const detail = await response.json().catch(() => ({}));
          throw new Error(detail.error || `Workspace layout endpoint returned ${response.status}.`);
        }
        const { supportsFileTabs: advertised, ...saved } = await response.json() as WorkspaceLayout & { supportsFileTabs?: boolean };
        supportsFileTabs = advertised === true;
        layout = restoreWorkspaceTools(removeImplicitSessionWindows(saved));
      } catch (error) {
        loadError = errorMessage(error, 'Could not load this workspace layout.');
      }

      if (!active && !previous) return;
      if (previous) previous.refreshing = false;
      if (!layout) {
        setView(current => current?.path === path ? { path, layout: null, loadError, saveError: '' } : current);
        return;
      }
      const entry = {
        layout: restoreBrowserTabs(layout, previous?.layout, supportsFileTabs),
        persisted: layout, supportsFileTabs, saving: false, saveError: '',
      };
      entries.current.set(path, entry);
      // A send may finish while the host layout is reloading. Apply its edits to the refreshed layout.
      for (const update of previous?.deferred ?? []) updateEntry(path, entry, update);
      publish(path, entry);
    })();
    return () => { active = false; };
  }, [path, loadAttempt]);

  async function save(path: string, entry: Entry) {
    if (entry.saving) return;
    entry.saving = true;
    let submitted: WorkspaceLayout;
    // If the debounce elapsed during the PUT, send the newest layout now. Otherwise the timer will send it.
    do {
      submitted = entry.persisted;
      try {
        const response = await fetch(`${api}/workspace-layout`, {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ workspacePath: path, ...submitted }),
        });
        if (!response.ok) {
          const detail = await response.json().catch(() => ({}));
          throw new Error(detail.error || `Workspace layout endpoint returned ${response.status}.`);
        }
        entry.saveError = '';
      } catch (error) {
        entry.saveError = `Could not save workspace layout. ${errorMessage(error, 'Try again.')}`;
      }
    } while (entry.persisted !== submitted && entry.saveTimer === undefined);
    entry.saving = false;
    publish(path, entry);
  }

  function updateEntry(path: string, entry: Entry, update: SetStateAction<WorkspaceLayout | null>) {
    const next = typeof update === 'function' ? update(entry.layout) : update;
    if (!next || next === entry.layout) return;
    entry.layout = next;
    publish(path, entry);
    const persisted = persistedWorkspaceLayout(next, entry.persisted, entry.supportsFileTabs);
    if (JSON.stringify(persisted) === JSON.stringify(entry.persisted)) return;
    entry.persisted = persisted;
    clearTimeout(entry.saveTimer);
    entry.saveTimer = setTimeout(() => {
      entry.saveTimer = undefined;
      void save(path, entry);
    }, SAVE_DELAY_MS);
  }

  function setLayout(update: SetStateAction<WorkspaceLayout | null>) {
    const entry = path ? entries.current.get(path) : undefined;
    if (!path || !entry) return;
    if (entry.deferred) entry.deferred.push(update);
    else updateEntry(path, entry, update);
  }

  function retrySave() {
    const entry = path ? entries.current.get(path) : undefined;
    if (path && entry?.saveError && entry.saveTimer === undefined) void save(path, entry);
  }

  const selected = view?.path === path ? view : null;
  return {
    layout: selected?.layout ?? null, layoutError: selected?.loadError ?? '', saveError: selected?.saveError ?? '',
    supportsFileTabs: selected?.supportsFileTabs,
    setLayout, retrySave, retryLoad: () => retryLoad(attempt => attempt + 1),
  };
}
