export interface Place {
  locationId: string;
  name?: string | null;
  adminRegion?: string | null;
  country?: string | null;
  countryCode?: string | null;
}
export type Unit = 'C' | 'F';
export interface Sources {
  sourceCount: number;
  sourceIds: string[];
}
export interface Metric extends Sources {
  value: number | null;
  quality?: string;
  lowerBound?: boolean;
  incompatible?: boolean;
  contributions?: { reason?: string }[];
}
export interface Chance {
  quality: string;
  percent: number;
  provider: string;
  event: string;
  startAtUtc: string;
  endAtUtc: string;
}
export interface Point {
  validAtUtc: string;
  localTimeWithOffset: string;
  localDate?: string;
  temperatureC: number | null;
  feelsLikeC: number | null;
  condition: string | null;
  isDay: boolean | null;
  provider?: string;
  metrics: Record<string, Metric>;
  conditionProvenance?: Sources & {
    disagreement: boolean;
    tie: boolean;
    selectedProvider?: string;
  };
  reducedSources?: boolean;
  missingMetrics?: boolean;
  precipitation?: Chance;
}
export interface Forecast {
  range: { stepHours: number };
  location: Place & {
    latitude: number;
    longitude: number;
    timeZoneId: string;
    timeZoneSource: string;
  };
  collectionStartedAtUtc: string;
  servedAtUtc: string;
  expiresAtUtc: string | null;
  status: string;
  points: Point[];
  todaySlots: string[];
  todayModel: Point[];
  days: { localDate: string }[];
  solarDays: { localDate: string; provider: string; sunriseAtUtc?: string; sunsetAtUtc?: string }[];
  providerResults: { provider: string; source?: { httpExpiresAtUtc?: string } }[];
}
export interface Row {
  at: number;
  point?: Point;
  localTimeWithOffset: string;
  isPast: boolean;
  available: boolean;
}
// Слоти шкали часу поєднують сітку локальної доби з доступними даними пакета.
export function slots(forecast: Forecast, date: string, now: number): Row[] {
  const future = forecast.points.filter((p) => p.localDate === date);
  if (date !== forecast.days[0].localDate)
    return future.map((point) => ({
      point,
      at: Date.parse(point.validAtUtc),
      localTimeWithOffset: point.localTimeWithOffset,
      isPast: false,
      available: Number.isFinite(point.temperatureC),
    }));
  const byTime = (points: Point[]) => new Map(points.map((p) => [Date.parse(p.validAtUtc), p]));
  // Минулі слоти поточної дати використовують модельні дані, майбутні — прогнозні.
  const models = byTime(forecast.todayModel || []),
    upcoming = byTime(future);
  return forecast.todaySlots.map((localTimeWithOffset) => {
    const at = Date.parse(localTimeWithOffset),
      isPast = at < now,
      point = (isPast ? models : upcoming).get(at);
    return {
      at,
      localTimeWithOffset,
      isPast,
      point,
      available: Number.isFinite(point?.temperatureC),
    };
  });
}
// Клієнт враховує строк MET лише за його внеску до показників або погодної категорії.
export function expiry(forecast: Forecast) {
  const limits = [
    Date.parse(forecast.collectionStartedAtUtc) + 3600000,
    Date.parse(forecast.expiresAtUtc ?? ''),
  ];
  if (
    forecast.points.some(
      (p) =>
        p.conditionProvenance?.sourceIds.includes('MetNorway') ||
        Object.values(p.metrics).some((m) => m.sourceIds?.includes('MetNorway')),
    )
  )
    for (const p of forecast.providerResults)
      if (p.provider === 'MetNorway' && p.source?.httpExpiresAtUtc)
        limits.push(Date.parse(p.source.httpExpiresAtUtc));
  return Math.min(...limits.filter(Number.isFinite));
}
