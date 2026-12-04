import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  normalizedName,
  validName,
  nameChanged,
  settingsChanged,
  mergeSavedProfile,
} from '../src/profileDraft';
import type { Profile } from '../src/session';

const original: Profile = {
  userId: 'owner',
  email: 'fixture@example.invalid',
  displayName: 'Анна Марія',
  version: 'v1',
  temperatureUnit: 'C',
  defaultLocation: { locationId: 'kyiv', name: 'Київ' },
};

test('Name comparison follows server NFC and whitespace normalization', () => {
  for (const value of ['Анна Марія', '  Анна   Марія ', '\tАнна\u0085Марія\n', 'Анна\u00a0Марія']) {
    assert.equal(normalizedName(value), original.displayName);
    assert.equal(nameChanged({ ...original, displayName: value }, original), false);
  }
  assert.equal(normalizedName('і\u0308'), 'ї');
  assert.equal(normalizedName('\ufeffАнна'), '\ufeffАнна');
  assert.equal(nameChanged({ ...original, displayName: 'Нове ім’я' }, original), true);
});

test('Name validity preserves normalized length and control-character restrictions', () => {
  for (const value of ['', '  ', 'x'.repeat(81), 'Ім’я\u0000', 'Ім’я\u007f', 'Ім’я\u009f'])
    assert.equal(validName(value), false);
  for (const value of ['Я', 'x'.repeat(80), 'Їжачок', ' Анна\tМарія '])
    assert.equal(validName(value), true);
});

test('Settings compare canonical location ID and units independently', () => {
  assert.equal(settingsChanged({ ...original }, original), false);
  assert.equal(
    settingsChanged(
      { ...original, defaultLocation: { locationId: 'kyiv', name: 'Kyiv' } },
      original,
    ),
    false,
  );
  assert.equal(
    settingsChanged(
      { ...original, defaultLocation: { locationId: 'different', name: 'Київ' } },
      original,
    ),
    true,
  );
  assert.equal(settingsChanged({ ...original, temperatureUnit: 'F' }, original), true);
  assert.equal(settingsChanged({ ...original, defaultLocation: null }, original), true);
  assert.equal(
    settingsChanged({ ...original, defaultLocation: null }, { ...original, defaultLocation: null }),
    false,
  );
});

test('Saved name updates baseline version without losing unrelated settings or newer name', () => {
  const sent = { ...original, displayName: ' Нова  назва ', temperatureUnit: 'F' as const };
  const saved = { ...original, displayName: 'Нова назва', version: 'v2' };
  const result = mergeSavedProfile(sent, sent, saved, 'name');
  assert.equal(result.displayName, 'Нова назва');
  assert.equal(result.temperatureUnit, 'F');
  assert.equal(result.version, 'v2');
  assert.equal(
    mergeSavedProfile({ ...sent, displayName: 'Наступна' }, sent, saved, 'name').displayName,
    'Наступна',
  );
});

test('Settings response preserves newer edits and unsaved name', () => {
  const sent = { ...original, displayName: 'Чернетка', temperatureUnit: 'F' as const };
  const saved = { ...original, temperatureUnit: 'F' as const, version: 'v2' };
  const latest = { ...sent, temperatureUnit: 'C' as const, defaultLocation: null };
  const result = mergeSavedProfile(latest, sent, saved, 'settings');
  assert.equal(result.displayName, 'Чернетка');
  assert.equal(result.temperatureUnit, 'C');
  assert.equal(result.defaultLocation, null);
  assert.equal(result.version, 'v2');
  assert.equal(settingsChanged(result, saved), true);
});
