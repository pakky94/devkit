const extensions: Record<string, string> = {
  bash: 'bash',
  c: 'cpp',
  cc: 'cpp',
  cjs: 'javascript',
  cs: 'csharp',
  css: 'css',
  h: 'cpp',
  hpp: 'cpp',
  html: 'xml',
  js: 'javascript',
  json: 'json',
  jsx: 'javascript',
  mjs: 'javascript',
  mts: 'typescript',
  py: 'python',
  rs: 'rust',
  sql: 'sql',
  sh: 'bash',
  ts: 'typescript',
  tsx: 'typescript',
  xhtml: 'xml',
  xml: 'xml',
  yaml: 'yaml',
  yml: 'yaml',
};

export function sourceLanguageForPath(path: string): string | undefined {
  const extension = path.split('.').at(-1)?.toLowerCase();
  return extension ? extensions[extension] : undefined;
}
