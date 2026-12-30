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
