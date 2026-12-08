export const guid = (value: unknown): value is string =>
  typeof value === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);
// Повернення після входу обмежується дозволеними сторінками того самого походження.
export function localReturn(value: unknown, fallback = '/') {
  try {
    if (
      typeof value !== 'string' ||
      !value.startsWith('/') ||
      value.startsWith('//') ||
      /[\\\u0000-\u0020]/.test(value)
    )
      return fallback;
    const url = new URL(value, window.location.origin);
    if (
      url.origin !== window.location.origin ||
      !['/', '/index.html', '/profile.html'].includes(url.pathname)
    )
      return fallback;
    const id = url.searchParams.get('locationId');
    return url.pathname + (guid(id) ? `?locationId=${encodeURIComponent(id)}` : '');
  } catch {
    return fallback;
  }
}
export function loginLink(returnTo = location.pathname + location.search) {
  return '/login.html?returnUrl=' + encodeURIComponent(localReturn(returnTo));
}
