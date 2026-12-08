import type { Place, Unit } from './weather/types';
export interface Profile {
  userId: string;
  temperatureUnit: Unit;
  defaultLocation: Place | null;
  version: string;
  email: string;
  displayName: string;
}
interface User {
  userId: string;
  temperatureUnit: Unit;
  displayName: string;
}
import { ApiError, request, csrf, clearCsrf, blockPrivateRequests } from './api';
import { beginServiceOperation, serviceFailure } from './serviceFeedback';
let pending = false,
  available = true;
try {
  pending = sessionStorage.getItem('meteo.logout.pending') === '1';
} catch {
  available = false;
}
export const storageAvailable = () => available;
// Спільний стан вкладки відокремлює приватний профіль від гостьових даних браузера.
export const account: {
  user: User | null;
  profile: Profile | null;
  favorites: Place[];
  favoriteLimit: number;
  pendingLogout: boolean;
} = { user: null, profile: null, favorites: [], favoriteLimit: 5, pendingLogout: pending };
blockPrivateRequests(pending);
let channel: BroadcastChannel | undefined;
try {
  channel = new BroadcastChannel('meteo.identity');
} catch {}
// Незавершений вихід блокує приватні запити також після перезавантаження сторінки.
function pendingFlag(value: boolean) {
  account.pendingLogout = value;
  blockPrivateRequests(value);

  try {
    if (value) sessionStorage.setItem('meteo.logout.pending', '1');
    else sessionStorage.removeItem('meteo.logout.pending');
  } catch {
    available = false;
  }
}
export function announceIdentity() {
  channel?.postMessage({ type: 'identity' });
}
let epoch = 0,
  favoriteSequence = 0;
export function clearAccount(reason = '') {
  ++epoch;
  ++favoriteSequence;
  account.user = account.profile = null;
  account.favorites = [];
  clearCsrf();
  window.dispatchEvent(new CustomEvent('accountchanged', { detail: reason }));
}
export async function loadAccount() {
  if (account.pendingLogout) return null;
  // Покоління стану входу відсіює відповіді, отримані після зміни користувача.
  const current = ++epoch;
  try {
    const user = await request<User>('/api/auth/me', { access: 'optional' });
    if (current !== epoch) return null;
    const profile = await request<Profile>('/api/profile', { access: 'private' });
    const favorites = await request<Place[]>('/api/favorites', {
      access: 'private',
      expectedOwner: user.userId,
    });
    const metadata = await csrf();
    if (current !== epoch) return null;
    if (profile.userId !== user.userId) {
      clearAccount('Стан входу змінився. Оновіть сторінку.');
      return null;
    }
    Object.assign(account, { user, profile, favorites, favoriteLimit: metadata.favoriteLimit });
    window.dispatchEvent(new Event('accountchanged'));
    return user;
  } catch (error) {
    if (current === epoch)
      clearAccount(
        error instanceof ApiError && error.status === 401
          ? ''
          : 'Приватні дані зараз недоступні. Погоду можна переглядати без входу.',
      );
    return null;
  }
}
// Одиниця температури зберігається у версіонованих налаштуваннях поточного користувача.
export async function saveUnit(unit: Unit) {
  if (!account.user || !account.profile) return;
  const owner = account.user.userId;
  const current = epoch;
  const changed = await request<Profile>('/api/profile/settings', {
    method: 'PUT',
    access: 'private',
    body: {
      temperatureUnit: unit,
      defaultLocationId: account.profile.defaultLocation?.locationId ?? null,
      version: account.profile.version,
    },
  });
  if (current !== epoch || account.user?.userId !== owner || account.pendingLogout) return;
  if (changed.userId !== owner) {
    clearAccount('Стан входу змінився. Оновіть сторінку.');
    return;
  }
  account.profile = changed;
  account.user.temperatureUnit = changed.temperatureUnit;
  window.dispatchEvent(new Event('accountchanged'));
  announceSettings();
}
export function announceSettings() {
  channel?.postMessage({ type: 'settings' });
}
async function refreshSettings() {
  if (!account.user || account.pendingLogout) return;
  const owner = account.user.userId,
    current = epoch;
  const sequence = beginServiceOperation();
  try {
    const profile = await request<Profile>('/api/profile', { access: 'private' });
    if (current !== epoch || account.pendingLogout || account.user?.userId !== owner) return;
    if (profile.userId !== owner) {
      clearAccount('Стан входу змінився. Оновіть сторінку.');
      return;
    }
    account.profile = profile;
    account.user.temperatureUnit = profile.temperatureUnit;
    window.dispatchEvent(new Event('accountchanged'));
    window.dispatchEvent(
      new CustomEvent('favoritesavailable', { detail: { scope: 'settings', sequence } }),
    );
  } catch (error) {
    if (current === epoch)
      window.dispatchEvent(
        new CustomEvent('favoritesunavailable', {
          detail: serviceFailure('settings', sequence, error),
        }),
      );
  }
}
// Зміна обраного виконується для поточного власника через ідемпотентні HTTP-операції.
export async function setFavorite(
  locationId: string,
  saved: boolean,
  location: Place | null = null,
) {
  if (!account.user) return false;
  const owner = account.user.userId;
  try {
    await request('/api/favorites/' + encodeURIComponent(locationId), {
      method: saved ? 'PUT' : 'DELETE',
      access: 'private',
      expectedOwner: owner,
    });
  } catch (error) {
    if (error instanceof ApiError && error.code === 'favorite_limit_reached')
      await refreshFavorites();
    throw error;
  }
  if (account.user?.userId !== owner || account.pendingLogout) return false;
  ++favoriteSequence;
  account.favorites = account.favorites.filter((x) => x.locationId !== locationId);
  if (saved) account.favorites.push(location || { locationId });
  window.dispatchEvent(new Event('accountchanged'));
  channel?.postMessage({ type: 'favorites' });
  return true;
}
export function favoriteHeading() {
  if (!account.user) return 'Обрані міста';
  const count = account.favorites.length,
    limit = account.favoriteLimit;
  return `Обрані міста: ${count > limit ? `${count} (ліміт ${limit})` : `${count} із ${limit}`}`;
}
export async function refreshFavorites() {
  if (!account.user || account.pendingLogout) return false;
  const owner = account.user.userId,
    current = epoch,
    sequence = ++favoriteSequence;
  const feedbackSequence = beginServiceOperation();
  try {
    const values = await request<Place[]>('/api/favorites', {
      access: 'private',
      expectedOwner: owner,
    });
    if (
      epoch !== current ||
      sequence !== favoriteSequence ||
      account.user?.userId !== owner ||
      account.pendingLogout
    )
      return false;
    account.favorites = values;
    window.dispatchEvent(new Event('accountchanged'));
    window.dispatchEvent(
      new CustomEvent('favoritesavailable', {
        detail: { scope: 'favorites', sequence: feedbackSequence },
      }),
    );
    return true;
  } catch (error) {
    if (epoch === current && sequence === favoriteSequence && account.user?.userId === owner)
      window.dispatchEvent(
        new CustomEvent('favoritesunavailable', {
          detail: serviceFailure('favorites', feedbackSequence, error),
        }),
      );
    return false;
  }
}
window.addEventListener('sessionexpired', () => {
  blockPrivateRequests(account.pendingLogout);
  clearAccount('Сесію завершено. Увійдіть знову, щоб працювати з особистими даними.');
});
// Приватний стан приховується до підтвердження завершення сеансу сервером.
export async function logout() {
  pendingFlag(true);
  clearAccount('Приватні дані приховано. Завершуємо вихід…');
  channel?.postMessage({ type: 'logout-pending' });
  try {
    await request('/api/auth/logout', { method: 'POST', access: 'optional' });
    pendingFlag(false);
    clearAccount('Ви вийшли з акаунта.');
    announceIdentity();
    return true;
  } catch {
    clearAccount(
      'Вихід на сервері ще не завершено. Приватні дані приховано. Повторіть вихід після відновлення зв’язку.',
    );
    return false;
  }
}
export function completeIdentityChange() {
  pendingFlag(false);
  clearCsrf();
  announceIdentity();
}
// Між вкладками передається сигнал зміни, а приватні дані перечитуються із сервера.
channel?.addEventListener('message', (event) => {
  if (event.data?.type === 'settings') void refreshSettings();
  if (event.data?.type === 'favorites') void refreshFavorites();
  if (event.data?.type === 'logout-pending') {
    pendingFlag(true);
    clearAccount('Вихід виконується в іншій вкладці.');
  }
  if (event.data?.type === 'identity') {
    pendingFlag(false);
    clearAccount('Стан входу змінено в іншій вкладці. Оновіть дані перед продовженням.');
  }
});
let lastActivity = 0,
  activityBusy = false;
// Сеанс подовжують лише довірені дії користувача з обмеженою частотою запитів.
async function interaction(event: Event) {
  if (
    !(event.target instanceof Element) ||
    !event.isTrusted ||
    !account.user ||
    account.pendingLogout ||
    activityBusy ||
    Date.now() - lastActivity < 60000 ||
    event.target.closest('[data-no-activity]') ||
    !event.target.closest('button,a,input,select,textarea,summary')
  )
    return;
  lastActivity = Date.now();
  activityBusy = true;
  try {
    await request('/api/auth/activity', { method: 'POST', access: 'private' });
  } catch {
  } finally {
    activityBusy = false;
  }
}
document.addEventListener('pointerdown', interaction, { passive: true });
document.addEventListener('keydown', interaction);
// Фонова перевірка чинності сеансу не замінює явний запит активності.
async function verifySession() {
  if (!account.user || account.pendingLogout || document.visibilityState !== 'visible') return;
  const owner = account.user.userId;
  const current = epoch;
  try {
    const user = await request<User>('/api/auth/me', { access: 'private' });
    if (current === epoch && user.userId !== owner)
      clearAccount('Стан входу змінився. Оновіть сторінку.');
  } catch {}
}
window.setInterval(verifySession, 60000);
document.addEventListener('visibilitychange', verifySession);
window.addEventListener('pagehide', () => {
  if (account.user) clearAccount();
});
window.addEventListener('pageshow', (event) => {
  if (event.persisted && !account.pendingLogout) void loadAccount();
});
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') void refreshFavorites();
});
