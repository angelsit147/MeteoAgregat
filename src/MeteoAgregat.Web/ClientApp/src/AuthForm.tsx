import { useEffect, useRef, useState, type FormEvent } from 'react';
import { clearCsrf, csrf, errorMessage, request, type PasswordPolicy } from './api';
import { account, clearAccount, completeIdentityChange, loadAccount } from './session';
import { localReturn } from './navigation';
import { passwordChecks } from './password';
import { PasswordRequirements } from './components/PasswordRequirements';
import { FormField } from './components/FormField';

export type AuthPage = 'register' | 'login' | 'forgot-password' | 'reset-password';
const actions = {
  register: 'Створити акаунт',
  login: 'Увійти',
  'forgot-password': 'Запитати інструкцію',
  'reset-password': 'Зберегти новий пароль',
};
const labels: Record<string, string> = {
  email: 'Електронна пошта',
  displayName: 'Ваше ім’я',
  password: 'Пароль',
  newPassword: 'Новий пароль',
  confirmPassword: 'Повторіть пароль',
};

// Початкові параметри форми узгоджують маршрут повернення та посилання відновлення.
export function prepareAuth(page: AuthPage) {
  const query = new URLSearchParams(location.search);
  const reset =
    page === 'reset-password' ? { email: query.get('email'), token: query.get('token') } : null;
  // Параметри відновлення вилучаються з адресного рядка після читання в пам’ять.
  if (reset) history.replaceState(null, '', '/reset-password.html');
  return {
    page,
    reset,
    returnTo: localReturn(query.get('returnUrl')),
    registered: query.get('registered') === '1',
    passwordChanged: page === 'login' && query.get('passwordChanged') === '1',
    returning: query.has('returnUrl'),
  };
}
// Спільна форма керує валідацією й асинхронними станами облікових операцій.
export function AuthForm({
  page,
  reset,
  returnTo,
  registered,
  returning,
  passwordChanged,
}: ReturnType<typeof prepareAuth>) {
  const register = page === 'register',
    login = page === 'login',
    forgot = page === 'forgot-password';
  const creating = register || page === 'reset-password';
  const emailRevision = useRef(0),
    lastEmail = useRef('');
  const [invalidToken, setInvalidToken] = useState(false);
  function emailChanged() {
    if (!forgot) return;
    const value =
      (form.current?.elements.namedItem('email') as HTMLInputElement | null)?.value || '';
    if (value === lastEmail.current) return;
    lastEmail.current = value;
    ++emailRevision.current;
    setMessage('');
    setSuccess(false);
    setErrors({});
  }
  const invalid =
    !!reset &&
    (!reset.email || !reset.token || reset.token.length > 4096 || !/^[\w-]+$/.test(reset.token));
  const form = useRef<HTMLFormElement>(null),
    sending = useRef(false);
  const [metadata, setMetadata] = useState<Awaited<ReturnType<typeof csrf>>>();
  const [load, setLoad] = useState(0),
    [retry, setRetry] = useState(false),
    [busy, setBusy] = useState(false);
  const [blocked, setBlocked] = useState(account.pendingLogout),
    [cooldown, setCooldown] = useState(0);
  const [done, setDone] = useState(false),
    [visible, setVisible] = useState<Record<string, boolean>>({});
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [password, setPassword] = useState(''),
    [confirmation, setConfirmation] = useState(''),
    [touched, touch] = useState(false);
  const [message, setMessage] = useState(
    invalid
      ? 'Посилання недійсне або строк його дії минув. Запросіть нове посилання, щоб змінити пароль.'
      : passwordChanged
        ? 'Пароль змінено. Увійдіть із новим паролем.'
        : registered
          ? 'Акаунт створено. Увійдіть зі своїм паролем.'
          : '',
  );
  const [success, setSuccess] = useState(registered || passwordChanged);
  useEffect(() => {
    const update = () => setBlocked(account.pendingLogout);
    window.addEventListener('accountchanged', update);
    return () => window.removeEventListener('accountchanged', update);
  }, []);
  useEffect(() => {
    let current = true;
    if (!invalid && !blocked)
      csrf()
        .then((data) => {
          if (!current) return;
          if (creating && !validPolicy(data.passwordPolicy))
            throw Error('Не вдалося завантажити вимоги до пароля. Повторіть підготовку форми.');
          setMetadata(data);
          setRetry(false);
        })
        .catch((e) => {
          if (current) {
            setMessage(errorMessage(e));
            setSuccess(false);
            setRetry(true);
          }
        });
    return () => {
      current = false;
    };
  }, [load, invalid, blocked, creating]);
  useEffect(() => {
    if (!cooldown) return;
    const timer = setTimeout(() => setCooldown(0), Math.max(0, cooldown - Date.now()));
    return () => clearTimeout(timer);
  }, [cooldown]);
  function readPasswords() {
    const fields = form.current?.elements;
    setPassword(
      (fields?.namedItem(register ? 'password' : 'newPassword') as HTMLInputElement | null)
        ?.value || '',
    );
    const confirmation =
      (fields?.namedItem('confirmPassword') as HTMLInputElement | null)?.value || '';
    setConfirmation(confirmation);
    if (confirmation) touch(true);
  }
  useEffect(() => {
    if (!creating && !forgot) return;
    const timer = setInterval(() => {
      if (document.visibilityState === 'visible') {
        if (creating) readPasswords();
        if (forgot) emailChanged();
      }
    }, 500);
    return () => clearInterval(timer);
  }, [creating, forgot]);
  const policy = metadata?.passwordPolicy;
  const checks = policy ? passwordChecks(password, policy) : [];
  const names = register
    ? ['displayName', 'email', 'password', 'confirmPassword']
    : login
      ? ['email', 'password']
      : forgot
        ? ['email']
        : ['newPassword', 'confirmPassword'];
  // Надсилання використовує поточні дані форми та захисні параметри серверного API.
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (
      !metadata ||
      invalid ||
      done ||
      sending.current ||
      account.pendingLogout ||
      cooldown > Date.now()
    )
      return;
    emailChanged();
    const revision = emailRevision.current;
    const submittedEmail = (form.current?.elements.namedItem('email') as HTMLInputElement | null)
      ?.value;
    // Результат відновлення пароля прив’язується до адреси та покоління запиту.
    const isCurrent = () =>
      !forgot ||
      (revision === emailRevision.current &&
        submittedEmail ===
          (form.current?.elements.namedItem('email') as HTMLInputElement | null)?.value);
    const element = event.currentTarget,
      fields = new FormData(element),
      get = (name: string) => String(fields.get(name) ?? '');
    const validation: Record<string, string> = {};
    for (const input of element.querySelectorAll('input')) {
      if (!input.checkValidity())
        validation[input.name] =
          input.type === 'checkbox'
            ? 'Підтвердьте згоду, щоб продовжити.'
            : input.type === 'email'
              ? 'Введіть коректну електронну пошту.'
              : 'Заповніть це поле коректно.';
    }
    if (register && (!get('displayName').trim() || /[\u0000-\u001f]/.test(get('displayName'))))
      validation.displayName = 'Ім’я має містити від 1 до 80 символів.';
    if (
      (register || reset) &&
      get(register ? 'password' : 'newPassword') !== get('confirmPassword')
    )
      validation.confirmPassword = 'Паролі не збігаються.';
    if (
      creating &&
      passwordChecks(get(register ? 'password' : 'newPassword'), metadata.passwordPolicy).some(
        (x) => !x[2],
      )
    )
      validation[register ? 'password' : 'newPassword'] = 'Виконайте всі вимоги до пароля.';
    setErrors(validation);
    const first = Object.keys(validation)[0];
    if (first) {
      (element.elements.namedItem(first) as HTMLInputElement)?.focus();
      return;
    }
    sending.current = true;
    setBusy(true);
    setMessage('');
    setSuccess(false);
    try {
      const email = get('email').trim();
      const body = register
        ? {
            displayName: get('displayName').trim(),
            email,
            password: get('password'),
            confirmPassword: get('confirmPassword'),
            acceptedTerms: fields.has('acceptedTerms'),
            termsVersion: metadata.termsVersion,
          }
        : login
          ? { email, password: get('password'), rememberMe: fields.has('rememberMe') }
          : forgot
            ? { email }
            : {
                ...reset,
                newPassword: get('newPassword'),
                confirmPassword: get('confirmPassword'),
              };
      await request('/api/auth/' + page, {
        method: 'POST',
        body,
        access: login ? 'optional' : 'public',
      });
      if (!isCurrent()) return;
      if (register)
        location.assign('/login.html?registered=1&returnUrl=' + encodeURIComponent(returnTo));
      else if (login) {
        completeIdentityChange();
        await loadAccount();
        if (account.user)
          location.assign(
            account.profile?.defaultLocation && returnTo !== '/profile.html' ? '/' : returnTo,
          );
        else
          setMessage(
            'Вхід виконано, але приватні дані не завантажено. Перейдіть на головну або спробуйте пізніше.',
          );
      } else if (forgot) {
        setSuccess(true);
        setMessage(
          'Якщо акаунт існує, інструкцію буде надіслано на пошту. Перевірте також папку «Спам».',
        );
      } else {
        if (reset) {
          reset.email = null;
          reset.token = null;
        }
        clearAccount();
        completeIdentityChange();
        setDone(true);
        setSuccess(true);
        setMessage('Пароль змінено. Попередні сесії відкликано. Увійдіть із новим паролем.');
      }
    } catch (error) {
      // Обмеження повторного запиту зберігається навіть для застарілої відповіді.
      if (!isCurrent()) {
        const stale = error as { status?: number; retryAfter?: number };
        if (stale.status === 429 && stale.retryAfter)
          setCooldown(Date.now() + stale.retryAfter * 1000);
        return;
      }
      const e = error as {
        status?: number;
        retryAfter?: number;
        code?: string;
        fields?: Record<string, string[]>;
      };
      const messages: Record<string, string> = {};
      if (e.code === 'email_exists')
        messages.email = 'Ця пошта вже зареєстрована. Увійдіть або відновіть пароль.';
      for (const [key, value] of Object.entries(e.fields || {})) {
        if (Array.isArray(value))
          messages[key.replace(/^\$\./, '').replace(/^[A-Z]/, (x) => x.toLowerCase())] =
            value.join(' ');
      }
      if (
        e.code === 'invalid_reset_token' ||
        e.code === 'invalid_token' ||
        e.code === 'reset_invalid'
      )
        setInvalidToken(true);
      setErrors(messages);
      setMessage(
        e.code === 'reset_invalid'
          ? 'Посилання недійсне або строк його дії минув. Запросіть нове посилання, щоб змінити пароль.'
          : errorMessage(error),
      );
      if (e.status === 429 && e.retryAfter) setCooldown(Date.now() + e.retryAfter * 1000);
    } finally {
      // Після завершення запиту парольні поля й стан їх видимості очищуються.
      for (const key of ['password', 'newPassword', 'confirmPassword']) {
        const input = element.elements.namedItem(key) as HTMLInputElement | null;
        if (input) input.value = '';
      }
      setVisible({});
      setPassword('');
      setConfirmation('');
      touch(false);
      sending.current = false;
      setBusy(false);
    }
  }
  const matched = !!confirmation && confirmation === password;
  return (
    <>
      {login && (
        <p className="muted">
          {returning
            ? 'Для обраних міст потрібен акаунт. Увійдіть: і поверніться до прогнозу.'
            : 'Раді знову вас бачити. Ваші міста й налаштування вже тут.'}
        </p>
      )}
      <div
        id="formMessage"
        className={'notice ' + (forgot ? 'info' : success ? 'success' : 'error')}
        role="status"
        aria-live="polite"
        hidden={!message}
      >
        {message}
        {retry && (
          <button
            type="button"
            className="text-button"
            onClick={() => {
              clearCsrf();
              setMessage('');
              setLoad((v) => v + 1);
            }}
          >
            Повторити підготовку форми
          </button>
        )}
        {done && (
          <a className="button primary full" href="/login.html">
            Увійти з новим паролем
          </a>
        )}
      </div>
      <form
        ref={form}
        id="authForm"
        noValidate
        onSubmit={submit}
        onInput={(event) => {
          const input = event.target as HTMLInputElement;
          if (!input.name) return;
          setErrors((current) => {
            const next = { ...current };
            delete next[input.name];
            if (/password/i.test(input.name)) delete next.confirmPassword;
            return next;
          });
          if (!forgot && !retry && !sending.current) {
            setMessage('');
            setSuccess(false);
          }
        }}
        aria-busy={busy}
        hidden={invalid || invalidToken || done}
      >
        {names.map((name) => {
          const secret = /password/i.test(name),
            isPrimary = creating && name === (register ? 'password' : 'newPassword'),
            isConfirmation = creating && name === 'confirmPassword';
          return (
            <FormField key={name} id={name} label={labels[name]}>
              <div className={secret ? 'password-field' : 'input-wrap'}>
                <input
                  id={name}
                  name={name}
                  type={
                    secret
                      ? visible[name]
                        ? 'text'
                        : 'password'
                      : name === 'email'
                        ? 'email'
                        : 'text'
                  }
                  autoComplete={
                    secret
                      ? login
                        ? 'current-password'
                        : 'new-password'
                      : name === 'email'
                        ? 'username'
                        : 'nickname'
                  }
                  required
                  maxLength={secret ? (policy?.maximumLength ?? 128) : name === 'email' ? 254 : 80}
                  minLength={secret && !login ? (policy?.minimumLength ?? 8) : undefined}
                  aria-invalid={errors[name] ? true : undefined}
                  aria-describedby={
                    (isPrimary
                      ? 'passwordRules passwordProgress '
                      : isConfirmation
                        ? 'passwordMatch '
                        : '') +
                    name +
                    '-error'
                  }
                  onInput={
                    name === 'email' && forgot ? emailChanged : creating ? readPasswords : undefined
                  }
                  onBlur={isConfirmation ? () => touch(true) : undefined}
                />
                {secret && (
                  <button
                    type="button"
                    className="password-toggle"
                    data-password={name}
                    aria-label={visible[name] ? 'Приховати пароль' : 'Показати пароль'}
                    aria-pressed={!!visible[name]}
                    onClick={() => setVisible({ ...visible, [name]: !visible[name] })}
                  >
                    {visible[name] ? 'Сховати' : 'Показати'}
                  </button>
                )}
              </div>
              {isPrimary && (
                <>
                  <PasswordRequirements checks={checks} />
                  <p className="sr-only" id="passwordProgress" role="status" aria-live="polite">
                    {password &&
                      'Виконано ' +
                        checks.filter((x) => x[2]).length +
                        ' із ' +
                        checks.length +
                        ' вимог.'}
                  </p>
                </>
              )}
              {isConfirmation && (
                <p
                  id="passwordMatch"
                  className="password-match"
                  role="status"
                  aria-live="polite"
                  hidden={!touched}
                  data-matched={matched}
                >
                  {matched ? '✓ Паролі збігаються' : 'Паролі не збігаються'}
                </p>
              )}
              <span className="field-error" id={name + '-error'}>
                {errors[name]}
              </span>
            </FormField>
          );
        })}
        {register && (
          <div className="field checkbox-field">
            <label>
              <input
                type="checkbox"
                id="acceptedTerms"
                name="acceptedTerms"
                required
                aria-describedby="acceptedTerms-error"
                aria-invalid={errors.acceptedTerms ? true : undefined}
              />{' '}
              Я погоджуюся з{' '}
              <a href="/terms.html" target="_blank" rel="noopener noreferrer">
                умовами сервісу
              </a>
            </label>
            <p className="field-help">
              <a href="/privacy.html" target="_blank" rel="noopener noreferrer">
                Політика приватності
              </a>
            </p>
            <span id="acceptedTerms-error" className="field-error">
              {errors.acceptedTerms}
            </span>
          </div>
        )}
        {login && (
          <div className="field checkbox-field">
            <label>
              <input
                type="checkbox"
                id="rememberMe"
                name="rememberMe"
                aria-describedby="rememberHelp"
              />{' '}
              Запам’ятати мене
            </label>
            <p id="rememberHelp" className="field-help">
              Для власного пристрою. Вхід збережеться після закриття браузера.
            </p>
          </div>
        )}
        <button
          className="button primary full"
          type="submit"
          disabled={!metadata || blocked || busy || !!cooldown}
        >
          {actions[page]}
        </button>
      </form>
      {reset && !done && (
        <p className={invalid || invalidToken ? 'notice warning' : 'auth-footnote'}>
          Проблема з посиланням? <a href="/forgot-password.html">Запитати нове посилання</a>
        </p>
      )}
    </>
  );
}
// Політика пароля перевіряється на придатність до побудови клієнтських підказок.
function validPolicy(policy: PasswordPolicy) {
  return (
    policy &&
    Number.isInteger(policy.minimumLength) &&
    policy.minimumLength >= 1 &&
    Number.isInteger(policy.maximumLength) &&
    policy.maximumLength >= policy.minimumLength &&
    Number.isInteger(policy.requiredUniqueCharacters) &&
    [
      policy.requireUppercase,
      policy.requireLowercase,
      policy.requireDigit,
      policy.requireNonAlphanumeric,
    ].every((x) => typeof x === 'boolean')
  );
}
