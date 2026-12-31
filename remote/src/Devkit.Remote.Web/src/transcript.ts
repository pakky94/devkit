import type { ChatMessage, ToolInvocation } from './types';

export type TranscriptBlock =
  | { kind: 'message'; message: ChatMessage }
  | { kind: 'tools'; tools: Array<{ key: string; tool: ToolInvocation }> };

export function prependDistinctMessages(
  existingOlderMessages: ChatMessage[],
  fetchedOlderMessages: ChatMessage[],
): ChatMessage[] {
  const seen = new Set<string>();
  const result: ChatMessage[] = [];
  for (const message of [...fetchedOlderMessages, ...existingOlderMessages]) {
    if (seen.has(message.id)) continue;
    seen.add(message.id);
    result.push(message);
  }
  return result;
}

export function mergeTranscriptMessages(
  olderMessages: ChatMessage[],
  latestMessages: ChatMessage[],
): ChatMessage[] {
  const seen = new Set<string>();
  return [...olderMessages, ...latestMessages].filter(message => {
    if (seen.has(message.id)) return false;
    seen.add(message.id);
    return true;
  });
}

export function buildTranscriptBlocks(messages: ChatMessage[]): TranscriptBlock[] {
  const blocks: TranscriptBlock[] = [];
  for (const message of messages) {
    if (message.text || message.images?.length) blocks.push({ kind: 'message', message: { ...message, tools: undefined } });
    for (const tool of message.tools ?? []) {
      const current = blocks.at(-1);
      const entry = { key: `${message.id}:${tool.id}`, tool };
      if (current?.kind === 'tools') current.tools.push(entry);
      else blocks.push({ kind: 'tools', tools: [entry] });
    }
  }
  return blocks;
}
