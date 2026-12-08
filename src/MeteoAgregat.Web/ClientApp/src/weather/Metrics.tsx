import { metricMeaning } from './metricMeaning';
import { InfoPopover } from '../InfoPopover';
import { providerNames, metricState, number, temperature } from '../weather/model';
import type { Chance, Point, Unit } from './types';
// Довідка пояснює фізичний зміст показника без оцінювання точності прогнозу.
export function Source({ title, details = [] }: { title: string; details?: string[] }) {
  const explanations: Record<string, string> = {
    Температура: 'Розрахункова температура повітря, а не вимірювання термометра у вашому місці.',
    Відчувається: 'Оцінка того, як температура може відчуватися з урахуванням інших погодних умов.',
    Вітер: 'Швидкість руху повітря; пориви можуть бути сильнішими.',
    Вологість:
      'Насиченість повітря водяною парою відносно можливого максимуму за цієї температури.',
    Хмарність: 'Частка неба, вкрита хмарами; це не ймовірність опадів.',
    'Тиск на рівні моря': 'Тиск приведено до рівня моря для порівняння між різними місцями.',
    Видимість: 'Приблизна відстань, на якій можна розрізнити об’єкти по горизонталі.',
    'Погодні умови':
      'Загальний характер погоди для обраного часу; розрахунок може відрізнятися від погоди на місці.',
    'Схід і захід Сонця': 'Розрахункові часи для місця й дати; вказано місцевий час.',
  };
  return (
    <InfoPopover title={title} label={'Пояснення: ' + title}>
      <p>
        {explanations[title] ||
          'Імовірність події у вказаний проміжок часу, а не частка часу, протягом якого йтимуть опади.'}
      </p>
      {details.map((line) => (
        <p key={line}>{line}</p>
      ))}
    </InfoPopover>
  );
}

// Імовірність опадів показується разом із видом події та часовим періодом.
export function Probability({
  chance,
  zone,
  detail = false,
}: {
  chance?: Chance;
  zone: string;
  detail?: boolean;
}) {
  const valid =
    chance?.quality === 'Available' &&
    Number.isFinite(chance.percent) &&
    chance.percent >= 0 &&
    chance.percent <= 100 &&
    !!providerNames[chance.provider] &&
    Number.isFinite(Date.parse(chance.startAtUtc)) &&
    Number.isFinite(Date.parse(chance.endAtUtc));
  const rain = valid && chance.event === 'Rain',
    title = rain ? 'Імовірність дощу' : 'Імовірність опадів';
  const fmt = new Intl.DateTimeFormat('uk-UA', {
    timeZone: zone,
    day: 'numeric',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
    timeZoneName: 'shortOffset',
  });
  const content = (
    <>
      <strong>
        {title}: {valid ? number(chance.percent, '%') : 'Немає даних'}
      </strong>
      <Source
        title={title}

        details={
          valid
            ? [
                'З ' +
                  fmt.format(new Date(chance.startAtUtc)) +
                  ' до ' +
                  fmt.format(new Date(chance.endAtUtc)),
                rain ? 'Подія: дощ' : 'Подія: опади понад 0,1 мм',
              ]
            : []
        }
      />
    </>
  );
  if (detail)
    return valid ? (
      <div className="metric metric-probability">
        <div className="metric-value-row">{content}</div>
      </div>
    ) : null;
  return (
    <div id="precipitation" className="precipitation">
      {content}
    </div>
  );
}
// Назва показника узгоджується з різними контрактами модельних і прогнозних точок.
export function metric(point: Point, past: boolean, key: string) {
  return point.metrics?.[past ? key[0].toUpperCase() + key.slice(1) : key];
}
// Значення, причина його відсутності та словесна характеристика формуються узгоджено.
export function WeatherMetric({
  point,
  past,
  metricKey,
  title,
  format,
}: {
  point: Point;
  past: boolean;
  metricKey: string;
  title: string;
  format: (value: number) => string;
}) {
  const m = metric(point, past, metricKey);
  const reason =
    past && Number.isFinite(m?.value)
      ? ''
      : metricState(
          past
            ? {
                lowerBound: m?.quality === 'LowerBound',
                incompatible: m?.quality === 'Incompatible',
              }
            : m,
        );
  const meaning = reason ? undefined : metricMeaning(metricKey, m?.value);
  return (
    <div className="metric" data-metric={metricKey}>
      <span className="muted small">{title}</span>
      <div className="metric-value-row">
        <strong>{!reason && m?.value != null ? format(m.value) : '–'}</strong>
        <Source title={title} details={[]} />
      </div>
      {reason && <span className="metric-note">{reason}</span>}
      {meaning?.status && <span className="metric-note">{meaning.status}</span>}
    </div>
  );
}

// Детальна панель використовує спільні форматери й обрану одиницю температури.
export function Details({
  point,
  past,
  unit,
  zone,
}: {
  point: Point;
  past: boolean;
  unit: Unit;
  zone: string;
}) {
  const fields: [string, string, (v: number) => string][] = [
    ['temperature', 'Температура', (v) => temperature(v, unit)],
    ['feelsLike', 'Відчувається', (v) => temperature(v, unit)],
    ['windSpeed', 'Вітер', (v) => number(v, ' м/с')],
    ['humidity', 'Вологість', (v) => number(v, '%')],
    ['visibility', 'Видимість', (v) => number(v >= 1000 ? v / 1000 : v, v >= 1000 ? ' км' : ' м')],
    ['cloudCover', 'Хмарність', (v) => number(v, '%')],
    ['seaLevelPressure', 'Тиск на рівні моря', (v) => number(v, ' гПа')],
  ];
  return (
    <details id="weatherDetails" className="weather-details">
      <summary>
        Детальніше <span aria-hidden="true">＋</span>
      </summary>
      <div id="metrics" className="metrics-grid">
        <Probability chance={point.precipitation} zone={zone} detail />
        {fields.map(([key, title, format]) => (
          <WeatherMetric
            key={key}
            point={point}
            past={past}
            metricKey={key}
            title={title}
            format={format}
          />
        ))}
      </div>
    </details>
  );
}
