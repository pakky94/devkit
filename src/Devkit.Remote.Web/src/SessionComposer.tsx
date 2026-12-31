import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type FormEvent, type ReactNode } from 'react';
import { api, errorMessage, requireSuccess } from './api';
import { Icon } from './components/Icon';
import type { ModelOption, SessionComposerOptions, SessionContextUsage, SessionEntry, TokenUsage } from './types';
import { useComposerSuggestions } from './useComposerSuggestions';

type Props = {
  actionsDisabled?: boolean;
  session: SessionEntry;
  latestUsage?: TokenUsage;
  subagentsControl?: ReactNode;
};
type Attachment = { name: string; mime: string; url: string; kind: 'image' | 'file' };

async function readAttachment(file: File): Promise<Attachment> {
  const mime = file.type || 'application/octet-stream';
  const url = await new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(new Error(`Could not read ${file.name}.`));
    reader.readAsDataURL(file);
  });
  const kind = mime.startsWith('image/') ? 'image' : 'file';
  return { name: file.name || 'pasted-image', mime, url, kind };
}

function modelKey(model: Pick<ModelOption, 'id' | 'providerId'> | { id: string; providerId: string } | null | undefined) {
  return model ? JSON.stringify([model.providerId, model.id]) : '';
}

function formatTokens(value: number) {
  if (value >= 1_000_000) return `${(value / 1_000_000).toFixed(value >= 10_000_000 ? 0 : 1)}M`;
  if (value >= 10_000) return `${(value / 1_000).toFixed(value >= 100_000 ? 0 : 1)}k`;
  return Math.round(value).toLocaleString();
}

export function SessionComposer({ session, latestUsage, subagentsControl, actionsDisabled = false }: Props) {
  const [text, setText] = useState('');
  const [attachments, setAttachments] = useState<Attachment[]>([]);
  const [preview, setPreview] = useState<Attachment | null>(null);
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  const [options, setOptions] = useState<SessionComposerOptions | null>(null);
  const [optionsError, setOptionsError] = useState('');
  const [context, setContext] = useState<SessionContextUsage | null>(null);
  const [modelOverride, setModelOverride] = useState('');
  const [agentOverride, setAgentOverride] = useState('');
  const [variantOverride, setVariantOverride] = useState<string | null>(null);
  const usageId = useId();
  const previewId = useId();
  const suggestionsId = useId();
  const suggestionsAnchor = `--composer-${suggestionsId.replace(/[^a-z0-9_-]/gi, '')}`;
  const suggestionsMenu = useRef<HTMLDivElement>(null);
  const suggestionsList = useRef<HTMLUListElement>(null);
  const textarea = useRef<HTMLTextAreaElement>(null);
  const picker = useRef<HTMLInputElement>(null);
  const completion = useComposerSuggestions(session, text, setText, actionsDisabled || Boolean(pending) || preview !== null);
  const { open, suggestions, selectedIndex } = completion;

  useLayoutEffect(() => {
    const menu = suggestionsMenu.current;
    if (!open || !menu?.showPopover || !globalThis.CSS?.supports('bottom', 'anchor(top)')) return;
    menu.setAttribute('popover', 'manual');
    menu.showPopover();
    return () => {
      menu.hidePopover();
      menu.removeAttribute('popover');
    };
  }, [open]);

  useLayoutEffect(() => {
    const list = suggestionsList.current;
    const row = list?.children[selectedIndex];
    if (!list || !row) return;
    const bounds = list.getBoundingClientRect();
    const selected = row.getBoundingClientRect();
    if (selected.top < bounds.top) list.scrollTop += selected.top - bounds.top;
    if (selected.bottom > bounds.bottom) list.scrollTop += selected.bottom - bounds.bottom;
  }, [suggestions, selectedIndex]);

  useEffect(() => {
    const controller = new AbortController();
    setOptions(null);
    setOptionsError('');
    setContext(null);
    setModelOverride('');
    setAgentOverride('');
    setVariantOverride(null);
    const optionsUrl = `${api}/sessions/${encodeURIComponent(session.id)}/composer-options`;
    fetch(optionsUrl, { signal: controller.signal }).then(async response => {
      if (!response.ok) throw new Error(`Could not load models and agents (${response.status}).`);
      setOptions(await response.json() as SessionComposerOptions);
    }).catch(failure => {
      if (!controller.signal.aborted) setOptionsError(errorMessage(failure, 'Could not load model and agent choices.'));
    });

    let active = true;
    let loading = false;
    async function refreshContext() {
      if (loading) return;
      loading = true;
      try {
        const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/context`, { signal: controller.signal });
        if (response.status === 404) {
          if (active) setContext(null);
          return;
        }
        if (!response.ok) throw new Error(`Could not load context usage (${response.status}).`);
        const value = await response.json() as SessionContextUsage;
        if (active) setContext(value);
      } catch {
        if (active && !controller.signal.aborted) setContext(null);
      } finally {
        loading = false;
      }
    }
    void refreshContext();
    const timer = window.setInterval(() => void refreshContext(), 10_000);
    return () => {
      active = false;
      controller.abort();
      window.clearInterval(timer);
    };
  }, [session.id]);

  const effectiveModel = session.model ?? options?.defaultModel;
  const selectedModelKey = modelOverride || modelKey(effectiveModel);
  const selectedAgent = agentOverride || session.agent || options?.defaultAgent || '';
  const selectedModel = useMemo(() => (options?.models ?? []).find(model => modelKey(model) === selectedModelKey), [options, selectedModelKey]);
  const modelPlaceholder = optionsError ? 'Models unavailable' : !options ? 'Loading models…' :
    options.models?.length ? 'Default model unavailable' : 'No models available';
  const agentPlaceholder = optionsError ? 'Agents unavailable' : !options ? 'Loading agents…' :
    options.agents?.length ? 'Default agent unavailable' : 'No agents available';
  const variants = selectedModel?.variants ?? [];
  const variant = variantOverride ?? effectiveModel?.variant ?? '';
  const contextLimit = context?.limit || selectedModel?.contextLimit || 0;
  const measured = context?.measured ?? 0;
  const usagePercent = context && context.limit > 0 ? Math.min(100, Math.round(measured / context.limit * 100)) : null;

  async function sendPrompt(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const prompt = text.trim();
    if ((!prompt && !attachments.length) || pending || actionsDisabled) return;
    setPending('prompt'); setError('');
    try {
      const files = attachments.map(attachment => ({ uri: attachment.url, name: attachment.name }));
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/prompt`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: prompt, files }) });
      if (response.status === 413) throw new Error('Prompt is too large. Remove or resize attachments and try again.');
      await requireSuccess(response, 'Could not send prompt');
      setText('');
      setAttachments([]);
    } catch (failure) { setError(errorMessage(failure, 'Could not send prompt.')); }
    finally { setPending(''); }
  }

  async function addFiles(files: FileList | File[]) {
    try {
      const next = await Promise.all(Array.from(files).map(readAttachment));
      setAttachments(current => [...current, ...next].slice(0, 10));
      setError('');
    } catch (failure) { setError(errorMessage(failure, 'Could not add attachment.')); }
  }

  async function interrupt() {
    setPending('interrupt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/interrupt`, { method: 'POST' });
      if (!response.ok) throw new Error(`Could not interrupt session (${response.status}).`);
    } catch (failure) { setError(errorMessage(failure, 'Could not interrupt session.')); }
    finally { setPending(''); }
  }

  async function changeModel(nextKey: string, nextVariant = '') {
    const model = options?.models.find(item => modelKey(item) === nextKey);
    if (!model) return;
    setPending('settings'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/model`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ id: model.id, providerId: model.providerId, variant: nextVariant || null }),
      });
      if (!response.ok) throw new Error(`Could not change model (${response.status}).`);
      setModelOverride(nextKey);
      setVariantOverride(nextVariant);
      setOptionsError('');
    } catch (failure) { setError(errorMessage(failure, 'Could not change model.')); }
    finally { setPending(''); }
  }

  async function changeAgent(agent: string) {
    if (!agent) return;
    setPending('settings'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/agent`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ agent }),
      });
      if (!response.ok) throw new Error(`Could not change agent (${response.status}).`);
      setAgentOverride(agent);
    } catch (failure) { setError(errorMessage(failure, 'Could not change agent.')); }
    finally { setPending(''); }
  }

  const running = String(session.status).toLowerCase() === 'running';
  function clipboardImages(clipboard: DataTransfer): File[] {
    const fromItems = Array.from(clipboard.items ?? [])
      .filter(item => item.kind === 'file' && item.type.startsWith('image/'))
      .map(item => item.getAsFile())
      .filter((file): file is File => file !== null);
    const files = Array.from(clipboard.files ?? []).filter(file => file.type.startsWith('image/'));
    return [...new Map([...fromItems, ...files].map(file => [`${file.name}:${file.size}:${file.type}`, file])).values()];
  }

  useEffect(() => {
    if (!preview) return;
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') setPreview(null);
    }
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [preview]);

  return <div className="composer-wrap">
    <form className="composer" onSubmit={sendPrompt}>
      <div className="composer-input">
        <label className="sr-only" htmlFor={`prompt-${session.id}`}>Send a prompt to this session</label>
        <div className="composer-entry" style={{ anchorName: suggestionsAnchor }} onPaste={event => {
          const files = clipboardImages(event.clipboardData);
          if (files.length) { event.preventDefault(); void addFiles(files); }
        }} onDragOver={event => event.preventDefault()} onDrop={event => {
          event.preventDefault();
          void addFiles(event.dataTransfer.files);
        }}>
          {attachments.length > 0 && <div className="composer-attachments">{attachments.map((attachment, index) => <div className="composer-attachment" key={`${attachment.name}-${index}`}>
            {attachment.kind === 'image' ? <button type="button" className="composer-image-preview" aria-label={`Preview ${attachment.name}`} aria-haspopup="dialog" aria-controls={previewId} onClick={() => setPreview(attachment)}><img src={attachment.url} alt="" /><span aria-hidden="true">⌕</span></button> : <span aria-hidden="true">▤</span>}
            <span title={attachment.name}>{attachment.name}</span>
            <button type="button" aria-label={`Remove ${attachment.name}`} onClick={() => setAttachments(current => current.filter((_, itemIndex) => itemIndex !== index))}>×</button>
          </div>)}</div>}
          {open && <div ref={suggestionsMenu} className="composer-suggestions"
            style={{ '--suggestions-anchor': suggestionsAnchor } as CSSProperties}>
            <header><strong>Suggestions</strong><span>{suggestions.length > 0 && `${suggestions.length} matches`}</span></header>
            {completion.message && <p role="status">{completion.message}</p>}
            <ul ref={suggestionsList} id={suggestionsId} role="listbox" aria-label="Prompt suggestions">
              {suggestions.map((item, index) => <li id={`${suggestionsId}-${index}`} role="option" aria-selected={index === selectedIndex}
                key={`${item.kind}:${item.insertText}`} onMouseDown={event => event.preventDefault()}
                onMouseMove={() => { if (index !== selectedIndex) completion.highlight(index); }}
                onClick={() => textarea.current && completion.select(textarea.current, index)}>
                <span><strong>{item.insertText}</strong>{item.insertText !== `${completion.trigger}${item.name}` && <span>{item.name}</span>}<small>{item.kind}</small></span>
                {item.description && <span className="composer-suggestion-description">{item.description}</span>}
              </li>)}
            </ul>
            {suggestions.length > 0 && <footer><span><kbd>↑</kbd> <kbd>↓</kbd> Navigate</span><span><kbd>Tab</kbd> / <kbd>Enter</kbd> Insert</span><span><kbd>Esc</kbd> Close</span></footer>}
          </div>}
          <textarea ref={textarea} id={`prompt-${session.id}`} value={text} placeholder="Send a prompt to this session…" rows={2}
            disabled={Boolean(pending)} aria-autocomplete={session.completionRules?.length ? 'list' : undefined}
            aria-controls={open ? suggestionsId : undefined}
            aria-activedescendant={open && suggestions.length ? `${suggestionsId}-${selectedIndex}` : undefined}
            onFocus={event => completion.updateCaret(event.currentTarget)}
            onSelect={event => completion.updateCaret(event.currentTarget)}
            onBlur={completion.blur}
            onChange={event => completion.change(event.currentTarget)}
            onKeyDown={event => {
              if (completion.handleKey(event)) return;
              if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
                event.preventDefault();
                event.currentTarget.form?.requestSubmit();
              }
            }} />
        </div>
        <div className="composer-send-controls">
          <input ref={picker} className="sr-only" type="file" multiple onChange={event => { if (event.target.files) void addFiles(event.target.files); event.target.value = ''; }} />
          <button type="button" className="composer-attach-button" aria-label="Add files" title="Add files" onClick={() => picker.current?.click()} disabled={Boolean(pending)}>＋</button>
          {running && <button className="interrupt-button" type="button" onClick={interrupt} disabled={actionsDisabled || Boolean(pending)}>{pending === 'interrupt' ? 'Interrupting…' : 'Interrupt'}</button>}
          <button className="send-button" type="submit" disabled={actionsDisabled || (!text.trim() && !attachments.length) || Boolean(pending)} title="Enter to send · Shift+Enter for a new line">{pending === 'prompt' ? 'Sending…' : 'Send'} <Icon name="arrow" /></button>
        </div>
      </div>
      <div className="composer-toolbar">
        <label className="composer-control"><span>Model</span><select aria-label="Session model" title="Session model" value={selectedModelKey} onChange={event => void changeModel(event.target.value, '')} disabled={actionsDisabled || Boolean(pending) || !options?.models?.length}>
          {!selectedModelKey && <option value="">{modelPlaceholder}</option>}
          {effectiveModel && !selectedModel && <option value={selectedModelKey}>{effectiveModel.id}</option>}
          {options?.models?.map(model => <option value={modelKey(model)} key={modelKey(model)}>{model.name}</option>)}
        </select></label>
        <label className="composer-control"><span>Agent</span><select aria-label="Session agent" title="Session agent" value={selectedAgent} onChange={event => void changeAgent(event.target.value)} disabled={actionsDisabled || Boolean(pending) || !options?.agents?.length}>
          {!selectedAgent && <option value="">{agentPlaceholder}</option>}
          {selectedAgent && !(options?.agents ?? []).some(agent => agent.id === selectedAgent) && <option value={selectedAgent}>{selectedAgent}</option>}
          {options?.agents?.map(agent => <option value={agent.id} key={agent.id}>{agent.name}</option>)}
        </select></label>
        {variants.length > 0 && <label className="composer-control"><span>Thinking</span><select aria-label="Thinking level" title="Thinking level" value={variant} onChange={event => void changeModel(selectedModelKey, event.target.value)} disabled={actionsDisabled || Boolean(pending)}>
          <option value="">Default</option>
          {variants.map(value => <option value={value} key={value}>{value}</option>)}
        </select></label>}
        <span className="composer-settings-hint">{pending === 'settings' ? 'Updating session…' : optionsError ? 'Settings unavailable' : ''}</span>
        <div className="composer-tools">
          {subagentsControl}
          <button type="button" className="composer-tool" aria-haspopup="dialog" aria-label="Usage details" popoverTarget={usageId}>
            Usage{usagePercent !== null && <span className="composer-tool-value">{usagePercent}%</span>}
          </button>
        </div>
      </div>
      {optionsError && <p className="composer-error" role="status">{optionsError}</p>}
    </form>
    <div id={usageId} className="composer-popover" popover="auto" role="dialog" aria-labelledby={`${usageId}-title`}>
      <header className="usage-dialog-head">
        <h3 id={`${usageId}-title`}>Usage details</h3>
        <button type="button" aria-label="Close usage details" popoverTarget={usageId} popoverTargetAction="hide">×</button>
      </header>
      <div className="usage-details">
          <div className="usage-context">
            <span>Context window</span>
            <strong>{usagePercent === null ? 'Usage unavailable' : `${formatTokens(measured)} / ${formatTokens(contextLimit)} tokens`}</strong>
            {usagePercent === null
              ? contextLimit > 0 && <small>Capacity: {formatTokens(contextLimit)} tokens</small>
              : <meter aria-label="Context window used" min={0} max={100} value={usagePercent}>{usagePercent}%</meter>}
          </div>
          <div>
            <span>Latest reply</span>
            {latestUsage ? <>
              <strong>{formatTokens(latestUsage.input)} input · {formatTokens(latestUsage.output)} output{latestUsage.reasoning ? ` · ${formatTokens(latestUsage.reasoning)} reasoning` : ''}</strong>
              <small>Cache read {formatTokens(context?.cacheRead ?? latestUsage.cacheRead)} · write {formatTokens(context?.cacheWrite ?? latestUsage.cacheWrite)}</small>
            </> : <small>Token details appear after an assistant reply.</small>}
          </div>
      </div>
    </div>
    {preview && <div className="image-preview-backdrop" onMouseDown={event => {
      if (event.target === event.currentTarget) setPreview(null);
    }}>
      <section id={previewId} className="image-preview-dialog" role="dialog" aria-modal="true" aria-label={`Image preview: ${preview.name}`}>
        <header><span title={preview.name}>{preview.name}</span><button type="button" aria-label="Close image preview" onClick={() => setPreview(null)}>×</button></header>
        <img src={preview.url} alt={preview.name} />
      </section>
    </div>}
    {error && <p className="action-error composer-error" role="alert">{error}</p>}
  </div>;
}
