import React from 'react';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { renderToStaticMarkup } from 'react-dom/server';
import { WeatherCard } from '../src/weather/ForecastCard';
import type { Forecast, Point } from '../src/weather/types';
for (const [past, count, warning, reduced = false] of [
  [false, 4, false],
  [false, 3, false],
  [false, 2, true],
  [false, 1, true],
  [true, 2, false],
  [true, 1, true],
  [false, 0, false],
  [true, 0, false],
  [false, 3, true, true],
] as const) {
  test(`Temperature coverage warning follows the ${past ? 'model' : 'future'} threshold with ${count} sources${reduced ? ' and reduced signal' : ''}`, () => {
    const at = past ? '2026-11-13T12:00:00Z' : '2026-11-13T15:00:00Z';
    const point = {
      validAtUtc: at,
      localTimeWithOffset: at,
      localDate: '2026-11-13',
      temperatureC: count ? 10 : null,
      reducedSources: reduced,
      feelsLikeC: 9,
      condition: 'Clear',
      isDay: true,
      metrics: {
        [past ? 'Temperature' : 'temperature']: {
          value: count ? 10 : null,
          sourceCount: count,
          sourceIds: ['OpenMeteo', 'WeatherApi', 'OpenWeather', 'MetNorway'].slice(0, count),
        },
      },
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
      points: past ? [] : [point],
      todayModel: past ? [point] : [],
      todaySlots: [at],
      solarDays: [],
      providerResults: [],
    } as unknown as Forecast;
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
    assert.equal(html.includes('Менше джерел'), warning);
    if (count === 0) {
      assert.match(html, /unavailable-slot/);
      assert.match(html, /Дані недоступні/);
      assert.doesNotMatch(html, /id="temperature"/);
    }
    assert.doesNotMatch(html, /aria-label="[^"]*(Open-Meteo|WeatherAPI)/);
  });
}
