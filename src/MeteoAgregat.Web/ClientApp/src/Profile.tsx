import { ChangePassword } from './ChangePassword';
import { useEffect, useRef, useState, type FormEvent } from 'react';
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
import { request, errorMessage } from './api';
import { locationName, locationDescription } from './weather/model';
import { Search, type Candidate } from './Search';
import type { Place, Unit } from './weather/types';

export function Profile() {
  const [loading, setLoading] = useState(true),
    [, refresh] = useState(0),
    [msg, message] = useState(''),
    [kind, setKind] = useState('info'),
    [conflict, setConflict] = useState(false);
  const [draft, setDraft] = useState<ProfileData | null>(null),
    [nameError, setNameError] = useState(''),
    [busy, setBusy] = useState('');
  const dialog = useRef<HTMLDialogElement>(null),
    [deleting, setDeleting] = useState(false),
    [password, secret] = useState(''),
    [confirmed, confirm] = useState(false),
    [shown, show] = useState(false),
    [deleteError, deleteMessage] = useState('');
  const resolving = useRef<AbortController | null>(null),
    owner = account.user?.userId,
    privateReady = !!draft && owner === draft.userId && !account.pendingLogout;
  function feedback(text: string, style = 'info') {
    message(text);
    setKind(style);
  }
  function resetDelete() {
    secret('');
    confirm(false);
    show(false);
    deleteMessage('');
  }
  useEffect(() => {
    let mounted = true;
    const changed = (evt: Event) => {
      refresh((x) => x + 1);
      if (!account.user || account.pendingLogout) {
        resolving.current?.abort();
        setDraft(null);
        dialog.current?.close();
        resetDelete();
        setConflict(false);
        setNameError('');
      } else
        setDraft((prev) => (prev?.userId === account.profile?.userId ? prev : account.profile));
      if ((evt as CustomEvent).detail) feedback((evt as CustomEvent).detail, 'warning');
    };
    const failed = (evt: Event) => feedback((evt as CustomEvent).detail, 'warning');
    window.addEventListener('accountchanged', changed);
    window.addEventListener('favoritesunavailable', failed);
    Promise.resolve().then(async () => {
      if (!mounted) return;
      await loadAccount();
      if (mounted) {
        setLoading(false);
        setDraft(account.profile);
        if (!account.user && !account.pendingLogout)
          feedback('Щоб відкрити профіль, увійдіть до акаунта.');
      }
    });
    return () => {
      mounted = false;
      resolving.current?.abort();
      window.removeEventListener('accountchanged', changed);
      window.removeEventListener('favoritesunavailable', failed);
    };
  }, []);
  function fail(e: unknown) {
    const stale = (e as { status: number }).status === 409;
    setConflict(stale);
    feedback(
      stale
        ? 'Дані вже змінено в іншій сесії. Отримайте актуальний профіль і повторіть зміну. Ваш запит не перезаписав новішу версію.'
        : errorMessage(e),
      'error',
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
        setDraft((d) => d && { ...d, defaultLocation: place });
        feedback('Місто вибрано. Натисніть «Зберегти налаштування», щоб застосувати його.');
      }
    } catch (e) {
      if (!controller.signal.aborted) fail(e);
    }
  }
  async function save(which: 'name' | 'settings', city = draft?.defaultLocation) {
    if (!privateReady || busy || !owner || !draft) return;
    if (
      which === 'name' &&
      (!draft.displayName.trim() ||
        draft.displayName.length > 80 ||
        /[\u0000-\u001f]/.test(draft.displayName))
    ) {
      setNameError('Ім’я має містити від 1 до 80 символів.');
      document.getElementById('displayName')?.focus();
      return;
    }
    setBusy(which);
    setNameError('');
    try {
      const changed = await request<ProfileData>(
        which === 'name' ? '/api/profile' : '/api/profile/settings',
        {
          method: 'PUT',
          access: 'private',
          body:
            which === 'name'
              ? { displayName: draft.displayName.trim(), version: draft.version }
              : {
                  temperatureUnit: draft.temperatureUnit,
                  defaultLocationId: city?.locationId ?? null,
                  version: draft.version,
                },
        },
      );
      if (account.user?.userId !== owner || changed.userId !== owner) return;
      account.profile = changed;
      account.user.displayName = changed.displayName;
      account.user.temperatureUnit = changed.temperatureUnit;
      announceSettings();
      setDraft(changed);
      setConflict(false);
      feedback(which === 'name' ? 'Ім’я збережено.' : 'Налаштування збережено.', 'success');
    } catch (e) {
      if (account.user?.userId === owner) {
        if (which === 'settings') setDraft(account.profile);
        fail(e);
      }
    } finally {
      setBusy('');
    }
  }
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
      deleteMessage(errorMessage(err));
      secret('');
      show(false);
    } finally {
      setDeleting(false);
    }
  }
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
      <button
        id="reloadProfile"
        className="button secondary"
        hidden={!conflict}
        onClick={async () => {
          await loadAccount();
          setDraft(account.profile);
          setConflict(false);
          feedback(
            account.user
              ? 'Актуальні дані завантажено. Внесіть зміну ще раз.'
              : 'Профіль недоступний.',
          );
        }}
      >
        Отримати актуальні дані
      </button>
      <div id="profileLoading" className="notice" role="status" hidden={!loading}>
        Завантажуємо профіль…
      </div>
      <div id="privateContent" className="profile-grid" hidden={!privateReady}>
        {privateReady && draft && (
          <>
            <div className="profile-main">
              <section className="card form-card">
                <h2>Особисті дані</h2>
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
                        onChange={(e) => setDraft({ ...draft, displayName: e.target.value })}
                      />
                    </div>
                    <span className="field-error" id="displayName-error">
                      {nameError}
                    </span>
                  </div>
                  <div className="field">
                    <label htmlFor="profileEmail">Електронна пошта</label>
                    <input id="profileEmail" type="email" readOnly value={draft.email} />
                    <p className="field-help">Лише для читання</p>
                  </div>
                  <button type="submit" disabled={!!busy} className="button primary">
                    Зберегти ім’я
                  </button>
                </form>
              </section>
              <section className="card form-card">
                <h2>Налаштування прогнозу</h2>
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
                      onChange={(e) =>
                        setDraft({
                          ...draft,
                          temperatureUnit: e.target.value as Unit,
                        })
                      }
                    >
                      <option value="C">Цельсій · °C</option>
                      <option value="F">Фаренгейт · °F</option>
                    </select>
                  </div>
                  <div className="field">
                    <label>Місто за замовчуванням</label>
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
                      <Search label="Пошук міста за замовчуванням" selected={choose} ref={null} />
                    </div>
                  </div>
                  <div className="form-actions">
                    <button className="button primary" type="submit" disabled={!!busy}>
                      Зберегти налаштування
                    </button>
                    <button
                      id="clearDefault"
                      type="button"
                      className="text-button"
                      disabled={!!busy}
                      onClick={() => {
                        resolving.current?.abort();
                        void save('settings', null);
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
                        onClick={() => setFavorite(p.locationId, false).catch(fail)}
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
