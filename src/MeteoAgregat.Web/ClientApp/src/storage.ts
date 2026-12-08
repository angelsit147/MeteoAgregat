import type { Place, Unit } from './weather/types';
import { guid } from './navigation';
// Локальне сховище містить публічну історію та гостьову одиницю, а не приватний профіль.
const HISTORY = 'meteo.history.v1',
  UNIT = 'meteo.unit.v1';
let memory = new Map<string, string>(),
  failed = false;
const report = () => {
  if (!failed) {
    failed = true;
    window.dispatchEvent(new Event('storageunavailable'));
  }
};
// За недоступності сховища браузера публічні дані зберігаються в пам’яті сторінки.
function read(key: string) {
  if (failed && memory.has(key)) return memory.get(key);
  try {
    const value = localStorage.getItem(key);
    if (value !== null) memory.set(key, value);
    return value;
  } catch {
    report();
    return memory.get(key) ?? null;
  }
}
function write(key: string, value: string) {
  memory.set(key, value);
  try {
    localStorage.setItem(key, value);
  } catch {
    report();
  }
}
// До локальної історії потрапляє лише обмежений набір публічних полів локації.
export function publicLocation(input: unknown): Place | null {
  const value = input as Record<string, unknown> | null;
  if (!value || !guid(value.locationId)) return null;

  const result: Place = { locationId: value.locationId };
  for (const key of ['name', 'adminRegion', 'country', 'countryCode'] as const)
    result[key] = typeof value[key] === 'string' ? value[key].slice(0, 200) : null;
  return result;
}
// Історія відновлюється лише з перевірених публічних карток без повторних ідентифікаторів.
export function historyLocations() {
  try {
    const raw = JSON.parse(read(HISTORY) ?? '[]');
    if (!Array.isArray(raw)) throw new Error();
    const seen = new Set<string>();
    return raw
      .map(publicLocation)
      .filter((x): x is Place => !!x && !seen.has(x.locationId) && !!seen.add(x.locationId))
      .slice(0, 5);
  } catch {
    write(HISTORY, '[]');
    return [];
  }
}
// Повторний перегляд переміщує локацію на початок історії з п’яти записів.
export function rememberLocation(location: Place) {
  const item = publicLocation(location);
  if (!item) return;
  write(
    HISTORY,
    JSON.stringify(
      [item, ...historyLocations().filter((x) => x.locationId !== item.locationId)].slice(0, 5),
    ),
  );
}
export const clearHistory = () => write(HISTORY, '[]');
export const guestUnit = () => (read(UNIT) === 'F' ? 'F' : 'C');
export const saveGuestUnit = (unit: Unit) => write(UNIT, unit === 'F' ? 'F' : 'C');
export const storageFallback = () => failed;
