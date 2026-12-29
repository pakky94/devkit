import { useEffect, useState } from 'react';
import EditorModule from 'react-simple-code-editor';

// The package's CommonJS entry can arrive with an extra default wrapper in
// browser ESM builds; unwrap it so React receives the forwardRef component.
const Editor = (EditorModule as unknown as { default?: typeof EditorModule }).default ?? EditorModule;

function escapeHtml(text: string) {
  return text.replace(/[&<>"']/g, character => ({
    '&': '&amp;',
    '<': '&lt;',
    '>': '&gt;',
    '"': '&quot;',
    "'": '&#x27;',
  })[character]!);
}

export function SyntaxHighlightedEditor({ file, value, wrapLines, readOnly, onChange }: {
  file: string;
  value: string;
  wrapLines: boolean;
  readOnly: boolean;
  onChange: (value: string) => void;
}) {
  const [highlightSource, setHighlightSource] = useState<(source: string) => string>(() => escapeHtml);
  useEffect(() => {
    let active = true;
    void import('./syntaxHighlight').then(module => {
      if (active) setHighlightSource(() => (source: string) => module.highlightedSource(file, source) ?? escapeHtml(source));
    });
    return () => { active = false; };
  }, [file]);

  return <div className="workspace-code-editor-scroll">
    <label className="visually-hidden" htmlFor="workspace-code-editor">File contents</label>
    <Editor
      textareaId="workspace-code-editor"
      className="workspace-code-editor"
      textareaClassName="workspace-code-editor-input"
      preClassName="workspace-code-editor-highlight"
      value={value}
      onValueChange={onChange}
      highlight={highlightSource}
      readOnly={readOnly}
      padding={12}
      tabSize={4}
      style={{ width: '100%', minHeight: '100%', font: '12px/1.65 var(--mono)', whiteSpace: wrapLines ? 'pre-wrap' : 'pre', overflowWrap: wrapLines ? 'anywhere' : 'normal' }}
    />
  </div>;
}
