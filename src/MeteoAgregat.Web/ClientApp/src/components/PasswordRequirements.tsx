import type { passwordChecks } from '../password';
// Список показує виконання серверних правил пароля також для допоміжних технологій.
export function PasswordRequirements({
  checks,
  id = 'passwordRules',
}: {
  checks: ReturnType<typeof passwordChecks>;
  id?: string;
}) {
  return (
    <ul className="password-rules" id={id} aria-label="Вимоги до пароля">
      {checks.map(([key, title, met]) => (
        <li key={key} data-rule={key} data-met={String(met)}>
          <span className="rule-icon" aria-hidden="true">
            {met ? '✓' : '○'}
          </span>
          <span>{title}</span>
          <span className="sr-only">{met ? ': виконано' : ': ще не виконано'}</span>
        </li>
      ))}
    </ul>
  );
}
