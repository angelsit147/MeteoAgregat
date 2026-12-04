import assert from 'node:assert/strict';
import { test } from 'node:test';
import React from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { JSDOM } from 'jsdom';
import { temperature } from '../src/weather/model';
import { WeatherCard } from '../src/weather/ForecastCard';
import type { Forecast, Point } from '../src/weather/types';

for (const [value, expected] of [
  [0.3, '0°'],
  [-0.2, '0°'],
  [-0.49, '0°'],
  [0, '0°'],
  [-0, '0°'],
  [-0.6, '-1°'],
  [0.6, '1°'],
  [-5.4, '-5°'],
  [12.4, '12°'],
  [-0.5, '-1°'],
  [0.5, '1°'],
  [-1.5, '-2°'],
] as const) {
  test(`Temperature display case ${Object.is(value, -0) ? 'negative zero' : value}`, () => {
    assert.equal(temperature(value), expected);
  });
}

test('Missing and invalid temperatures remain unavailable', () => {
  for (const value of [null, undefined, NaN, Infinity, -Infinity]) {
    assert.equal(temperature(value as number | null), '–');
  }
});

test('Fahrenheit conversion keeps rounding and normalizes only displayed zero', () => {
  assert.equal(temperature(-17.8, 'F'), '0°');
  assert.equal(temperature(-18.2, 'F'), '-1°');
  assert.equal(temperature(0, 'F'), '32°');
  assert.equal(temperature(-0, 'F'), '32°');
});

test('Card, timeline, details and accessible names share zero formatting without mutating data', () => {
  const at = '2026-11-13T15:00:00Z';
  const metric = { value: -0.2, sourceCount: 1, sourceIds: ['OpenMeteo'] };
  const point = {
    validAtUtc: at,
    localTimeWithOffset: at,
    localDate: '2026-11-13',
    temperatureC: -0.2,
    feelsLikeC: -0,
    condition: 'Clear',
    isDay: true,
    metrics: { temperature: metric, feelsLike: { ...metric, value: -0 } },
  } as Point;
  const f = {
    servedAtUtc: '2026-11-13T12:10:00Z',
    collectionStartedAtUtc: '2026-11-13T12:10:00Z',
    status: 'complete',
    range: { stepHours: 3 },
    location: {
      locationId: 'fixture',
      name: 'Місто',
      latitude: 50,
      longitude: 30,
      timeZoneId: 'UTC',
    },
    days: [13, 14, 15, 16, 17].map((d) => ({ localDate: `2026-11-${d}` })),
    points: [point],
    todayModel: [],
    todaySlots: [at],
    solarDays: [],
    providerResults: [],
  } as unknown as Forecast;
  const before = JSON.stringify(f);
  const html = renderToStaticMarkup(
    <WeatherCard
      forecast={f}
      received={performance.now()}
      expires={Date.parse(f.servedAtUtc) + 3600000}
      unit="C"
      changeUnit={() => {}}
      refresh={() => {}}
      expire={() => {}}
      saved={false}
      limit={false}
      favoriteBusy={false}
      favorite={() => {}}
    />,
  );
  const dom = new JSDOM(html),
    doc = dom.window.document;
  assert.equal(doc.querySelector('#temperature')?.textContent, '0°');
  assert.equal(doc.querySelector('#timeline strong')?.textContent, '0°');
  assert.match(doc.querySelector('#timeline button')?.getAttribute('aria-label') ?? '', /0°/);
  assert.match(doc.querySelector('[data-metric=temperature]')?.textContent ?? '', /0°/);
  assert.doesNotMatch(html, /[-−]0°/);
  assert.equal(JSON.stringify(f), before);
  assert.equal(point.temperatureC, -0.2);
  assert.ok(Object.is(point.feelsLikeC, -0));
  dom.window.close();
});
