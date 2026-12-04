import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { test } from 'node:test';
import React from 'react';
import { JSDOM } from 'jsdom';
import { renderToStaticMarkup } from 'react-dom/server';
import { AppLayout } from '../src/components/AppLayout';
import { TermsDocument } from '../src/components/PageDocument';
import { FormField } from '../src/components/FormField';
import { StatusMessage, LoadingState, ErrorState, Button } from '../src/components/Feedback';
import { tokens } from '../src/styles/tokens';

const web = new URL('../../wwwroot/', import.meta.url);

test('All six interactive HTML entry points contain only metadata and the React root', () => {
  for (const name of [
    'index',
    'login',
    'register',
    'forgot-password',
    'reset-password',
    'profile',
  ]) {
    const dom = new JSDOM(readFileSync(new URL(name + '.html', web), 'utf8'));
    const { document } = dom.window;
    assert.equal(document.body.children.length, 1, name);
    assert.equal(document.body.firstElementChild?.id, 'root', name);
    assert.equal(document.body.textContent?.trim(), '', name);
    assert.equal(
      document.querySelector('link[rel=stylesheet]')?.getAttribute('href'),
      '/assets/react/client.css',
    );
    assert.equal(document.querySelector('script')?.getAttribute('src'), '/assets/react/client.js');
    dom.window.close();
  }
});

test('Shared React layout owns the semantic landmarks, skip link and page containers', () => {
  for (const page of ['home', 'auth', 'profile', 'terms'] as const) {
    const dom = new JSDOM(
      renderToStaticMarkup(
        <AppLayout page={page}>
          <p>Вміст</p>
        </AppLayout>,
      ),
    );
    const { document } = dom.window;
    for (const selector of [
      'header.site-header',
      'main#main',
      'footer.site-footer',
      'a.skip-link[href="#main"]',
    ])
      assert.equal(document.querySelectorAll(selector).length, 1, page + selector);
    assert.ok(
      document.querySelector(
        page === 'home'
          ? '#weatherApp'
          : page === 'auth'
            ? '#authCard'
            : page === 'profile'
              ? '#profileApp'
              : '#termsContent',
      ),
    );
    assert.equal(document.querySelectorAll('p main, p div, p section, p form').length, 0);
    dom.window.close();
  }
});

test('Published legal document is generated entirely from React and needs no JavaScript', () => {
  const expected = '<!doctype html>' + renderToStaticMarkup(<TermsDocument />);
  assert.equal(readFileSync(new URL('assets/react/terms.html', web), 'utf8'), expected);
  const dom = new JSDOM(expected);
  assert.equal(dom.window.document.querySelectorAll('script').length, 0);
  assert.match(dom.window.document.querySelector('main')?.textContent ?? '', /Про сервіс та умови/);
  assert.ok(dom.window.document.getElementById('weather-sources'));
  dom.window.close();
});

test('Styles are TypeScript sources, with static CSS output and preserved responsive/focus rules', () => {
  assert.equal(existsSync(new URL('assets/css/site.css', web)), false);
  assert.equal(existsSync(new URL('../terms.template.html', import.meta.url)), false);
  const files = readdirSync(new URL('../src/', import.meta.url), { recursive: true }).map(String);
  assert.equal(files.filter((f) => f.endsWith('.css')).length, 0);
  assert.ok(files.filter((f) => f.endsWith('.css.ts')).length >= 5);
  const css = readFileSync(new URL('assets/react/client.css', web), 'utf8');
  for (const rule of [
    ':focus-visible',
    '@media',
    'prefers-reduced-motion',
    '.source-info:before',
    '.past-slot',
  ])
    assert.ok(css.includes(rule), rule);
  assert.equal(tokens.size.infoGlyph, '18px');
  assert.equal(tokens.color.blue, '#2558d9');
  const client = readFileSync(new URL('../src/client.tsx', import.meta.url), 'utf8');
  assert.ok(client.includes("import './styles'"));
  assert.doesNotMatch(client, /querySelector|innerHTML|createPortal/);
});

test('Shared form fields and feedback preserve native labels, status and button semantics', () => {
  const dom = new JSDOM(
    renderToStaticMarkup(
      <>
        <FormField id="fixture" label="Назва">
          <input id="fixture" />
        </FormField>
        <StatusMessage id="status">Повідомлення</StatusMessage>
        <LoadingState title="Завантаження" description="Очікуйте" />
        <ErrorState title="Помилка" description="Повторіть" />
        <Button>Повторити</Button>
      </>,
    ),
  );
  const doc = dom.window.document;
  assert.equal(doc.querySelector('label')?.control, doc.getElementById('fixture'));
  assert.equal(doc.getElementById('status')?.getAttribute('role'), 'status');
  assert.equal(doc.getElementById('status')?.getAttribute('aria-live'), 'polite');
  assert.equal(doc.querySelector('button')?.getAttribute('type'), 'button');
  assert.equal(doc.querySelector('.loader')?.getAttribute('aria-hidden'), 'true');
  dom.window.close();
});

test('Footer identifies the service and links all four providers safely', () => {
  const document = new JSDOM(renderToStaticMarkup(<AppLayout page="profile">Profile</AppLayout>))
    .window.document;
  const footer = document.querySelector('footer')!;
  assert.ok(footer.textContent?.includes('MeteoAgregat · вебсервіс прогнозування погоди'));
  for (const href of [
    'https://open-meteo.com/',
    'https://openweathermap.org/',
    'https://www.met.no/',
    'https://www.weatherapi.com/',
  ]) {
    const link = footer.querySelector(`a[href="${href}"]`)!;
    assert.ok(link);
    assert.equal(link.getAttribute('target'), '_blank');
    assert.equal(link.getAttribute('rel'), 'noopener noreferrer');
  }
  assert.ok(footer.querySelector('a[href="/terms.html"]'));
  assert.ok(footer.querySelector('a[href="/privacy.html"]'));
});

for (const privacy of [false, true]) {
  test(`Legal document records bounded session defaults: ${privacy ? 'privacy' : 'terms'}`, () => {
    const document = new JSDOM(renderToStaticMarkup(<TermsDocument privacy={privacy} />)).window
      .document;
    const text = document.querySelector('main')!.textContent!.replace(/\s+/g, ' ');
    assert.match(text, /12 годин/);
    assert.match(text, /30 хвилин/);
    assert.match(text, /30 діб/);
    assert.match(text, /14 діб/);
    assert.doesNotMatch(text, /безстроковий вхід|безстрокова сесія/);
  });
}
