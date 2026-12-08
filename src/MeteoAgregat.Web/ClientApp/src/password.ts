import type { PasswordPolicy } from './api';

// Клієнтські підказки використовують серверні правила та узгоджені Unicode-категорії.
export function passwordChecks(value: string, policy: PasswordPolicy): [string, string, boolean][] {
  return [
    [
      'length',
      `${policy.minimumLength}–${policy.maximumLength} символів`,
      value.length >= policy.minimumLength &&
        value.length <= policy.maximumLength &&
        /[^\p{Z}\u0009-\u000d\u0085]/u.test(value) &&
        !/[\uD800-\uDFFF]/u.test(value),
    ],
    ...(policy.requireUppercase
      ? [['uppercase', 'Велика літера', /\p{Lu}/u.test(value)] as [string, string, boolean]]
      : []),
    ...(policy.requireLowercase
      ? [['lowercase', 'Мала літера', /\p{Ll}/u.test(value)] as [string, string, boolean]]
      : []),
    ...(policy.requireDigit
      ? [['digit', 'Цифра (0–9)', /[0-9]/.test(value)] as [string, string, boolean]]
      : []),
    ...(policy.requireNonAlphanumeric
      ? [
          [
            'symbol',
            'Спеціальний символ (наприклад, ! або пробіл)',
            /[^\p{L}\p{M}\p{N}]/u.test(value),
          ] as [string, string, boolean],
        ]
      : []),
    ...(policy.requiredUniqueCharacters > 1
      ? [
          [
            'unique',
            `Різних символів: щонайменше ${policy.requiredUniqueCharacters}`,
            new Set(value.split('')).size >= policy.requiredUniqueCharacters,
          ] as [string, string, boolean],
        ]
      : []),
  ];
}
