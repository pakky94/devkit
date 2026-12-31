import { useEffect, useMemo, useState, type KeyboardEvent } from 'react';
import { api } from './api';
import type { ComposerCompletionRule, ComposerSuggestion, SessionEntry } from './types';

const wordBoundary = /[\s()[\]{}<>"',;!?]/u;

function completionAt(text: string, caret: number, rules: ComposerCompletionRule[]) {
  for (const { trigger, position, suffix } of rules) {
    const boundary = position === 'start' ? /\s/u : wordBoundary;
    const start = position === 'start' ? text.search(/\S/u) : text.lastIndexOf(trigger, caret - trigger.length);
    if (start < 0 || !text.startsWith(trigger, start) || start + trigger.length > caret) continue;
    if (position === 'word' && start > 0 && !boundary.test(text[start - 1])) continue;
    const query = text.slice(start + trigger.length, caret);
    if (boundary.test(query)) continue;

    let end = caret;
    while (end < text.length && !boundary.test(text[end])) end++;
    return { trigger, start, end, suffix, query: query.toLowerCase() };
  }
  return null;
}

type Catalog = { trigger: string; start: number; sessionId: string; items: ComposerSuggestion[] | null };

function matchRank(value: string, query: string) {
  if (value === query) return 0;
  if (value.startsWith(query)) return 1;
  if (value.split(/[\s/_.:-]+/u).some(word => word.startsWith(query))) return 2;
  if (value.includes(query)) return 3;

  let position = 0;
  for (const character of query) {
    position = value.indexOf(character, position) + 1;
    if (position === 0) return Infinity;
  }
  return 4;
}

export function useComposerSuggestions(
  session: SessionEntry, text: string, setText: (text: string) => void, disabled: boolean,
  workspacePath?: string,
) {
  const [caret, setCaret] = useState<number | null>(null);
  const [dismissed, setDismissed] = useState<string | null>(null);
  const [catalog, setCatalog] = useState<Catalog | null>(null);
  const [highlight, setHighlight] = useState({ query: '', index: 0 });
  const completion = caret === null || disabled ? null : completionAt(text, caret, session.completionRules ?? []);
  const completionKey = completion ? `${completion.start}:${completion.trigger}` : null;
  const open = completionKey !== null && completionKey !== dismissed;
  const trigger = open ? completion?.trigger : undefined;
  const start = open ? completion?.start : undefined;
  const sessionId = session.id;

  useEffect(() => {
    setCatalog(null);
    if (trigger === undefined || start === undefined) return;
    const controller = new AbortController();
    const url = workspacePath
      ? `${api}/workspace-composer-suggestions?${new URLSearchParams({ workspacePath, trigger })}`
      : `${api}/sessions/${encodeURIComponent(sessionId)}/composer-suggestions?${new URLSearchParams({ trigger })}`;
    void fetch(url, { signal: controller.signal, cache: 'no-store' }).then(async response => {
      if (!response.ok) throw new Error('Suggestions unavailable');
      const items = await response.json() as ComposerSuggestion[];
      if (!controller.signal.aborted) setCatalog({ trigger, start, sessionId, items });
    }).catch(() => {
      if (!controller.signal.aborted) setCatalog({ trigger, start, sessionId, items: null });
    });
    return () => controller.abort();
  }, [sessionId, trigger, start, workspacePath]);

  const current = catalog?.sessionId === sessionId && catalog.trigger === trigger && catalog.start === start ? catalog : null;
  const query = completion?.query ?? '';
  const suggestions = useMemo(() => {
    if (!current?.items || !trigger) return [];
    return current.items
      .map(item => {
        const token = item.insertText.startsWith(trigger) ? item.insertText.slice(trigger.length) : item.insertText;
        const rank = query ? Math.min(
          matchRank(token.toLowerCase(), query),
          matchRank(item.name.toLowerCase(), query),
          item.description?.toLowerCase().includes(query) ? 5 : Infinity,
        ) : 0;
        return { item, rank };
      })
      .filter(({ rank }) => Number.isFinite(rank))
      .sort((left, right) => left.rank - right.rank || left.item.insertText.localeCompare(right.item.insertText))
      .map(({ item }) => item);
  }, [current, trigger, query]);
  const selectedIndex = highlight.query === query && highlight.index < suggestions.length ? highlight.index : 0;
  const message = !current ? 'Loading suggestions…' :
    current.items === null ? 'Suggestions unavailable' : suggestions.length ? '' : 'No matching suggestions';

  function select(textarea: HTMLTextAreaElement, index: number) {
    const suggestion = suggestions[index];
    if (!open || !completion || !suggestion) return;
    const next = text[completion.end];
    const insertion = suggestion.insertText + (next === undefined ? completion.suffix : '');
    textarea.focus();
    textarea.setRangeText(insertion, completion.start, completion.end, 'end');
    if (completion.suffix && text.startsWith(completion.suffix, completion.end)) {
      const afterSuffix = textarea.selectionStart + completion.suffix.length;
      textarea.setSelectionRange(afterSuffix, afterSuffix);
    }
    setText(textarea.value);
    setCaret(textarea.selectionStart);
    setDismissed(completionKey);
  }

  function handleKey(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (!open || event.nativeEvent.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return false;
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      setDismissed(completionKey);
      return true;
    }
    if (!suggestions.length) return false;
    switch (event.key) {
      case 'Enter':
      case 'Tab':
        event.preventDefault();
        select(event.currentTarget, selectedIndex);
        return true;
      case 'ArrowDown':
      case 'ArrowUp':
        event.preventDefault();
        const step = event.key === 'ArrowDown' ? 1 : -1;
        setHighlight({ query, index: (selectedIndex + step + suggestions.length) % suggestions.length });
        return true;
      default:
        return false;
    }
  }

  return {
    open, trigger, suggestions, selectedIndex, message, select, handleKey,
    highlight(index: number) {
      setHighlight({ query, index });
    },
    updateCaret(textarea: HTMLTextAreaElement) {
      const cursor = textarea.selectionStart === textarea.selectionEnd ? textarea.selectionStart : null;
      setCaret(cursor);
      if (dismissed !== null) {
        const atCursor = cursor === null ? null : completionAt(textarea.value, cursor, session.completionRules ?? []);
        if (!atCursor || `${atCursor.start}:${atCursor.trigger}` !== dismissed) setDismissed(null);
      }
    },
    change(textarea: HTMLTextAreaElement) {
      setDismissed(null);
      setHighlight({ query: '', index: 0 });
      setText(textarea.value);
      setCaret(textarea.selectionStart);
    },
    blur() {
      setCaret(null);
      setDismissed(null);
    },
  };
}
