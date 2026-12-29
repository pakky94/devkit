import { useEffect, useRef, useState, type SetStateAction } from 'react';
import { api, errorMessage } from './api';
import type { WorkspaceLayout } from './types';
import { removeImplicitSessionWindows } from './workspaceLayout';

const SAVE_DELAY_MS = 120;

type Entry = {
  layout: WorkspaceLayout;
  saving: boolean;
  saveTimer?: ReturnType<typeof setTimeout>;
  saveError: string;
};

type LayoutView = {
  path: string;
  layout: WorkspaceLayout | null;
  loadError: string;
  saveError: string;
};

export function useWorkspaceLayout(path: string | null) {
  const entries = useRef(new Map<string, Entry>());
  const [view, setView] = useState<LayoutView | null>(null);

  function publish(path: string, entry: Entry) {
    const { layout, saveError } = entry;
    setView(current => current?.path === path ? { path, layout, loadError: '', saveError } : current);
  }

  useEffect(() => {
    if (!path) {
      setView(null);
      return;
    }

    let active = true;
    const previous = entries.current.get(path);
    if (previous && (previous.saving || previous.saveTimer !== undefined || previous.saveError)) {
      setView({ path, layout: previous.layout, loadError: '', saveError: previous.saveError });
      return;
    }

    const previousLayout = previous?.layout;
    setView({ path, layout: null, loadError: '', saveError: '' });
    const url = new URL(`${api}/workspace-layout`, location.href);
    url.searchParams.set('workspacePath', path);
    void (async () => {
      let layout: WorkspaceLayout | null = null;
      let loadError = '';
      try {
        const response = await fetch(url);
        if (!response.ok) {
          const detail = await response.json().catch(() => ({}));
          throw new Error(detail.error || `Workspace layout endpoint returned ${response.status}.`);
        }
        layout = removeImplicitSessionWindows(await response.json() as WorkspaceLayout);
      } catch (error) {
        loadError = errorMessage(error, 'Could not load this workspace layout.');
      }

      if (!active) return;
      const current = entries.current.get(path);
      // An async action started before navigation can still edit the previous layout.
      if (current && current.layout !== previousLayout) {
        setView({ path, layout: current.layout, loadError: '', saveError: current.saveError });
        return;
      }
      if (layout) entries.current.set(path, { layout, saving: false, saveError: '' });
      setView({ path, layout, loadError, saveError: '' });
    })();
    return () => { active = false; };
  }, [path]);

  async function save(path: string, entry: Entry) {
    if (entry.saving) return;
    entry.saving = true;
    let submitted: WorkspaceLayout;
    // If the debounce elapsed during the PUT, send the newest layout now. Otherwise the timer will send it.
    do {
      submitted = entry.layout;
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
    } while (entry.layout !== submitted && entry.saveTimer === undefined);
    entry.saving = false;
    publish(path, entry);
  }

  function setLayout(update: SetStateAction<WorkspaceLayout | null>) {
    if (!path) return;
    const entry = entries.current.get(path);
    if (!entry) return;
    const next = typeof update === 'function' ? update(entry.layout) : update;
    if (!next || next === entry.layout) return;
    entry.layout = next;
    publish(path, entry);
    clearTimeout(entry.saveTimer);
    entry.saveTimer = setTimeout(() => {
      entry.saveTimer = undefined;
      void save(path, entry);
    }, SAVE_DELAY_MS);
  }

  function retrySave() {
    const entry = path ? entries.current.get(path) : undefined;
    if (path && entry?.saveError && entry.saveTimer === undefined) void save(path, entry);
  }

  const selected = view?.path === path ? view : null;
  return { layout: selected?.layout ?? null, layoutError: selected?.loadError ?? '', saveError: selected?.saveError ?? '', setLayout, retrySave };
}
