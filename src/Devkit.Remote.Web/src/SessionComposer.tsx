import { useEffect, useId, useMemo, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { api, errorMessage } from './api';
import { Icon } from './components/Icon';
import type { ModelOption, SessionComposerOptions, SessionContextUsage, SessionEntry, TokenUsage } from './types';

type Props = {
  session: SessionEntry;
  latestUsage?: TokenUsage;
  subagentsControl?: ReactNode;
};

function modelKey(model: Pick<ModelOption, 'id' | 'providerId'> | { id: string; providerId: string } | null | undefined) {
  return model ? JSON.stringify([model.providerId, model.id]) : '';
}

function formatTokens(value: number) {
  if (value >= 1_000_000) return `${(value / 1_000_000).toFixed(value >= 10_000_000 ? 0 : 1)}M`;
  if (value >= 10_000) return `${(value / 1_000).toFixed(value >= 100_000 ? 0 : 1)}k`;
  return Math.round(value).toLocaleString();
}

export function SessionComposer({ session, latestUsage, subagentsControl }: Props) {
  const [text, setText] = useState('');
  const [pending, setPending] = useState('');
  const [error, setError] = useState('');
  const [options, setOptions] = useState<SessionComposerOptions | null>(null);
  const [optionsError, setOptionsError] = useState('');
  const [context, setContext] = useState<SessionContextUsage | null>(null);
  const [modelOverride, setModelOverride] = useState('');
  const [agentOverride, setAgentOverride] = useState('');
  const [variantOverride, setVariantOverride] = useState<string | null>(null);
  const usageDialog = useRef<HTMLDialogElement>(null);
  const usageTitle = useId();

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
    const prompt = text.trim(); if (!prompt || pending) return;
    setPending('prompt'); setError('');
    try {
      const response = await fetch(`${api}/sessions/${encodeURIComponent(session.id)}/prompt`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: prompt }) });
      if (!response.ok) throw new Error(`Could not send prompt (${response.status}).`);
      setText('');
    } catch (failure) { setError(errorMessage(failure, 'Could not send prompt.')); }
    finally { setPending(''); }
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
  return <div className="composer-wrap">
    <form className="composer" onSubmit={sendPrompt}>
      <div className="composer-input">
        <label className="sr-only" htmlFor={`prompt-${session.id}`}>Send a prompt to this session</label>
        <textarea id={`prompt-${session.id}`} value={text} onChange={event => setText(event.target.value)} placeholder="Send a prompt to this session…" rows={2} disabled={Boolean(pending)} onKeyDown={event => { if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) { event.preventDefault(); event.currentTarget.form?.requestSubmit(); } }} />
        <div className="composer-send-controls">
          {running && <button className="interrupt-button" type="button" onClick={interrupt} disabled={Boolean(pending)}>{pending === 'interrupt' ? 'Interrupting…' : 'Interrupt'}</button>}
          <button className="send-button" type="submit" disabled={!text.trim() || Boolean(pending)} title="Enter to send · Shift+Enter for a new line">{pending === 'prompt' ? 'Sending…' : 'Send'} <Icon name="arrow" /></button>
        </div>
      </div>
      <div className="composer-toolbar">
        <label className="composer-control"><span>Model</span><select aria-label="Session model" title="Session model" value={selectedModelKey} onChange={event => void changeModel(event.target.value, '')} disabled={Boolean(pending) || !options?.models?.length}>
          {!selectedModelKey && <option value="">{modelPlaceholder}</option>}
          {effectiveModel && !selectedModel && <option value={selectedModelKey}>{effectiveModel.id}</option>}
          {options?.models?.map(model => <option value={modelKey(model)} key={modelKey(model)}>{model.name}</option>)}
        </select></label>
        <label className="composer-control"><span>Agent</span><select aria-label="Session agent" title="Session agent" value={selectedAgent} onChange={event => void changeAgent(event.target.value)} disabled={Boolean(pending) || !options?.agents?.length}>
          {!selectedAgent && <option value="">{agentPlaceholder}</option>}
          {selectedAgent && !(options?.agents ?? []).some(agent => agent.id === selectedAgent) && <option value={selectedAgent}>{selectedAgent}</option>}
          {options?.agents?.map(agent => <option value={agent.id} key={agent.id}>{agent.name}</option>)}
        </select></label>
        {variants.length > 0 && <label className="composer-control"><span>Thinking</span><select aria-label="Thinking level" title="Thinking level" value={variant} onChange={event => void changeModel(selectedModelKey, event.target.value)} disabled={Boolean(pending)}>
          <option value="">Default</option>
          {variants.map(value => <option value={value} key={value}>{value}</option>)}
        </select></label>}
        <span className="composer-settings-hint">{pending === 'settings' ? 'Updating session…' : optionsError ? 'Settings unavailable' : ''}</span>
        <div className="composer-tools">
          {subagentsControl}
          <button type="button" className="composer-tool" aria-haspopup="dialog" aria-label="Usage details" onClick={() => usageDialog.current?.showModal()}>
            Usage{usagePercent !== null && <span className="composer-tool-value">{usagePercent}%</span>}
          </button>
        </div>
      </div>
      {optionsError && <p className="composer-error" role="status">{optionsError}</p>}
    </form>
    <dialog className="usage-dialog" ref={usageDialog} aria-labelledby={usageTitle}>
      <header className="usage-dialog-head">
        <h3 id={usageTitle}>Usage details</h3>
        <button type="button" aria-label="Close usage details" onClick={() => usageDialog.current?.close()}>×</button>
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
    </dialog>
    {error && <p className="action-error composer-error" role="alert">{error}</p>}
  </div>;
}
