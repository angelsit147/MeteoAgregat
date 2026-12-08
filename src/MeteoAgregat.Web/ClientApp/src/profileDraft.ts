import type { Profile } from './session';

export function normalizedName(value: string) {
  return value
    .normalize('NFC')
    .split(/[\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+/)
    .filter(Boolean)
    .join(' ');
}

export function validName(value: string) {
  const normalized = normalizedName(value);
  return (
    normalized.length >= 1 &&
    normalized.length <= 80 &&
    !/[\u0000-\u001f\u007f-\u009f]/.test(normalized)
  );
}

export function nameChanged(draft: Profile, baseline: Profile) {
  return normalizedName(draft.displayName) !== normalizedName(baseline.displayName);
}

export function settingsChanged(draft: Profile, baseline: Profile) {
  return (
    draft.temperatureUnit !== baseline.temperatureUnit ||
    (draft.defaultLocation?.locationId ?? null) !== (baseline.defaultLocation?.locationId ?? null)
  );
}

// Збережені поля приймаються лише якщо користувач не змінив їх під час запиту.
export function mergeSavedProfile(
  latest: Profile,
  sent: Profile,
  saved: Profile,
  section: 'name' | 'settings',
): Profile {
  return {
    ...saved,
    displayName:
      section === 'name' && latest.displayName === sent.displayName
        ? saved.displayName
        : latest.displayName,
    temperatureUnit:
      section === 'settings' && latest.temperatureUnit === sent.temperatureUnit
        ? saved.temperatureUnit
        : latest.temperatureUnit,
    defaultLocation:
      section === 'settings' &&
      (latest.defaultLocation?.locationId ?? null) === (sent.defaultLocation?.locationId ?? null)
        ? saved.defaultLocation
        : latest.defaultLocation,
  };
}
