import { createElement, type ReactNode } from 'react';
// SVG-позначення будується за категорією погоди з урахуванням доступної ознаки дня.
export function Icon({
  condition,
  isDay,
  size = 'weather-icon',
}: {
  condition: string;
  isDay: boolean | null;
  size?: string;
}) {
  if (
    !['Clear', 'PartlyCloudy', 'Cloudy', 'Fog', 'Drizzle', 'Rain', 'Snow', 'Thunderstorm'].includes(
      condition,
    )
  )
    condition = 'Unknown';
  const shapes: ReactNode[] = [];
  const frame = () => (
    <svg viewBox="0 0 100 100" className={size} aria-hidden="true">
      {shapes}
    </svg>
  );
  const draw = (tag: string, attributes: Record<string, string | number>) =>
    shapes.push(createElement(tag, { ...attributes, key: shapes.length }));
  const path = (d: string, stroke = '#7c96b3', width = 5) =>
    draw('path', {
      d,
      stroke,
      strokeWidth: width,
      strokeLinecap: 'round',
      strokeLinejoin: 'round',
      fill: 'none',
    });
  if (!condition || condition === 'Unknown') {
    draw('circle', { cx: 50, cy: 50, r: 29, fill: '#eef3fa', stroke: '#7c96b3', strokeWidth: 3 });
    path('M40 40 C40 25 65 27 62 42 C60 50 50 48 50 59 M50 68 L50 69', '#7c96b3', 5);
    return frame();
  }
  // За невідомої освітленості ясна погода не підміняється символом сонця або місяця.
  if (condition === 'Clear' && isDay == null) {
    draw('circle', { cx: 50, cy: 50, r: 25, fill: '#edf3fb', stroke: '#91abc9', strokeWidth: 3 });
    return frame();
  }
  if ((condition === 'Clear' || condition === 'PartlyCloudy') && isDay === false) {
    draw('path', {
      d: 'M65 16 A35 35 0 1 0 85 72 A35 35 0 0 1 65 16',
      fill: '#c3d6fa',
      stroke: '#6f90d6',
      strokeWidth: 3,
    });
    if (condition === 'Clear') return frame();
  }
  if ((condition === 'Clear' || condition === 'PartlyCloudy') && isDay === true) {
    draw('circle', { cx: 47, cy: 43, r: 20, fill: '#ffd36f', stroke: '#edb54e', strokeWidth: 3 });
    for (let angle = 0; angle < 360; angle += 45) {
      const r = (angle * Math.PI) / 180;
      path(
        `M${47 + 27 * Math.cos(r)} ${43 + 27 * Math.sin(r)} L${47 + 34 * Math.cos(r)} ${43 + 34 * Math.sin(r)}`,
        '#edb54e',
        3,
      );
    }
    if (condition === 'Clear') return frame();
  }
  draw('path', {
    d: 'M23 65 C6 65 7 39 28 39 C31 13 70 15 74 40 C98 38 98 69 76 69 L25 69',
    fill: '#e9f0fa',
    stroke: '#91abc9',
    strokeWidth: 3,
  });
  if (condition === 'Rain' || condition === 'Drizzle') {
    path('M30 78 L25 89 M51 78 L46 89 M73 78 L68 89', '#6699df', condition === 'Drizzle' ? 3 : 5);
  }
  if (condition === 'Snow')
    for (const x of [30, 52, 74])
      path(`M${x} 78 V90 M${x - 5} 81 L${x + 5} 87 M${x - 5} 87 L${x + 5} 81`, '#6e9bc8', 2);
  if (condition === 'Fog') path('M18 79 H82 M27 89 H73', '#91abc9', 3);
  if (condition === 'Thunderstorm')
    draw('path', { d: 'M53 60 L40 83 H52 L47 98 L68 74 H56 L64 60', fill: '#e7ac36' });
  return frame();
}
