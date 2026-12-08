export interface PasswordPolicy {
  minimumLength: number;
  maximumLength: number;
  requireUppercase: boolean;
  requireLowercase: boolean;
  requireDigit: boolean;
  requireNonAlphanumeric: boolean;
  requiredUniqueCharacters: number;
}
interface Bootstrap {
  requestToken: string;
  termsVersion: string;
  passwordPolicy: PasswordPolicy;
  favoriteLimit: number;
}
interface Options {
  method?: string;
  body?: unknown;
  signal?: AbortSignal;
  access?: 'public' | 'optional' | 'private';
  timeout?: number;
  expectedOwner?: string;
}
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status = 0,
    readonly code = 'network_error',
    readonly retryAfter = 0,
    readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
  }
}
let bootstrap: Promise<Bootstrap> | undefined;
let privateBlocked = false;
export const blockPrivateRequests = (value: boolean) => {
  privateBlocked = value;
};
export const clearCsrf = () => {
  bootstrap = undefined;
};
// Одночасні запити підготовки форми використовують спільний CSRF-запит.
export async function csrf(): Promise<Bootstrap> {
  if (!bootstrap)
    bootstrap = request<Bootstrap>('/api/auth/csrf', { access: 'optional' }).catch((error) => {
      bootstrap = undefined;
      throw error;
    });
  return bootstrap;
}
// Спільний HTTP-запит узгоджує часовий бюджет, CSRF, доступ і типізовані помилки.
export async function request<T = unknown>(
  path: string,
  { method = 'GET', body, signal, access = 'public', timeout = 12000, expectedOwner }: Options = {},
): Promise<T> {
  if (!path.startsWith('/api/')) throw new ApiError('Некоректний шлях запиту.');
  if (privateBlocked && access === 'private')
    throw new ApiError('Завершіть вихід, перш ніж відкривати приватні дані.', 0, 'logout_pending');
  const controller = new AbortController();
  const abort = () => controller.abort(signal?.reason);
  if (signal?.aborted) throw new DOMException('Запит скасовано', 'AbortError');
  signal?.addEventListener('abort', abort, { once: true });
  let timedOut = false;
  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeout);
  try {
    const headers: Record<string, string> = { Accept: 'application/json' };
    // Змінювальні запити передають CSRF-токен із поточного контексту автентифікації.
    if (method !== 'GET') {
      const token = await csrf();
      headers['X-CSRF-TOKEN'] = token.requestToken;
    }
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    if (privateBlocked && access === 'private')
      throw new ApiError('Приватні запити заблоковано.', 0, 'logout_pending');
    const response = await fetch(path, {
      method,
      headers,
      credentials: 'same-origin',
      cache: 'no-store',
      redirect: 'error',
      signal: controller.signal,
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    let data = null;
    if (response.status !== 204) {
      if (!response.headers.get('content-type')?.includes('json'))
        throw new ApiError(
          'Сервер повернув неочікувану відповідь.',
          response.status,
          'invalid_response',
        );
      try {
        data = await response.json();
      } catch (error) {
        if (controller.signal.aborted) throw error;
        throw new ApiError(
          'Не вдалося прочитати відповідь сервера.',
          response.status,
          'invalid_response',
        );
      }
    }
    if (!response.ok) {
      const raw = response.headers.get('retry-after');
      const retryAfter =
        raw && /^\d+$/.test(raw)
          ? Number(raw)
          : raw
            ? Math.max(0, Math.ceil((Date.parse(raw) - Date.now()) / 1000))
            : 0;
      if (response.status === 401 && access === 'private' && data?.code !== 'invalid_credentials')
        window.dispatchEvent(new Event('sessionexpired'));
      if (data?.code === 'csrf_invalid') clearCsrf();
      throw new ApiError(
        data?.title || 'Не вдалося виконати запит.',
        response.status,
        data?.code,
        Number.isFinite(retryAfter) ? retryAfter : 0,
        data?.errors || {},
      );
    }
    // Відповідь приватного запиту додатково звіряється з очікуваним власником даних.
    if (expectedOwner && response.headers.get('X-Meteo-UserId') !== expectedOwner) {
      window.dispatchEvent(new Event('sessionexpired'));
      throw new ApiError(
        'Стан входу змінився. Увійдіть знову, щоб завантажити свої дані.',
        401,
        'identity_changed',
      );
    }
    return data as T;
  } catch (error) {
    // Явне скасування, тайм-аут і мережева помилка мають окремі клієнтські стани.
    if (signal?.aborted) throw new DOMException('Запит скасовано', 'AbortError');
    if (timedOut) throw new ApiError('Час очікування вичерпано. Спробуйте ще раз.', 0, 'timeout');
    if (error instanceof ApiError) throw error;
    throw new ApiError('Немає зв’язку із сервером. Перевірте підключення й повторіть запит.');
  } finally {
    clearTimeout(timer);
    signal?.removeEventListener('abort', abort);
  }
}
// Відома помилка перетворюється на повідомлення без виведення довільних деталей відповіді.
export function errorMessage(cause: unknown) {
  const error =
    cause instanceof ApiError ? cause : new ApiError(cause instanceof Error ? cause.message : '');
  if (error.code === 'favorite_limit_reached')
    return 'Можна зберегти до 5 обраних міст. Видаліть одне з них, щоб додати нове.';
  if (error.status === 429)
    return `Забагато запитів. ${error.retryAfter ? `Повторіть через ${error.retryAfter} с.` : 'Спробуйте трохи пізніше.'}`;
  if (error.code === 'csrf_invalid') return 'Захист форми оновлено. Повторіть дію.';
  if (error.status === 503) return 'Сервіс тимчасово недоступний. Спробуйте ще раз.';
  return error.message || 'Не вдалося виконати дію.';
}
