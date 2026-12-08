import { ChangePassword } from './ChangePassword';
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import {
  account,
  loadAccount,
  setFavorite,
  favoriteHeading,
  logout,
  clearAccount,
  completeIdentityChange,
  announceSettings,
  type Profile as ProfileData,
} from './session';
import { ApiError, request, errorMessage } from './api';
import {
  beginServiceOperation,
  serviceFailure,
  clearsServiceFailure,
  type ServiceFailure,
  type ServiceRecovery,
} from './serviceFeedback';
import { locationName, locationDescription } from './weather/model';
import { Search, type Candidate, type SearchHandle } from './Search';
import type { Place, Unit } from './weather/types';
import {
  normalizedName,
  validName,
  nameChanged,
  settingsChanged,
  mergeSavedProfile,
} from './profileDraft';

type Section = 'name' | 'settings';
type Notice = { text: string; kind: string };
const emptyNotice: Notice = { text: '', kind: 'info' };

function ProfileMessage({
  id,
  notice,
  children,
}: {
  id: string;
  notice: Notice;
  children?: ReactNode;
}) {
  return (
    <div
      id={id}
      className={'notice ' + notice.kind}
      role={notice.kind === 'error' ? 'alert' : 'status'}
      aria-live={notice.kind === 'error' ? 'assertive' : 'polite'}
      hidden={!notice.text && !children}
    >
      {notice.text}
      {children}
    </div>
  );
}

// Профіль відокремлює збережений стан, чернетку та повідомлення незалежних операцій.
export function Profile() {
  const backgroundFailure = useRef<ServiceFailure | undefined>(undefined);
  const recoveredScopes = useRef<Record<string, number>>({});
  const [loading, setLoading] = useState(true),
    [, refresh] = useState(0),
    [msg, message] = useState(''),
    [kind, setKind] = useState('info'),
    [conflict, setConflict] = useState(false);
  const [conflictSection, setConflictSection] = useState<Section | null>(null);
  const [notes, setNotes] = useState<Record<Section, Notice>>({
    name: emptyNotice,
    settings: emptyNotice,
  });
  const [draft, setDraft] = useState<ProfileData | null>(null),
    [baseline, setBaseline] = useState<ProfileData | null>(null),
    [nameError, setNameError] = useState(''),
    [busy, setBusy] = useState('');
  const draftRef = useRef(draft),
    baselineRef = useRef(baseline),
    sending = useRef(false),
    search = useRef<SearchHandle>(null),
    settingsRevision = useRef(0);
  const [copyMessage, setCopyMessage] = useState('');
  useEffect(() => {
    const timers = (['name', 'settings'] as const).map((section) => {
      const note = notes[section];
      if (!note.text || note.kind !== 'success') return undefined;
      return window.setTimeout(() => {
        setNotes((current) =>
          current[section] === note ? { ...current, [section]: emptyNotice } : current,
        );
      }, 5000);
    });
    return () => timers.forEach((timer) => window.clearTimeout(timer));
  }, [notes]);
  useEffect(() => {
    if (copyMessage !== 'Скопійовано') return;
    const timer = window.setTimeout(() => setCopyMessage(''), 5000);
    return () => window.clearTimeout(timer);
  }, [copyMessage]);
  function updateDraft(value: ProfileData | null) {
    draftRef.current = value;
    setDraft(value);
  }
  function updateBaseline(value: ProfileData | null) {
    baselineRef.current = value;
    setBaseline(value);
  }
  function edit(value: Partial<ProfileData>) {
    if (!draftRef.current) return;
    updateDraft({ ...draftRef.current, ...value });
    setNameError('');
    feedback('', 'info', 'displayName' in value ? 'name' : 'settings');
  }
  const dialog = useRef<HTMLDialogElement>(null),
    [deleting, setDeleting] = useState(false),
    [password, secret] = useState(''),
    [confirmed, confirm] = useState(false),
    [shown, show] = useState(false),
    [deleteError, deleteMessage] = useState('');
  const resolving = useRef<AbortController | null>(null),
    owner = account.user?.userId,
    privateReady = !!draft && owner === draft.userId && !account.pendingLogout;
  function feedback(text: string, style = 'info', section?: Section) {
    if (section) setNotes((current) => ({ ...current, [section]: { text, kind: style } }));
    else {
      backgroundFailure.current = undefined;
      message(text);
      setKind(style);
    }
  }
  function resetDelete() {
    secret('');
    confirm(false);
    show(false);
    deleteMessage('');
  }
  async function removeFavorite(id: string) {
    const sequence = beginServiceOperation();
    try {
      if (
        (await setFavorite(id, false)) &&
        clearsServiceFailure(backgroundFailure.current, { scope: 'favorite-write', sequence })
      )
        feedback('');
    } catch (e) {
      const failure = serviceFailure('favorite-write', sequence, e);
      if (backgroundFailure.current && backgroundFailure.current.sequence > sequence) return;
      feedback(failure.text, 'error');
      backgroundFailure.current = failure;
    }
  }
  useEffect(() => {
    let mounted = true;
    const changed = (evt: Event) => {
      refresh((x) => x + 1);
      if (!account.user || account.pendingLogout) {
        resolving.current?.abort();
        updateDraft(null);
        updateBaseline(null);
        setCopyMessage('');
        dialog.current?.close();
        resetDelete();
        setConflict(false);
        setNameError('');
        setNotes({ name: emptyNotice, settings: emptyNotice });
        setConflictSection(null);
      } else {
        // Фонове оновлення не перезаписує незбережену чернетку поточного користувача.
        const previous = draftRef.current,
          saved = baselineRef.current;
        if (
          !previous ||
          previous.userId !== account.profile?.userId ||
          (saved && !nameChanged(previous, saved) && !settingsChanged(previous, saved))
        )
          updateDraft(account.profile);
        updateBaseline(account.profile);
      }
      if ((evt as CustomEvent).detail) feedback((evt as CustomEvent).detail, 'warning');
    };
    const failed = (evt: Event) => {
      const failure = (evt as CustomEvent<ServiceFailure>).detail;
      if (failure.sequence <= (recoveredScopes.current[failure.scope] ?? 0)) return;
      if (backgroundFailure.current && backgroundFailure.current.sequence > failure.sequence)
        return;
      feedback(failure.text, 'warning');
      backgroundFailure.current = failure;
    };
    const available = (evt: Event) => {
      const recovery = (evt as CustomEvent<ServiceRecovery>).detail;
      recoveredScopes.current[recovery.scope] = Math.max(
        recoveredScopes.current[recovery.scope] ?? 0,
        recovery.sequence,
      );
      if (clearsServiceFailure(backgroundFailure.current, recovery)) feedback('');
    };
    window.addEventListener('accountchanged', changed);
    window.addEventListener('favoritesunavailable', failed);
    window.addEventListener('favoritesavailable', available);
    void Promise.resolve().then(async () => {
      if (!mounted) return;
      await loadAccount();
      if (mounted) {
        setLoading(false);
        updateDraft(account.profile);
        updateBaseline(account.profile);
        if (!account.user && !account.pendingLogout)
          feedback('Щоб відкрити профіль, увійдіть до акаунта.');
      }
    });
    return () => {
      mounted = false;
      resolving.current?.abort();
      window.removeEventListener('accountchanged', changed);
      window.removeEventListener('favoritesunavailable', failed);
      window.removeEventListener('favoritesavailable', available);
    };
  }, []);
  function fail(e: unknown, section?: Section) {
    const stale = (e as { status: number }).status === 409;
    setConflict(stale);
    setConflictSection(stale ? (section ?? null) : null);
    feedback(
      stale
        ? 'Дані вже змінено в іншій сесії. Отримайте актуальний профіль і повторіть зміну. Ваш запит не перезаписав новішу версію.'
        : errorMessage(e),
      'error',
      section,
    );
  }
  async function choose(v: Candidate) {
    resolving.current?.abort();
    const controller = new AbortController();
    resolving.current = controller;
    try {
      const place = await request<Place>('/api/locations/resolve', {
        method: 'POST',
        signal: controller.signal,
        body: { provider: v.provider, externalId: v.externalId },
      });
      if (!controller.signal.aborted && account.user?.userId === owner) {
        ++settingsRevision.current;
        edit({ defaultLocation: place });
        if (place.locationId === baselineRef.current?.defaultLocation?.locationId) {
          feedback('Це місто вже вибрано за замовчуванням.', 'info', 'settings');
        } else
          feedback(
            'Місто вибрано. Натисніть «Зберегти налаштування», щоб застосувати його.',
            'info',
            'settings',
          );
        return true;
      }
      return false;
    } catch (e) {
      if (!controller.signal.aborted) fail(e, 'settings');
      return false;
    }
  }
  // Збереження секції профілю враховує версію даних і зміни, зроблені під час запиту.
  async function save(which: 'name' | 'settings') {
    const sent = draftRef.current,
      saved = baselineRef.current;
    if (!privateReady || sending.current || !owner || !sent || !saved) return;
    // Незмінена форма не надсилає запит на оновлення профілю.
    if (!(which === 'name' ? nameChanged(sent, saved) : settingsChanged(sent, saved))) return;
    if (which === 'name' && !validName(sent.displayName)) {
      setNameError('Ім’я має містити від 1 до 80 символів.');
      document.getElementById('displayName')?.focus();
      return;
    }
    sending.current = true;
    const revision = settingsRevision.current;
    setBusy(which);
    setNameError('');
    feedback('', 'info', which);
    try {
      const changed = await request<ProfileData>(
        which === 'name' ? '/api/profile' : '/api/profile/settings',
        {
          method: 'PUT',
          access: 'private',
          body:
            which === 'name'
              ? { displayName: normalizedName(sent.displayName), version: sent.version }
              : {
                  temperatureUnit: sent.temperatureUnit,
                  defaultLocationId: sent.defaultLocation?.locationId ?? null,
                  version: sent.version,
                },
        },
      );
      if (account.user?.userId !== owner || changed.userId !== owner) return;
      if (
        account.profile?.version !== sent.version &&
        account.profile?.version !== changed.version
      ) {
        setConflict(true);
        setConflictSection(which);
        feedback(
          'Профіль змінився в іншій вкладці. Отримайте актуальні дані перед наступним збереженням.',
          'warning',
          which,
        );
        return;
      }
      account.profile = changed;
      account.user.displayName = changed.displayName;
      account.user.temperatureUnit = changed.temperatureUnit;
      announceSettings();
      // Відповідь збереження поєднується з чернеткою без втрати новіших локальних змін.
      const latest = draftRef.current;
      updateBaseline(changed);
      updateDraft(latest ? mergeSavedProfile(latest, sent, changed, which) : changed);
      setConflict(false);
      setConflictSection(null);
      feedback(
        (
          which === 'name'
            ? latest?.displayName === sent.displayName
            : revision === settingsRevision.current
        )
          ? which === 'name'
            ? 'Ім’я збережено.'
            : 'Налаштування збережено.'
          : '',
        'success',
        which,
      );
    } catch (e) {
      if (account.user?.userId === owner) {
        fail(e, which);
      }
    } finally {
      setBusy('');
      sending.current = false;
    }
  }
  // Видалення потребує явного підтвердження й поточного пароля користувача.
  async function removeAccount(e: FormEvent) {
    e.preventDefault();
    if (!confirmed || !password || deleting) {
      deleteMessage('Заповніть пароль і підтвердьте видалення.');
      return;
    }
    setDeleting(true);
    try {
      await request('/api/profile', {
        method: 'DELETE',
        access: 'private',
        body: { currentPassword: password, confirmed },
      });
      clearAccount();
      completeIdentityChange();
      location.assign('/');
    } catch (err) {
      deleteMessage(
        err instanceof ApiError && err.code === 'invalid_credentials'
          ? 'Неправильний поточний пароль.'
          : errorMessage(err),
      );
      secret('');
      show(false);
    } finally {
      setDeleting(false);
    }
  }
  const reloadButton = (
    <button
      id="reloadProfile"
      className="button secondary"
      hidden={!conflict}
      onClick={async () => {
        const section = conflictSection ?? undefined;
        await loadAccount();
        updateDraft(account.profile);
        updateBaseline(account.profile);
        setConflict(false);
        setConflictSection(null);
        setNotes({ name: emptyNotice, settings: emptyNotice });
        feedback(
          account.user
            ? 'Актуальні дані завантажено. Внесіть зміну ще раз.'
            : 'Профіль недоступний.',
          'info',
          account.user ? section : undefined,
        );
      }}
    >
      Отримати актуальні дані
    </button>
  );
  return (
    <>
      <div className="page-intro">
        <div>
          <h1>Мій профіль</h1>
          <p className="muted">Ваші міста, звичні одиниці та особисті налаштування.</p>
        </div>
        <button
          id="logout"
          type="button"
          className="button secondary"
          data-no-activity=""
          hidden={!privateReady}
          onClick={async () => {
            if (await logout()) location.assign('/');
          }}
        >
          Вийти з акаунта
        </button>
      </div>
      <div
        id="profileMessage"
        className={'notice ' + kind}
        role="status"
        aria-live="polite"
        hidden={!msg}
      >
        {msg}
        {!loading && !owner && !account.pendingLogout && (
          <>
            <br />
            <a className="button primary" href="/login.html?returnUrl=%2Fprofile.html">
              Увійти
            </a>
          </>
        )}
      </div>
      {!conflictSection && reloadButton}
      <div id="profileLoading" className="notice" role="status" hidden={!loading}>
        Завантажуємо профіль…
      </div>
      <div id="privateContent" className="profile-grid" hidden={!privateReady}>
        {privateReady && draft && (
          <>
            <div className="profile-main">
              <section className="card form-card">
                <h2>Особисті дані</h2>
                <ProfileMessage id="nameMessage" notice={notes.name}>
                  {conflictSection === 'name' && reloadButton}
                </ProfileMessage>
                <p className="muted small">
                  Ім’я можна змінити. Електронна пошта залишається незмінною.
                </p>
                <form
                  id="nameForm"
                  noValidate
                  onSubmit={(e) => {
                    e.preventDefault();
                    void save('name');
                  }}
                >
                  <div className="field">
                    <label htmlFor="displayName">Ваше ім’я</label>
                    <div className="input-wrap">
                      <input
                        id="displayName"
                        name="displayName"
                        type="text"
                        autoComplete="nickname"
                        required
                        maxLength={80}
                        aria-describedby="displayName-error"
                        aria-invalid={!!nameError || undefined}
                        value={draft.displayName}
                        onChange={(e) => edit({ displayName: e.target.value })}
                      />
                    </div>
                    <span className="field-error" id="displayName-error" role="alert">
                      {nameError}
                    </span>
                  </div>
                  <div className="field">
                    <span id="profileEmailLabel">Електронна пошта</span>
                    <div className="profile-email" role="group" aria-labelledby="profileEmailLabel">
                      <span id="profileEmail">{draft.email}</span>
                      <button
                        type="button"
                        className="text-button"
                        onClick={async () => {
                          setCopyMessage('');
                          try {
                            if (!navigator.clipboard?.writeText) throw new Error();
                            await navigator.clipboard.writeText(draft.email);
                            if (account.user?.userId === owner) setCopyMessage('Скопійовано');
                          } catch {
                            if (account.user?.userId === owner)
                              setCopyMessage(
                                'Не вдалося скопіювати. Виділіть адресу та скопіюйте вручну.',
                              );
                          }
                        }}
                      >
                        {copyMessage === 'Скопійовано' ? 'Скопійовано' : 'Копіювати'}
                      </button>
                    </div>
                    <p className="field-help" role="status">
                      {copyMessage}
                    </p>
                  </div>
                  <button
                    type="submit"
                    disabled={
                      !!busy ||
                      !baseline ||
                      !nameChanged(draft, baseline) ||
                      !validName(draft.displayName)
                    }
                    className="button primary"
                  >
                    Зберегти ім’я
                  </button>
                </form>
              </section>
              <section className="card form-card">
                <h2>Налаштування прогнозу</h2>
                <ProfileMessage id="settingsMessage" notice={notes.settings}>
                  {conflictSection === 'settings' && reloadButton}
                </ProfileMessage>
                <form
                  id="settingsForm"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void save('settings');
                  }}
                >
                  <div className="field">
                    <label htmlFor="temperatureUnit">Температурні одиниці</label>
                    <select
                      id="temperatureUnit"
                      value={draft.temperatureUnit}
                      onChange={(e) => {
                        ++settingsRevision.current;
                        edit({ temperatureUnit: e.target.value as Unit });
                      }}
                    >
                      <option value="C">Цельсій · °C</option>
                      <option value="F">Фаренгейт · °F</option>
                    </select>
                  </div>
                  <div className="field">
                    <span className="field-label">Місто за замовчуванням</span>
                    <p id="currentDefault" className="default-city">
                      {draft.defaultLocation
                        ? [
                            locationName(draft.defaultLocation),
                            locationDescription(draft.defaultLocation),
                          ]
                            .filter(Boolean)
                            .join(' · ')
                        : 'Місто не вибрано'}
                    </p>
                    <p className="field-help">
                      Відкривається на головній після входу. Не обов’язково додавати його до
                      обраного.
                    </p>
                    <div id="defaultSearch" className="search-widget">
                      <Search
                        label="Пошук міста за замовчуванням"
                        selected={choose}
                        ref={search}
                        onQueryChange={() => {
                          ++settingsRevision.current;
                          resolving.current?.abort();
                          feedback('', 'info', 'settings');
                        }}
                      />
                    </div>
                  </div>
                  <div className="form-actions">
                    <button
                      className="button primary"
                      type="submit"
                      disabled={!!busy || !baseline || !settingsChanged(draft, baseline)}
                    >
                      Зберегти налаштування
                    </button>
                    <button
                      id="clearDefault"
                      type="button"
                      className="text-button"
                      disabled={!!busy || !draft.defaultLocation}
                      onClick={() => {
                        resolving.current?.abort();
                        search.current?.clear();
                        ++settingsRevision.current;
                        edit({ defaultLocation: null });
                      }}
                    >
                      Очистити місто
                    </button>
                  </div>
                </form>
              </section>
              <ChangePassword />
              <section className="card form-card danger-zone">
                <h2>Видалення акаунта</h2>
                <p className="muted small">
                  Ваш профіль, налаштування й обрані міста буде видалено. Цю дію не можна скасувати.
                </p>
                <button
                  id="openDelete"
                  data-no-activity=""
                  className="button danger"
                  onClick={() => {
                    resetDelete();
                    dialog.current?.showModal();
                    document.getElementById('currentPassword')?.focus();
                  }}
                >
                  Видалити акаунт
                </button>
              </section>
            </div>
            <aside className="card form-card profile-favorites">
              <h2 id="profileFavoritesHeading" aria-live="polite">
                {favoriteHeading()}
              </h2>
              <p className="muted small">
                Відкрийте прогноз одним натисканням. Нові міста додаються з погодної картки.
              </p>
              <p
                id="profileFavoriteLimit"
                className="favorite-limit-note"
                hidden={account.favorites.length < account.favoriteLimit}
              >
                Можна зберегти до 5 обраних міст. Видаліть одне з них, щоб додати нове.
              </p>
              <div id="profileFavorites">
                {account.favorites.length ? (
                  account.favorites.map((p) => (
                    <div className="favorite-row" key={p.locationId}>
                      <a
                        className="location-item"
                        href={'/?locationId=' + encodeURIComponent(p.locationId)}
                      >
                        <strong>{locationName(p)}</strong>
                        <span className="small muted">{locationDescription(p)}</span>
                      </a>
                      <button
                        className="icon-button"
                        aria-label={'Видалити ' + locationName(p) + ' з обраного'}
                        onClick={() => void removeFavorite(p.locationId)}
                      >
                        ×
                      </button>
                    </div>
                  ))
                ) : (
                  <p className="empty-list">Поки немає обраних міст. Додайте місто з прогнозу.</p>
                )}
              </div>
              <a className="button secondary full" href="/">
                Знайти інше місто
              </a>
            </aside>
          </>
        )}
      </div>
      <dialog
        id="deleteDialog"
        ref={dialog}
        aria-labelledby="deleteTitle"
        aria-describedby="deleteDescription"
        onCancel={(e) => {
          if (deleting) e.preventDefault();
        }}
        onClose={() => {
          resetDelete();
          document.getElementById('openDelete')?.focus();
        }}
      >
        <form id="deleteForm" noValidate onSubmit={removeAccount}>
          <h2 id="deleteTitle">Видалити акаунт назавжди?</h2>
          <p id="deleteDescription" className="muted">
            Усі ваші сесії буде відкликано. Спільні погодні дані залишаться доступними іншим
            користувачам.
          </p>
          <div id="deleteMessage" className="notice error" role="alert" hidden={!deleteError}>
            {deleteError}
          </div>
          <div className="field">
            <label htmlFor="currentPassword">Поточний пароль</label>
            <div className="password-field">
              <input
                id="currentPassword"
                name="currentPassword"
                type={shown ? 'text' : 'password'}
                autoComplete="current-password"
                required
                maxLength={128}
                value={password}
                onChange={(e) => secret(e.target.value)}
              />
              <button
                type="button"
                className="password-toggle"
                data-password="currentPassword"
                aria-pressed={shown}
                aria-label={shown ? 'Приховати пароль' : 'Показати пароль'}
                onClick={() => show(!shown)}
              >
                {shown ? 'Сховати' : 'Показати'}
              </button>
            </div>
          </div>
          <div className="field checkbox-field">
            <label>
              <input
                id="deleteConfirmed"
                name="confirmed"
                type="checkbox"
                required
                checked={confirmed}
                onChange={(e) => confirm(e.target.checked)}
              />{' '}
              Я розумію, що цю дію неможливо скасувати
            </label>
          </div>
          <div className="form-actions">
            <button
              id="cancelDelete"
              type="button"
              data-no-activity=""
              className="button secondary"
              disabled={deleting}
              onClick={() => dialog.current?.close()}
            >
              Скасувати
            </button>
            <button className="button danger" type="submit" data-no-activity="" disabled={deleting}>
              Підтвердити видалення
            </button>
          </div>
        </form>
      </dialog>
    </>
  );
}
