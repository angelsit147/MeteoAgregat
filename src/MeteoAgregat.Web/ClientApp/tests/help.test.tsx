import React from 'react';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { renderToStaticMarkup } from 'react-dom/server';
import { Source, Probability } from '../src/weather/Metrics';
import { TermsDocument } from '../src/components/PageDocument';
import { PasswordRequirements } from '../src/components/PasswordRequirements';
import { passwordChecks } from '../src/password';
test('Metric help describes the quantity without exposing per-metric provider lists', () => {
  for (const title of [
    'Температура',
    'Вітер',
    'Вологість',
    'Хмарність',
    'Тиск на рівні моря',
    'Видимість',
    'Схід і захід Сонця',
  ]) {
    const html = renderToStaticMarkup(<Source title={title} />);
    assert.match(html, /Пояснення/);
    for (const name of ['Open-Meteo', 'OpenWeather', 'MET Norway', 'WeatherAPI', '4 джерела'])
      assert.ok(!html.includes(name));
  }
});
test('Privacy is a complete static document with no consent checkbox or invented contact', () => {
  const html = renderToStaticMarkup(<TermsDocument privacy />);
  for (const text of ['Політика приватності', 'Геолокація', 'резервних копій'])
    assert.ok(html.toLowerCase().includes(text.toLowerCase()));
  assert.doesNotMatch(html, /<script|type="checkbox"|mailto:/);
  assert.doesNotMatch(html, /Відомості для погодження|ще не оприлюднені|відкрите питання/);
});
test('Shared requirements use the existing Unicode and UTF-16 policy', () => {
  const policy = {
    minimumLength: 8,
    maximumLength: 128,
    requireUppercase: true,
    requireLowercase: true,
    requireDigit: true,
    requireNonAlphanumeric: true,
    requiredUniqueCharacters: 1,
  };
  const valid = passwordChecks('Їжачок1!абв', policy);
  assert.ok(valid.every((x) => x[2]));
  assert.ok(passwordChecks('їжачок1!абв', policy).some((x) => !x[2]));
  assert.match(renderToStaticMarkup(<PasswordRequirements checks={valid} />), /data-met="true"/);
});
