import { PasswordRequirements } from './components/PasswordRequirements';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { csrf, errorMessage, request, type PasswordPolicy } from './api';
import { passwordChecks } from './password';
import { FormField } from './components/FormField';
import { clearAccount, completeIdentityChange } from './session';

const fields = [
  ['currentPassword', 'Поточний пароль'],
  ['newPassword', 'Новий пароль'],
  ['confirmPassword', 'Повторіть новий пароль'],
] as const;

// Форма зміни пароля поєднує чинний пароль із перевіркою нових даних і станом запиту.
export function ChangePassword() {
  const [open, setOpen] = useState(false);
  const toggle = useRef<HTMLButtonElement>(null);
  const [policy, setPolicy] = useState<PasswordPolicy>();
  const [checks, setChecks] = useState<ReturnType<typeof passwordChecks>>([]);
  const [visible, setVisible] = useState<Record<string, boolean>>({});
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);
  const [match, setMatch] = useState<boolean | null>(null);
  function feedback() {
    const fields = formRef.current?.elements;
    const value = (fields?.namedItem('newPassword') as HTMLInputElement | null)?.value || '';
    const confirmation =
      (fields?.namedItem('confirmPassword') as HTMLInputElement | null)?.value || '';
    if (policy) setChecks(passwordChecks(value, policy));
    if (confirmation) setMatch(value === confirmation);
    else setMatch(null);
  }
  useEffect(() => {
    if (!open) return;
    const timer = setInterval(() => {
      if (document.visibilityState === 'visible') feedback();
    }, 500);
    return () => clearInterval(timer);
  }, [policy, open]);
  const sending = useRef(false);
  const active = useRef(false);

  useEffect(() => {
    active.current = true;
    let current = true;
    void csrf()
      .then(({ passwordPolicy }) => {
        if (current) {
          setPolicy(passwordPolicy);
          setChecks(passwordChecks('', passwordPolicy));
        }
      })
      .catch((error) => {
        if (current) setMessage(errorMessage(error));
      });
    return () => {
      current = false;
      active.current = false;
    };
  }, []);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!policy || sending.current) return;
    const form = event.currentTarget;
    const data = new FormData(form);
    const currentPassword = String(data.get('currentPassword') ?? '');
    const newPassword = String(data.get('newPassword') ?? '');
    const confirmPassword = String(data.get('confirmPassword') ?? '');
    if (newPassword !== confirmPassword) {
      setMessage('Нові паролі не збігаються.');
      return;
    }
    if (passwordChecks(newPassword, policy).some((check) => !check[2])) {
      setMessage('Перевірте вимоги до нового пароля.');
      return;
    }
    sending.current = true;
    setBusy(true);
    setMessage('');
    try {
      await request('/api/auth/change-password', {
        method: 'POST',
        access: 'private',
        body: { currentPassword, newPassword, confirmPassword },
      });
      if (!active.current) return;
      clearAccount();
      completeIdentityChange();
      location.assign('/login.html?passwordChanged=1');
    } catch (error) {
      if (active.current) setMessage(errorMessage(error));
    } finally {
      // Парольні поля очищуються після кожного завершеного запиту зміни пароля.
      form.reset();
      setChecks(passwordChecks('', policy));
      setVisible({});
      setMatch(null);
      setBusy(false);
      sending.current = false;
    }
  }

  return (
    <section className="card form-card" aria-labelledby="changePasswordTitle">
      <h2 id="changePasswordTitle">
        <button
          ref={toggle}
          id="toggleChangePassword"
          className="password-disclosure"
          type="button"
          aria-expanded={open}
          aria-controls="changePasswordPanel"
          disabled={busy}
          onClick={() => {
            formRef.current?.reset();
            setVisible({});
            setMatch(null);
            setMessage('');
            setChecks(policy ? passwordChecks('', policy) : []);
            setOpen(!open);
            toggle.current?.focus();
          }}
        >
          Змінити пароль <span aria-hidden="true">{open ? '−' : '+'}</span>
        </button>
      </h2>
      <div id="changePasswordPanel" hidden={!open}>
        <p className="muted small">Після зміни пароля потрібно увійти знову на всіх пристроях.</p>
        <form
          ref={formRef}
          onInput={() => {
            setMessage('');
            feedback();
          }}
          id="changePasswordForm"
          onSubmit={submit}
        >
          {fields.map(([name, title]) => (
            <FormField key={name} id={'change-' + name} label={title}>
              <div className="password-field">
                <input
                  id={'change-' + name}
                  name={name}
                  required
                  maxLength={128}
                  autoComplete={name === 'currentPassword' ? 'current-password' : 'new-password'}
                  type={visible[name] ? 'text' : 'password'}
                  aria-describedby={name === 'newPassword' ? 'changePasswordRules' : undefined}
                  onInput={
                    name === 'newPassword'
                      ? (e) => {
                          if (policy) setChecks(passwordChecks(e.currentTarget.value, policy));
                        }
                      : undefined
                  }
                />
                <button
                  type="button"
                  className="password-toggle"
                  aria-label={visible[name] ? 'Приховати пароль' : 'Показати пароль'}
                  aria-pressed={!!visible[name]}
                  onClick={() =>
                    setVisible((previous) => ({ ...previous, [name]: !previous[name] }))
                  }
                >
                  {visible[name] ? 'Сховати' : 'Показати'}
                </button>
              </div>
              {name === 'newPassword' && (
                <PasswordRequirements checks={checks} id="changePasswordRules" />
              )}
            </FormField>
          ))}
          <p className="password-match" role="status" hidden={match === null} data-matched={match}>
            {match ? 'Паролі збігаються' : 'Паролі не збігаються'}
          </p>
          <p id="changePasswordMessage" className="notice error" role="status" hidden={!message}>
            {message}
          </p>
          <button type="submit" className="button primary" disabled={!policy || busy}>
            Зберегти новий пароль
          </button>
        </form>
      </div>
    </section>
  );
}
