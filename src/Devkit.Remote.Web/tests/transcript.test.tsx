import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { CompactionSummary, ToolCallGroup, ToolCallView } from '../src/SessionConversation';
import { buildTranscriptBlocks, mergeTranscriptMessages, prependDistinctMessages } from '../src/transcript';
import type { ChatMessage, ToolInvocation } from '../src/types';

const message = (id: string, text = id): ChatMessage => ({ id, role: 'assistant', text });
const tool = (id: string): ToolInvocation => ({
  id,
  name: 'bash',
  status: 'completed',
  input: '{}',
  output: 'ok',
});

describe('lazy transcript history', () => {
  it('prepends older pages without duplicates while preserving chronological order', () => {
    const alreadyLoaded = [message('three'), message('four')];
    const fetched = [message('one'), message('two'), message('three')];

    expect(prependDistinctMessages(alreadyLoaded, fetched).map(item => item.id))
      .toEqual(['one', 'two', 'three', 'four']);
  });

  it('merges the older transcript with current snapshots without repeating messages', () => {
    expect(mergeTranscriptMessages([message('one'), message('two')], [message('two'), message('three')])
      .map(item => item.id)).toEqual(['one', 'two', 'three']);
  });

  it('groups adjacent tool calls until a text message separates them', () => {
    const blocks = buildTranscriptBlocks([
      { ...message('one', 'Running checks.'), tools: [tool('call-1')] },
      { ...message('two', ''), tools: [tool('call-2')] },
      { ...message('three', 'Checks finished.'), tools: [tool('call-3')] },
    ]);

    expect(blocks.map(block => block.kind)).toEqual(['message', 'tools', 'message', 'tools']);
    expect(blocks[1]?.kind === 'tools' && blocks[1].tools.map(item => item.tool.id)).toEqual(['call-1', 'call-2']);
  });
});

describe('tool call rendering', () => {
  it('renders tool details collapsed by default', () => {
    const markup = renderToStaticMarkup(<ToolCallView tool={{
      id: 'tool-1',
      name: 'bash',
      status: 'completed',
      input: '{"command":"pwd"}',
      output: '/repo',
    }} />);

    expect(markup).toContain('<details class="tool-call">');
    expect(markup).not.toContain('<details class="tool-call" open');
    expect(markup).toContain('bash');
    expect(markup).toContain('/repo');
    expect(markup).toContain('<pre><code>{&quot;command&quot;:&quot;pwd&quot;}</code></pre>');
    expect(markup).toContain('<pre><code>/repo</code></pre>');
  });

  it('renders consecutive tool calls inside one collapsed group', () => {
    const markup = renderToStaticMarkup(<ToolCallGroup tools={[
      { key: 'one', tool: tool('call-1') },
      { key: 'two', tool: tool('call-2') },
    ]} />);

    expect(markup).toContain('<details class="tool-call-group">');
    expect(markup).not.toContain('<details class="tool-call-group" open');
    expect(markup).toContain('2 consecutive tool calls');
    expect((markup.match(/class="tool-call-content"/g) ?? [])).toHaveLength(2);
    expect(markup).not.toContain('<details class="tool-call-content" open');
  });
});

describe('compaction summary rendering', () => {
  it('keeps compaction summaries collapsed by default', () => {
    const message = { id: 'compact-1', role: 'assistant' as const, text: 'Earlier work and decisions.', kind: 'compaction' as const };
    const blocks = buildTranscriptBlocks([message]);
    expect(blocks).toHaveLength(1);
    expect(blocks[0]?.kind).toBe('message');

    const markup = renderToStaticMarkup(<CompactionSummary text={message.text} />);
    expect(markup).toContain('<details class="compaction-summary">');
    expect(markup).not.toContain('<details class="compaction-summary" open');
    expect(markup).toContain('Earlier work and decisions.');
  });
});
