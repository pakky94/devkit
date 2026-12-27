export const api = '/remote/v1';

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}

export async function readJson<T>(response: Response): Promise<T> {
  return await response.json() as T;
}
