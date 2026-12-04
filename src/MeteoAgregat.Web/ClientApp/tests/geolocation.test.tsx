import React from 'react';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { renderToStaticMarkup } from 'react-dom/server';
import { LocationConfirmation, placeLabel } from '../src/weather/LocationConfirmation';

test('Location preview labels remain approximate, localized and escaped', () => {
  const label = { name: '<Place>', adminRegion: 'Region', countryCode: 'UA' };
  assert.equal(placeLabel(label), '<Place>, Region, Україна');
  const html = renderToStaticMarkup(
    <LocationConfirmation
      proposal={{ lat: 50, lon: 30, accuracy: 1200, label }}
      cancel={() => {}}
      confirm={() => {}}
    />,
  );
  assert.match(html, /aria-modal="true"/);
  assert.match(html, /aria-labelledby="locationConfirmationTitle"/);
  assert.match(html, /&lt;Place&gt;/);
  assert.match(html, /Ми приблизно визначили ваше місце:/);
  assert.match(html, /Координати від браузера: 50\.0000.*30\.0000/s);
  assert.match(html, /Це ваше місцеперебування\?/);
  assert.doesNotMatch(html, /не гарантує|найближче розпізнане|Оцінка браузера|±/);
  assert.doesNotMatch(html, /OpenWeather|<img|<a\s|Прогноз буде/);
  assert.match(html, /Ні, інше місце/);
  assert.match(html, /Так, продовжити/);
});

test('Missing label offers explicit coordinate acceptance without an invented place', () => {
  const html = renderToStaticMarkup(
    <LocationConfirmation
      proposal={{ lat: 0, lon: 0, accuracy: null, label: null }}
      cancel={() => {}}
      confirm={() => {}}
    />,
  );
  assert.match(html, /Не вдалося визначити назву/);
  assert.match(html, /Використати ці координати/);
  assert.match(html, /Вибрати місто вручну/);
  assert.doesNotMatch(html, /±/);
});
