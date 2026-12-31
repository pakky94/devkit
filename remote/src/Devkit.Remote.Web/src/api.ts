import type { SessionEntry } from './types';

const params = new URLSearchParams(typeof window === 'undefined' ? '' : window.location.search);
export const clientMode = params.get('client') === '1';
export const clientApi = '/client/v1';
export const selectedHostId = clientMode ? params.get('host') : null;
export const api = selectedHostId
  ? `${clientApi}/hosts/${encodeURIComponent(selectedHostId)}/remote/v1`
  : '/remote/v1';

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}

export async function readJson<T>(response: Response): Promise<T> {
  return await response.json() as T;
}

export async function requireSuccess(response: Response, action: string): Promise<void> {
  if (response.ok) return;
  const body = await response.json().catch(() => null);
  throw new Error(body?.detail || body?.error || `${action} (${response.status}).`);
}

export async function sendJson(endpoint: string, method: string, body: object, failure: string) {
  const response = await fetch(`${api}/${endpoint}`, {
    method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
  });
  await requireSuccess(response, failure);
  return response;
}

export async function createWorkspaceDraftSession(workspacePath: string, sessionId: string): Promise<SessionEntry> {
  // A separate route prevents older hosts from ignoring the supplied ID and creating a duplicate session.
  const response = await sendJson('workspace-draft-session', 'POST', { workspacePath, sessionId }, 'Could not create draft session');
  const session = await readJson<SessionEntry>(response);
  if (!session || session.id !== sessionId || session.directory !== workspacePath || typeof session.title !== 'string')
    throw new Error('Session service returned an unexpected response.');
  return session;
}
