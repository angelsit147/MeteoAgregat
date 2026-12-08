import type { Place, Forecast, Unit, Metric } from './types';
export const providerNames: Record<string, string> = {
  OpenMeteo: 'Open-Meteo',
  OpenWeather: 'OpenWeather',
  MetNorway: 'MET Norway',
  WeatherApi: 'WeatherAPI.com',
};
export const conditions: Record<string, string> = {
  Clear: 'Ясно',
  PartlyCloudy: 'Мінлива хмарність',
  Cloudy: 'Хмарно',
  Fog: 'Туман',
  Drizzle: 'Мряка',
  Rain: 'Дощ',
  Snow: 'Сніг',
  Thunderstorm: 'Гроза',
  Unknown: 'Стан погоди невідомий',
};
const temperatureFormat = new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 0 });
// Температура перетворюється й округлюється лише для відображення в обраній одиниці.
export const temperature = (value: number | null, unit: Unit = 'C') => {
  if (!Number.isFinite(value)) return '–';
  const display = temperatureFormat.format(unit === 'F' ? (value! * 9) / 5 + 32 : value!);
  // Від’ємний нуль усувається лише під час відображення температури.
  return `${display === temperatureFormat.format(-0) ? temperatureFormat.format(0) : display}°`;
};
export const number = (value: number, suffix = '') =>
  Number.isFinite(value)
    ? `${new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 1 }).format(value)}${suffix}`
    : 'Дані відсутні';
const defaultDateOptions: Intl.DateTimeFormatOptions = {
  weekday: 'short',
  day: 'numeric',
  month: 'short',
};
// Місцева календарна дата форматується без зсуву через часову зону браузера.
export function dateLabel(value: string, options: Intl.DateTimeFormatOptions = defaultDateOptions) {
  return new Intl.DateTimeFormat('uk-UA', { ...options, timeZone: 'UTC' }).format(
    new Date(value + 'T12:00:00Z'),
  );
}
// Час і UTC-зміщення беруться з серверної локальної мітки обраної точки.
export function timeLabel(point: { localTimeWithOffset: string }) {
  const match =
    typeof point?.localTimeWithOffset === 'string' &&
    point.localTimeWithOffset.match(/T(\d{2}:\d{2}).*(Z|[+-]\d{2}:\d{2})$/);
  return match
    ? { time: match[1], offset: match[2] === 'Z' ? 'UTC' : `UTC${match[2]}` }
    : { time: 'Час недоступний', offset: '' };
}
export function inZone(value: string | Date, zone: string) {
  try {
    return new Intl.DateTimeFormat('uk-UA', {
      timeZone: zone,
      day: 'numeric',
      month: 'short',
      hour: '2-digit',
      minute: '2-digit',
    }).format(new Date(value));
  } catch {
    return 'Час недоступний';
  }
}
export function locationName(value: Place) {
  return value?.name || 'Моя локація';
}
export const locationDescription = (value: Place) =>
  [value?.adminRegion, value?.country].filter(Boolean).join(', ');
// Причина відсутності показника відрізняє нижню межу від несумісних або відсутніх даних.
export function metricState(metric?: Partial<Metric>) {
  if (Number.isFinite(metric?.value) && (metric?.sourceCount ?? 0) > 0) return '';
  if (metric?.lowerBound) return 'Є лише нижня межа; точне значення відсутнє';
  if (metric?.incompatible) return 'Немає семантично сумісних даних';
  if (
    metric?.contributions?.length &&
    metric.contributions.every((x) => x.reason === 'unsupported')
  )
    return 'Не підтримується джерелами';
  return 'Дані відсутні';
}
export function nearestPoint<T extends { at: number; available: boolean }>(
  points: T[],
  now: number,
): T | undefined {
  // За однакової відстані до поточного часу вибирається раніша доступна точка.
  let closest: T | undefined;
  for (const point of points) {
    if (!point.available) continue;
    const distance = Math.abs(point.at - now);
    const best = closest ? Math.abs(closest.at - now) : Infinity;
    if (!closest || distance < best || (distance === best && point.at < closest.at))
      closest = point;
  }
  return closest;
}
// Перед відображенням перевіряється очікувана структура пакета прогнозу.
export function validateForecast(input: unknown): Forecast {
  const value = input as Forecast;
  if (
    !value?.location ||
    !Array.isArray(value.days) ||
    value.days.length !== 5 ||
    !Array.isArray(value.points) ||
    !Array.isArray(value.todaySlots) ||
    value.range?.stepHours !== 3
  )
    throw new Error('Формат прогнозу змінився. Спробуйте пізніше.');
  return value;
}
