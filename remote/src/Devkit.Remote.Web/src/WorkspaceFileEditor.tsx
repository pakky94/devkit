import { useEffect, useId, useImperativeHandle, useLayoutEffect, useRef, useState, type Ref } from 'react';
import { createPortal } from 'react-dom';
import { api } from './api';
import { Icon } from './components/Icon';
import { MarkdownContent } from './MarkdownContent';
import { SyntaxHighlightedEditor } from './SyntaxHighlightedEditor';
import { sourceLanguageForPath } from './syntaxLanguages';

export type FileEditorHandle = { navigate: (proceed: () => void, cancel?: () => void) => void };
export type OpenFileEditor = FileEditorHandle & { recheck: () => void };

export function WorkspaceFileEditor({ workspacePath, file, active, locked, markdownPreview, setMarkdownPreview, ref }: {
  workspacePath: string;
  file: string;
  active: boolean;
  locked: boolean;
  markdownPreview: boolean;
  setMarkdownPreview: (value: boolean) => void;
  ref?: Ref<OpenFileEditor>;
}) {
  const [content, setContent] = useState('');
  const [savedContent, setSavedContent] = useState('');
  const [loaded, setLoaded] = useState(false);
  const [reading, setReading] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [wrapLines, setWrapLines] = useState(false);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  const [pendingNavigation, setPendingNavigation] = useState<{ proceed: () => void; cancel?: () => void } | null>(null);
  const unsavedTitle = useId();
  const confirmDialog = useRef<HTMLDialogElement>(null);
  const dirty = content !== savedContent;

  useLayoutEffect(() => {
    if (!active || dirty || saving || locked) return;
    const controller = new AbortController();
    setReading(true);
    setError('');
    const url = new URL(`${api}/workspace-file`, location.href);
    url.searchParams.set('workspacePath', workspacePath);
    url.searchParams.set('file', file);
    void (async () => {
      try {
        const response = await fetch(url, { signal: controller.signal });
        const body = await response.json();
        if (controller.signal.aborted) return;
        if (!response.ok) throw new Error(body.error ?? body.title ?? 'Could not open file.');
        setContent(body.content);
        setSavedContent(body.content);
        setLoaded(true);
      } catch (reason) {
        if (!controller.signal.aborted) setError(reason instanceof Error ? reason.message : 'Could not open file.');
      } finally { if (!controller.signal.aborted) setReading(false); }
    })();
    return () => { controller.abort(); setReading(false); };
    // Reads are triggered by activation, reselection, or unlocking, not by changes to the draft.
  }, [workspacePath, file, active, refresh, locked]);

  async function save() {
    setSaving(true);
    setError('');
    try {
      const response = await fetch(`${api}/workspace-file`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ workspacePath, file, content }),
      });
      if (!response.ok) {
        const body = await response.json();
        throw new Error(body.error ?? body.title ?? 'Could not save file.');
      }
      setSavedContent(content);
      return true;
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Could not save file.');
      return false;
    } finally { setSaving(false); }
  }

  function cancelNavigation() {
    setPendingNavigation(null);
    pendingNavigation?.cancel?.();
  }

  useImperativeHandle(ref, () => ({
    recheck: () => setRefresh(value => value + 1),
    navigate(proceed, cancel) {
      if (dirty) setPendingNavigation({ proceed, cancel });
      else proceed();
    },
  }));
  useEffect(() => { if (pendingNavigation) confirmDialog.current?.showModal(); }, [pendingNavigation]);
  useEffect(() => {
    if (!dirty) return;
    function warn(event: BeforeUnloadEvent) { event.preventDefault(); event.returnValue = ''; }
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [dirty]);

  const isMarkdown = file.toLowerCase().endsWith('.md');
  const showingMarkdownPreview = isMarkdown && markdownPreview;
  const readOnly = locked || saving || reading || Boolean(error && !dirty);
  return <section className="workspace-tool-preview" aria-label={`Edit ${file}`}>
    <header className="workspace-tool-heading"><div className="workspace-tool-filename"><Icon name="file" /><strong title={file}>{file}</strong>{dirty && <small className="workspace-file-unsaved">Unsaved</small>}</div>
      {loaded && <div className="workspace-tool-actions">
        {!showingMarkdownPreview && <button type="button" className="text-button" aria-pressed={wrapLines} onClick={() => setWrapLines(value => !value)}>Wrap lines</button>}
        {isMarkdown && <button type="button" className="text-button" aria-pressed={showingMarkdownPreview} onClick={() => setMarkdownPreview(!showingMarkdownPreview)}>{showingMarkdownPreview ? 'Edit Markdown' : 'Preview Markdown'}</button>}
        {!showingMarkdownPreview && <button type="button" className="outline-button" disabled={!dirty || readOnly} onClick={() => void save()}>{saving ? 'Saving…' : 'Save'}</button>}
      </div>}
    </header>
    {error && <p className="action-error" role="alert">{error}</p>}
    {reading && <p className={loaded ? 'workspace-file-reading' : 'workspace-tool-empty'} role="status">{loaded ? 'Checking file…' : 'Opening file…'}</p>}
    {loaded && (showingMarkdownPreview
      ? <div className="workspace-tool-code workspace-file-markdown wrap-lines" aria-label="Markdown preview"><MarkdownContent text={content} /></div>
      : !isMarkdown && sourceLanguageForPath(file)
        ? <SyntaxHighlightedEditor file={file} value={content} wrapLines={wrapLines} readOnly={readOnly} onChange={setContent} />
        : <textarea className={`workspace-tool-code${wrapLines ? ' wrap-lines' : ''}`} aria-label="File contents" value={content} readOnly={readOnly} spellCheck={false} onChange={event => setContent(event.target.value)} />)}
    {pendingNavigation && createPortal(<dialog className="workspace-unsaved-dialog" ref={confirmDialog} aria-labelledby={unsavedTitle}
      onCancel={event => { event.preventDefault(); if (!saving) cancelNavigation(); }}>
      <h2 id={unsavedTitle}>Unsaved changes</h2><p>Save changes to {file} before leaving?</p>
      {error && <p role="alert">{error}</p>}
      <div className="workspace-unsaved-actions">
        <button className="outline-button" autoFocus disabled={saving} onClick={cancelNavigation}>Cancel</button>
        <button className="outline-button" disabled={saving} onClick={() => { setPendingNavigation(null); pendingNavigation.proceed(); }}>Discard</button>
        <button className="primary-button" disabled={saving || locked} onClick={async () => {
          if (dirty && !await save()) return;
          setPendingNavigation(null);
          pendingNavigation.proceed();
        }}>{saving ? 'Saving…' : 'Save'}</button>
      </div>
    </dialog>, document.body)}
  </section>;
}
