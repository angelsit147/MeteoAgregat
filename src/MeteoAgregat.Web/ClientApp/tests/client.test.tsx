import assert from 'node:assert/strict';
import { test } from 'node:test';
import { JSDOM } from 'jsdom';
import React, { StrictMode, act } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { InfoPopover } from '../src/InfoPopover';
import { passwordChecks } from '../src/password';
import { slots, expiry, type Forecast } from '../src/weather/types';
import { nearestPoint } from '../src/weather/model';
import { Probability } from '../src/weather/Metrics';
import { metricMeaning } from '../src/weather/metricMeaning';

test('Beaufort wind categories follow displayed precision and reject invalid inputs', () => {
  assert.equal(metricMeaning('windSpeed', 0.2)?.status, 'Штиль');
  assert.equal(metricMeaning('windSpeed', 0.3)?.status, 'Ледь відчутний вітер');
  assert.equal(metricMeaning('windSpeed', 3.4)?.status, 'Слабкий вітер');
  assert.equal(metricMeaning('windSpeed', 5.4)?.status, 'Слабкий вітер');
  assert.equal(metricMeaning('windSpeed', 5.5)?.status, 'Помірний вітер');
  for (const value of [null, -1, NaN, Infinity])
    assert.equal(metricMeaning('windSpeed', value), undefined);
  assert.equal(metricMeaning('temperature', -1), undefined);
  assert.match(metricMeaning('seaLevelPressure', 996.9)?.explanation ?? '', /рівня моря/);
  assert.match(metricMeaning('visibility', 500)?.explanation ?? '', /по горизонталі/);
  assert.equal(metricMeaning('humidity', 62.5), undefined);
});

test('Hourly chance retains period, source and zero; missing chance does not become zero', () => {
  const chance = {
    quality: 'Available',
    percent: 0,
    provider: 'OpenMeteo',
    event: 'Any',
    startAtUtc: '2026-11-19T14:00Z',
    endAtUtc: '2026-11-19T15:00Z',
  };
  const html = renderToStaticMarkup(<Probability chance={chance} zone="Europe/Kyiv" />);
  for (const part of ['0%', '16:00', '17:00', '0,1 мм']) assert.ok(html.includes(part));
  assert.doesNotMatch(renderToStaticMarkup(<Probability zone="UTC" />), /0%/);
});
test('InfoPopover labels the same dialog its button controls', () => {
  const dom = new JSDOM(
    renderToStaticMarkup(
      <InfoPopover title="Температура">
        <a href="/terms.html">Умови</a>
      </InfoPopover>,
    ),
  );
  const doc = dom.window.document,
    button = doc.querySelector('button')!,
    dialog = doc.getElementById(button.getAttribute('aria-controls')!)!;
  assert.equal(button.getAttribute('aria-expanded'), 'false');
  assert.equal(dialog.getAttribute('role'), 'dialog');
  assert.equal(dialog.querySelector('a')?.getAttribute('href'), '/terms.html');
  dom.window.close();
});
test('Unicode rules count UTF-16 units, ASCII digits and general categories', () => {
  const policy = {
    minimumLength: 8,
    maximumLength: 128,
    requireUppercase: true,
    requireLowercase: true,
    requireDigit: true,
    requireNonAlphanumeric: true,
    requiredUniqueCharacters: 4,
  };
  assert.ok(passwordChecks('Їжачок1!', policy).every((x) => x[2]));
  assert.equal(passwordChecks('Їжачок١!', policy).find((x) => x[0] === 'digit')?.[2], false);
  assert.equal(passwordChecks('Аа1!' + '😀'.repeat(63), policy)[0][2], false);
});
test('UTC slots switch to actual available model points across repeated local hours', () => {
  const stamps = ['2026-11-01T01:00:00-04:00', '2026-11-01T01:00:00-05:00'];
  const f = {
    days: [{ localDate: '2026-11-01' }],
    todaySlots: stamps,
    todayModel: [{ validAtUtc: stamps[0], temperatureC: 5 }],
    points: [{ validAtUtc: stamps[1], localDate: '2026-11-01', temperatureC: 9 }],
  } as Forecast;
  const now = Date.parse(stamps[0]) + 1800000,
    rows = slots(f, '2026-11-01', now);
  assert.deepEqual(
    rows.map((r) => [r.isPast, r.point?.temperatureC]),
    [
      [true, 5],
      [false, 9],
    ],
  );
  assert.equal(nearestPoint(rows, now)?.point?.temperatureC, 5);
  assert.equal(slots(f, '2026-11-01', Date.parse(stamps[1]) + 1)[1].available, false);
});
test('Only contributing MET data can shorten the aggregate expiry in the presentation', () => {
  const start = '2026-11-19T10:00Z',
    met = '2026-11-19T10:10Z';
  const f = {
    collectionStartedAtUtc: start,
    points: [{ metrics: {} }],
    providerResults: [{ provider: 'MetNorway', source: { httpExpiresAtUtc: met } }],
  } as Forecast;
  assert.equal(expiry(f), Date.parse(start) + 3600000);
  f.points[0].metrics.temperature = { value: 12, sourceCount: 1, sourceIds: ['MetNorway'] };
  assert.equal(expiry(f), Date.parse(met));
});
test('StrictMode bootstraps once and posts a single same-origin forgot-password mutation per submit', async (t) => {
  const dom = new JSDOM('<main></main>', { url: 'https://localhost/forgot-password.html' });
  const win = dom.window;
  t.after(() => win.close());
  for (const key of [
    'window',
    'document',
    'location',
    'history',
    'sessionStorage',
    'FormData',
    'Event',
    'CustomEvent',
    'Element',
  ])
    Object.defineProperty(globalThis, key, {
      value: key === 'window' ? win : win[key],
      configurable: true,
    });
  Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true, BroadcastChannel: undefined });
  const calls: { url: string; options: RequestInit }[] = [];
  globalThis.fetch = async (url, options) => {
    calls.push({ url: String(url), options: options! });
    return Response.json(
      String(url).endsWith('/csrf') ? { requestToken: 'fixture', termsVersion: 'v2' } : {},
    );
  };
  const { createRoot } = await import('react-dom/client');
  const { AuthForm, prepareAuth } = await import('../src/AuthForm');
  const root = createRoot(document.querySelector('main')!);
  await act(async () =>
    root.render(
      <StrictMode>
        <AuthForm {...prepareAuth('forgot-password')} />
      </StrictMode>,
    ),
  );
  assert.deepEqual(
    calls.map((c) => c.url),
    ['/api/auth/csrf'],
  );
  document.querySelector('input')!.value = 'fixture@example.invalid';
  await act(async () => {
    document
      .querySelector('form')!
      .dispatchEvent(new win.Event('submit', { bubbles: true, cancelable: true }));
  });
  assert.equal(calls.length, 2);
  assert.equal(calls[1].url, '/api/auth/forgot-password');
  assert.equal(calls[1].options.credentials, 'same-origin');
  assert.equal(calls[1].options.headers['X-CSRF-TOKEN'], 'fixture');
  await act(async () => root.unmount());
  win.close();
});
