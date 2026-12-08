import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import {
  conditions,
  dateLabel,
  inZone,
  locationName,
  locationDescription,
  nearestPoint,
  temperature,
  timeLabel,
} from '../weather/model';
import { Icon } from './Icon';
import { Source, Details, Probability, metric } from './Metrics';
import { slots, type Forecast, type Unit, type Row } from './types';
interface Props {
  forecast: Forecast;
  received: number;
  expires: number;
  unit: Unit;
  changeUnit: (v: Unit) => void;
  refresh: () => void;
  expire: (message: string) => void;
  accuracy?: number | null | undefined;
  saved: boolean;
  limit: boolean;
  favoriteBusy: boolean;
  favorite: () => void;
}
// Шкала часу відображає доступні слоти та підтримує вибір точки з клавіатури.
export function ForecastTimeline({
  rows,
  chosen,
  unit,
  select,
}: {
  rows: Row[];
  chosen?: Row;
  unit: Unit;
  select: (time: number) => void;
}) {
  const list = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const parent = list.current,
      active = parent?.querySelector('[aria-pressed=true]');
    if (!parent || !active || parent.contains(document.activeElement)) return;
    const area = parent.getBoundingClientRect(),
      tile = active.getBoundingClientRect();
    if (tile.left < area.left || tile.right > area.right)
      parent.scrollLeft += tile.left - area.left - (area.width - tile.width) / 2;
  }, [chosen?.at]);
  const times = rows.map((r) => timeLabel(r).time);
  return (
    <div
      ref={list}
      id="timeline"
      className="timeline"
      role="group"
      aria-label="Тригодинні інтервали"
    >
      {rows.map((row) => {
        const { point, available, isPast, at } = row,
          { time, offset } = timeLabel(row);
        const kind = isPast ? 'Розрахунок погоди' : 'Прогноз',
          category = conditions[point?.condition || 'Unknown'] || conditions.Unknown;
        const className =
          'time-slot' + (isPast ? ' past-slot' : '') + (available ? '' : ' unavailable-slot');
        const content = (
          <>
            <span>{time}</span>
            {available && point ? (
              <>
                <Icon
                  condition={point.condition || 'Unknown'}
                  isDay={point.isDay}
                  size="slot-icon"
                />
                <strong>{temperature(point.temperatureC, unit)}</strong>
              </>
            ) : (
              <span className="small">Дані недоступні</span>
            )}
            {times.indexOf(time) !== times.lastIndexOf(time) && (
              <span className="offset">{offset}</span>
            )}
          </>
        );
        return available && point ? (
          <button
            key={at}
            type="button"
            data-time={at}
            className={className}
            onClick={() => select(at)}
            aria-pressed={chosen?.at === at}
            aria-label={
              time +
              ' ' +
              offset +
              ', ' +
              temperature(point.temperatureC, unit) +
              ', ' +
              kind +
              ', ' +
              category
            }
          >
            {content}
          </button>
        ) : (
          <span key={at} data-time={at} className={className}>
            {content}
          </span>
        );
      })}
    </div>
  );
}
// Картка поєднує вибір доби й часу, метадані актуальності та детальні показники.
export function WeatherCard({
  forecast: f,
  received,
  expires,
  unit,
  changeUnit,
  refresh,
  expire,
  accuracy,
  saved,
  limit,
  favoriteBusy,
  favorite,
}: Props) {
  const [date, setDate] = useState(f.days[0].localDate),
    [selected, select] = useState<number | null>(null),
    [, tick] = useState(0);
  // Поточний час відраховується від серверної мітки за монотонним годинником браузера.
  const now = Date.parse(f.servedAtUtc) + performance.now() - received,
    rows = slots(f, date, now),
    zone = f.location.timeZoneId;
  const today = date === f.days[0].localDate,
    auto = today && selected === null;
  const chosen =
    selected !== null
      ? rows.find((r) => r.at === selected)
      : auto
        ? nearestPoint(rows, now)
        : rows.find((r) => r.available);
  const p = chosen?.available ? chosen.point : undefined,
    past = !!chosen?.isPast;
  useEffect(() => {
    // Перемикання найближчої точки й завершення актуальності плануються без нового запиту.
    const future = rows.filter((r) => r.at >= now).map((r) => r.at + 1),
      valid = rows.filter((r) => r.available);
    if (auto)
      for (let i = 1; i < valid.length; i++) {
        const middle = (valid[i - 1].at + valid[i].at) / 2;
        if (middle >= now) future.push(middle + 1);
      }
    const timer = setTimeout(
      () => {
        const current = Date.parse(f.servedAtUtc) + performance.now() - received;
        const local = new Intl.DateTimeFormat('en-CA', {
          timeZone: zone,
          year: 'numeric',
          month: '2-digit',
          day: '2-digit',
        }).format(current);
        if (local !== f.days[0].localDate) expire('Настав новий день. Оновіть прогноз.');
        else if (current >= expires) expire('Строк актуальності прогнозу завершився.');
        else tick((t) => t + 1);
      },
      Math.max(1, Math.min(60000, ...future.map((at) => at - now), expires - now)),
    );
    return () => clearTimeout(timer);
  });
  useEffect(() => {
    // Повернення до вкладки повторно перевіряє місцеву дату й строк актуальності.
    const synchronize = () => {
      if (document.visibilityState !== 'visible') return;
      const current = Date.parse(f.servedAtUtc) + performance.now() - received;
      const local = new Intl.DateTimeFormat('en-CA', {
        timeZone: zone,
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
      }).format(current);
      if (local !== f.days[0].localDate) expire('Настав новий день. Оновіть прогноз.');
      else if (current >= expires) expire('Строк актуальності прогнозу завершився.');
      else tick((t) => t + 1);
    };
    document.addEventListener('visibilitychange', synchronize);
    return () => document.removeEventListener('visibilitychange', synchronize);
  }, [f, received, expires, zone, expire]);
  const t = chosen ? timeLabel(chosen).time : '',
    distance = Math.abs((chosen?.at ?? now) - now);
  let caption = past
    ? (auto ? 'Найближчі модельні дані · ' : 'Розрахунок погоди на ') + t
    : (auto ? 'Найближчий прогноз · ' : 'Прогноз на ') + t;
  if (past && auto && distance > 5400000)
    caption = 'Розрахунок погоди на ' + t + '. Новіших даних немає';
  if (
    auto &&
    chosen &&
    rows.some(
      (r) =>
        !r.available &&
        (Math.abs(r.at - now) < distance ||
          (Math.abs(r.at - now) === distance && r.at < chosen.at)),
    )
  )
    caption += ' · ближча точка недоступна';
  const solar = f.solarDays?.find((s) => s.localDate === date),
    solarTime = (at?: string) =>
      at
        ? new Intl.DateTimeFormat('uk-UA', {
            timeZone: zone,
            hour: '2-digit',
            minute: '2-digit',
          }).format(new Date(at))
        : 'Немає даних';
  const coords = [f.location.latitude, f.location.longitude]
    .map((v) => new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 4 }).format(v) + '°')
    .join(', ');
  const count = p ? metric(p, past, 'temperature')?.sourceCount || 0 : 0;
  const offsets = [...new Set(rows.map((r) => timeLabel(r).offset))];
  return (
    <>
      <div id="days" className="day-tabs" role="tablist" aria-label="Дати прогнозу">
        {f.days.map((day, i) => (
          <button
            type="button"
            id={'day-' + i}
            key={day.localDate}
            className="day-tab"
            role="tab"
            aria-controls="dayPanel"
            aria-selected={day.localDate === date}
            tabIndex={day.localDate === date ? 0 : -1}
            onClick={() => {
              setDate(day.localDate);
              select(null);
            }}
            onKeyDown={(e) => {
              const next = (
                {
                  Home: 0,
                  End: 4,
                  ArrowLeft: (i + 4) % 5,
                  ArrowRight: (i + 1) % 5,
                } as Record<string, number>
              )[e.key];
              if (next !== undefined) {
                e.preventDefault();
                setDate(f.days[next].localDate);
                select(null);
                document.getElementById('day-' + next)?.focus();
              }
            }}
          >
            <strong>{i === 0 ? 'Сьогодні' : dateLabel(day.localDate, { weekday: 'short' })}</strong>
            <span>{dateLabel(day.localDate, { day: 'numeric', month: 'short' })}</span>
          </button>
        ))}
      </div>
      <article
        id="dayPanel"
        className="weather-card card"
        role="tabpanel"
        aria-labelledby={'day-' + f.days.findIndex((d) => d.localDate === date)}
      >
        <div className="location-heading">
          <div>
            <p id="selectedDate" className="eyebrow">
              {dateLabel(date)}
            </p>
            <h2 id="locationTitle">{locationName(f.location)}</h2>
            <p id="locationSubtitle" className="muted small">
              {locationDescription(f.location) ||
                'Координати від браузера: ' +
                  coords +
                  (accuracy != null
                    ? ' · оцінка служби геолокації приблизно ±' +
                      Math.ceil(accuracy) +
                      ' м' +
                      (accuracy > 1000 ? ' (місце визначено приблизно)' : '')
                    : '')}
            </p>
            <p id="geoOrigin" className="muted small" hidden={accuracy === undefined}>
              Служба браузера може помилятися навіть за малої оцінки похибки. Якщо місце
              неправильне, повторіть «Моя локація» або виберіть населений пункт у пошуку.
            </p>
            <p
              id="geoHint"
              className="muted small"
              hidden={accuracy === undefined || (accuracy !== null && accuracy <= 1000)}
            >
              Координати можуть бути неточними. Натисніть «Моя локація» ще раз або виберіть місто в
              пошуку.
            </p>
          </div>
          <button
            id="favoriteButton"
            type="button"
            className="icon-button"
            aria-label={saved ? 'Видалити місто з обраного' : 'Додати місто в обране'}
            aria-pressed={saved}
            disabled={limit || favoriteBusy}
            onClick={favorite}
            title={
              limit ? 'Можна зберегти до 5 обраних міст. Видаліть одне з них, щоб додати нове.' : ''
            }
          >
            {saved ? '★' : '☆'}
          </button>
        </div>
        <div id="solarDay" className="solar-day" role="group" aria-label="Схід і захід Сонця">
          <span>Схід Сонця: {solarTime(solar?.sunriseAtUtc)}</span>
          <div className="solar-value-row">
            <span>Захід Сонця: {solarTime(solar?.sunsetAtUtc)}</span>
            <Source
              title="Схід і захід Сонця"

              details={['Час населеного пункту · ' + zone]}
            />
          </div>
        </div>
        <div id="dayEmpty" className="notice" hidden={!!p}>
          {chosen
            ? 'Для обраного інтервалу дані недоступні.'
            : 'На цей день немає доступних часових точок. Оберіть іншу дату.'}
        </div>
        <div id="pointView" hidden={!p && !rows.length}>
          {p && (
            <>
              <div className="weather-hero">
                <div>
                  <div className="temperature">
                    <div className="temperature-value-row">
                      <span id="temperature">{temperature(p.temperatureC, unit)}</span>
                      <div id="temperatureSource">
                        <Source key={chosen?.at} title="Температура" />
                      </div>
                    </div>
                    <div className="unit-switch" role="group" aria-label="Одиниці температури">
                      {(['C', 'F'] as const).map((u) => (
                        <button
                          key={u}
                          type="button"
                          data-unit={u}
                          aria-pressed={unit === u}
                          onClick={() => changeUnit(u)}
                        >
                          °{u}
                        </button>
                      ))}
                    </div>
                  </div>
                  <div id="condition">
                    <h3>{conditions[p.condition || 'Unknown'] || conditions.Unknown}</h3>
                    <Source title="Погодні умови" />
                  </div>
                  <p className="muted" id="feelsLike">
                    {Number.isFinite(p.feelsLikeC)
                      ? 'Відчувається як ' + temperature(p.feelsLikeC, unit)
                      : 'Відчутна температура: дані відсутні'}
                  </p>
                  <p className="forecast-time" id="slotTime" aria-live="polite">
                    {caption}
                  </p>
                </div>
                <div id="conditionIcon">
                  <Icon condition={p.condition || 'Unknown'} isDay={p.isDay} />
                </div>
              </div>
              <Probability chance={p.precipitation} zone={zone} />
              <div id="quality" className="quality-line">
                {((count > 0 && count < (past ? 2 : 3)) || (!past && p.reducedSources)) && (
                  <span className="tag warn">Менше джерел</span>
                )}
                {!past && (f.status === 'partial' || p.missingMetrics) && (
                  <span className="tag muted-tag">Неповні дані</span>
                )}
                {!count && <span className="tag warn">Температура недоступна</span>}
              </div>
            </>
          )}
          <div className="card-divider" />
          <div className="section-heading">
            <h3>Погода протягом дня</h3>
            <span className="muted small">Оберіть час</span>
          </div>
          <p className="muted small" id="timeZone">
            Місцевий час · {zone}
            {offsets.length ? ' · ' + offsets.join(' → ') : ''}
            {f.location.timeZoneSource === 'utcFallback'
              ? ' · часова зона місцевості невідома'
              : ''}
          </p>
          <div id="timelineControls" className="section-heading">
            <p className="muted small">Минулі години: розрахунки. Наступні: прогноз.</p>
            <button
              type="button"
              id="nearestNow"
              aria-label="Показати прогноз для проміжку, найближчого до поточного часу"
              aria-pressed={auto}
              disabled={auto}
              onClick={() => {
                setDate(f.days[0].localDate);
                select(null);
              }}
            >
              Зараз
            </button>
          </div>
          <ForecastTimeline rows={rows} chosen={chosen} unit={unit} select={select} />
          {p && <Details point={p} past={past} zone={zone} unit={unit} />}
        </div>
        <div className="freshness">
          <span id="updatedAt">
            Збір розпочато {inZone(f.collectionStartedAtUtc, zone)} · актуально до{' '}
            {inZone(new Date(expires), zone)}
          </span>
          <button id="refresh" className="text-button" type="button" onClick={refresh}>
            Оновити прогноз ↻
          </button>
        </div>
      </article>
    </>
  );
}
