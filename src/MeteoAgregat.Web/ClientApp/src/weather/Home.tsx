import { Button, StatusMessage, LoadingState, ErrorState } from '../components/Feedback';
import { useEffect, useRef, useState } from 'react';
import { ApiError, request, errorMessage } from '../api';
import {
  beginServiceOperation,
  serviceFailure,
  clearsServiceFailure,
  type ServiceFailure,
  type ServiceRecovery,
} from '../serviceFeedback';
import { guid, loginLink } from '../navigation';
import { account, loadAccount, setFavorite, saveUnit, favoriteHeading } from '../session';
import {
  clearHistory,
  guestUnit,
  historyLocations,
  rememberLocation,
  saveGuestUnit,
  storageFallback,
} from '../storage';
import { locationDescription, locationName, validateForecast } from '../weather/model';
import { Search, type SearchHandle, type Candidate } from '../Search';
import { WeatherCard } from './ForecastCard';
import { Icon } from './Icon';
import { expiry, type Forecast, type Place, type Unit } from './types';
import {
  LocationConfirmation,
  type LocationLabel,
  type LocationProposal,
} from './LocationConfirmation';
type State = {
  title: string;
  message: string;
  busy?: boolean;
  retry?: boolean;
  search?: boolean;
  network?: boolean;
};
type Packet = { forecast: Forecast; received: number; expires: number; accuracy?: number | null };
// Головний компонент координує вибір місця, прогноз, історію та персональні дії.
export function Home() {
  const [proposal, propose] = useState<LocationProposal | null>(null);
  const proposalRef = useRef<LocationProposal | null>(null);
  const previewRequest = useRef<AbortController | null>(null);
  const geoPending = useRef(false);
  const [packet, show] = useState<Packet | null>(null),
    [state, setState] = useState<State | null>(null);
  const [feedback, notify] = useState<{
      text: string;
      kind: string;
      transient: boolean;
      service?: ServiceFailure;
    }>({ text: '', kind: 'info', transient: false }),
    [geoBusy, setGeoBusy] = useState(false),
    [saving, save] = useState(false);
  const [, refreshView] = useState(0);
  const rerender = () => refreshView((v) => v + 1),
    notice = (text: string, kind = 'info', transient = false) => notify({ text, kind, transient });
  useEffect(() => {
    if (!feedback.text || !feedback.transient) return;
    const timer = window.setTimeout(
      () =>
        notify((current) =>
          current === feedback ? { text: '', kind: 'info', transient: false } : current,
        ),
      5000,
    );
    return () => window.clearTimeout(timer);
  }, [feedback]);
  const [storageWarning, setStorageWarning] = useState(storageFallback()),
    [isOffline, setOffline] = useState(!navigator.onLine);
  const search = useRef<SearchHandle>(null),
    operation = useRef<AbortController | null>(null),
    geoId = useRef(0),
    manual = useRef(false),
    last = useRef<Place | null>(null);
  const recovered = useRef(0),
    recoveredScopes = useRef<Record<string, number>>({});
  // Послідовність операцій не дозволяє пізній помилці відновити вже очищене повідомлення.
  function showFailure(failure: ServiceFailure) {
    if (
      failure.sequence <= (recoveredScopes.current[failure.scope] ?? 0) ||
      (failure.network && failure.sequence <= recovered.current)
    )
      return;
    notify((current) =>
      current.service && current.service.sequence > failure.sequence
        ? current
        : { text: failure.text, kind: 'warning', transient: false, service: failure },
    );
  }
  // Пов’язана помилка очищується після підтвердженого успіху відповідної операції.
  function recover(recovery: ServiceRecovery, server = false) {
    recoveredScopes.current[recovery.scope] = Math.max(
      recoveredScopes.current[recovery.scope] ?? 0,
      recovery.sequence,
    );
    if (server) recovered.current = Math.max(recovered.current, recovery.sequence);
    notify((current) =>
      clearsServiceFailure(current.service, recovery, server)
        ? { text: '', kind: 'info', transient: false }
        : current,
    );
  }
  const unit = account.profile?.temperatureUnit || guestUnit(),
    items = historyLocations(),
    f = packet?.forecast;
  const saved = !!f && account.favorites.some((p) => p.locationId === f.location.locationId),
    full = !!account.user && account.favorites.length >= account.favoriteLimit;
  function geo(busy: boolean) {
    geoPending.current = busy;
    setGeoBusy(busy);
  }
  // Новий ручний вибір скасовує попередній прогноз і очікування геолокації.
  function start() {
    notify((current) => (current.service ? current : { text: '', kind: 'info', transient: false }));
    previewRequest.current?.abort();
    proposalRef.current = null;
    propose(null);
    manual.current = true;
    ++geoId.current;
    geo(false);
    operation.current?.abort();
    const c = new AbortController();
    operation.current = c;
    show(null);
    return c;
  }
  // Отриманий пакет перевіряється перед оновленням прогнозу, історії та повідомлень.
  async function fetchLocation(place: Place, c: AbortController, accuracy?: number | null) {
    const sequence = beginServiceOperation();
    last.current = place;
    setState({
      title: 'Збираємо прогноз…',
      message: 'Порівнюємо доступні погодні джерела. Це може тривати кілька секунд.',
      busy: true,
    });
    try {
      const forecast = validateForecast(
        await request('/api/forecasts?locationId=' + encodeURIComponent(place.locationId), {
          signal: c.signal,
        }),
      );
      if (c.signal.aborted) return;
      const received = performance.now(),
        expires = expiry(forecast);
      if (!(expires > Date.parse(forecast.servedAtUtc)))
        throw Error('Строк актуальності прогнозу вже завершився. Оновіть прогноз.');
      // Історія та адреса оновлюються лише після отримання придатного прогнозу.
      rememberLocation(forecast.location);
      const url = new URL(location.href);
      url.searchParams.set('locationId', place.locationId);
      history.replaceState(null, '', '/' + url.search);
      setState(null);
      show({ forecast, received, expires, accuracy });
      recover({ scope: 'forecast', sequence }, true);
    } catch (e) {
      if (!c.signal.aborted)
        setState(
          e instanceof ApiError && e.status === 404
            ? {
                title: 'Місто більше недоступне',
                message: 'Виберіть інше місто в пошуку.',
                search: true,
              }
            : {
                title: 'Прогноз тимчасово недоступний',
                message: errorMessage(e),
                retry: true,
                network: serviceFailure('forecast', sequence, e).network,
              },
        );
    }
  }
  function open(place: Place) {
    if (guid(place?.locationId)) {
      search.current?.clear();
      if (geoBusy) notice('');
      void fetchLocation(place, start());
    }
  }
  // Вибрана підказка або координати підтверджуються сервером до запиту прогнозу.
  async function resolve(
    body: { lat: number; lon: number } | Pick<Candidate, 'provider' | 'externalId'>,
    accuracy?: number | null,
  ) {
    const queryRevision = search.current?.revision();
    if (geoBusy) notice('');
    const c = start();
    setState({
      title: 'Відкриваємо локацію…',
      message: 'lat' in body ? 'Підтверджуємо координати пристрою.' : 'Перевіряємо вибране місто.',
      busy: true,
    });
    try {
      const place = await request<Place>('/api/locations/resolve', {
        method: 'POST',
        body,
        signal: c.signal,
      });
      if (c.signal.aborted) return false;
      if (!guid(place?.locationId))
        throw new Error('Сервер повернув некоректний ідентифікатор локації.');
      search.current?.clear(queryRevision);
      await fetchLocation(place, c, accuracy);
      return true;
    } catch (e) {
      if (!c.signal.aborted)
        setState({ title: 'Не вдалося відкрити локацію', message: errorMessage(e) });
      return false;
    }
  }
  // Геолокація пристрою запускає попередній перегляд, який потребує окремої згоди.
  function locate() {
    if (geoPending.current || proposalRef.current) return;
    if (!isSecureContext || !navigator.geolocation) {
      notice(
        'Геолокація недоступна. Відкрийте сайт через HTTPS або скористайтеся пошуком.',
        'warning',
      );
      return;
    }
    manual.current = true;
    // Номер операції не дозволяє пізній геолокації замінити ручний вибір.
    const id = ++geoId.current;
    previewRequest.current?.abort();
    const preview = new AbortController();
    previewRequest.current = preview;
    geo(true);
    notice('Визначаємо координати пристрою…');
    navigator.geolocation.getCurrentPosition(
      async (position) => {
        if (id !== geoId.current) return;
        const {
          latitude: lat,
          longitude: lon,
          accuracy,
        } = position?.coords ?? {
          latitude: Number.NaN,
          longitude: Number.NaN,
          accuracy: Number.NaN,
        };
        if (
          !Number.isFinite(lat) ||
          !Number.isFinite(lon) ||
          Math.abs(lat) > 90 ||
          Math.abs(lon) > 180
        ) {
          geo(false);
          notice('Не вдалося отримати коректні координати. Скористайтеся пошуком.', 'warning');
          return;
        }
        notice('Визначаємо приблизну назву місця…');
        let label: LocationLabel | null = null;
        let warning =
          'Назви може не бути в довіднику. Можна використати координати або вибрати місто вручну.';
        try {
          // Попередній підпис координат отримується до підтвердження та збереження локації.
          label = await request<LocationLabel | null>('/api/locations/preview', {
            method: 'POST',
            body: { lat, lon },
            signal: preview.signal,
          });
        } catch (error) {
          if (preview.signal.aborted || id !== geoId.current) return;
          warning = errorMessage(error);
        }
        if (preview.signal.aborted || id !== geoId.current) return;
        const next = {
          lat,
          lon,
          accuracy: Number.isFinite(accuracy) && accuracy >= 0 ? accuracy : null,
          label,
          warning,
        };
        proposalRef.current = next;
        propose(next);
        geo(false);
        notice('');
      },
      (e) => {
        if (id !== geoId.current) return;
        geo(false);
        notice(
          e.code === 1
            ? 'Доступ до локації відхилено. Скористайтеся пошуком міста.'
            : e.code === 3
              ? 'Час визначення локації вичерпано. Повторіть спробу або скористайтеся пошуком.'
              : 'Координати недоступні. Повторіть спробу або скористайтеся пошуком.',
          'warning',
        );
        search.current?.focus();
      },
      { timeout: 10000, maximumAge: 0, enableHighAccuracy: true },
    );
  }
  function cancelLocation() {
    ++geoId.current;
    previewRequest.current?.abort();
    proposalRef.current = null;
    propose(null);
    geo(false);
    notice('');
    requestAnimationFrame(() => search.current?.focus());
  }
  function confirmLocation() {
    const accepted = proposalRef.current;
    if (!accepted) return;
    proposalRef.current = null;
    propose(null);
    // Після згоди передаються вихідні координати пристрою, а не центр населеного пункту.
    void resolve({ lat: accepted.lat, lon: accepted.lon }, accepted.accuracy);
  }
  useEffect(() => {
    let mounted = true;
    const changed = (e: Event) => {
      rerender();
      if ((e as CustomEvent).detail) notice((e as CustomEvent).detail, 'warning');
    };
    const failed = (e: Event) => {
      const failure = (e as CustomEvent<ServiceFailure>).detail;
      showFailure(failure);
    };
    const available = (e: Event) => recover((e as CustomEvent<ServiceRecovery>).detail);
    const storage = () => setStorageWarning(true);
    const offline = () => setOffline(true);
    const online = () => setOffline(false);
    window.addEventListener('accountchanged', changed);
    window.addEventListener('favoritesunavailable', failed);
    window.addEventListener('favoritesavailable', available);
    window.addEventListener('storageunavailable', storage);
    window.addEventListener('offline', offline);
    window.addEventListener('online', online);
    if (storageFallback()) storage();
    void Promise.resolve().then(async () => {
      if (!mounted) return;
      await loadAccount();
      if (!mounted || manual.current) return;
      const id = new URLSearchParams(location.search).get('locationId');
      if (id !== null && !guid(id)) {
        setState({
          title: 'Некоректне посилання на місто',
          message: 'Виберіть місто в пошуку.',
          search: true,
        });
        return;
      }
      // Початкова локація вибирається з URL, налаштувань профілю або локальної історії.
      const initial = guid(id)
        ? { locationId: id }
        : (account.profile?.defaultLocation ?? historyLocations()[0]);
      if (initial) open(initial);
    });
    return () => {
      mounted = false;
      operation.current?.abort();
      previewRequest.current?.abort();
      proposalRef.current = null;
      ++geoId.current;
      window.removeEventListener('accountchanged', changed);
      window.removeEventListener('favoritesunavailable', failed);
      window.removeEventListener('favoritesavailable', available);
      window.removeEventListener('storageunavailable', storage);
      window.removeEventListener('offline', offline);
      window.removeEventListener('online', online);
    };
  }, []);
  async function favorite() {
    if (!f || saving) return;
    if (!account.user) {
      location.assign(loginLink());
      return;
    }
    save(true);
    notice('');
    const current = operation.current;
    try {
      if (await setFavorite(f.location.locationId, !saved, f.location))
        if (current === operation.current)
          notice(saved ? 'Місто видалено з обраного.' : 'Місто додано в обране.', 'info', true);
    } catch (e) {
      if (current === operation.current) notice(errorMessage(e), 'error');
    } finally {
      save(false);
    }
  }
  async function changeUnit(next: Unit) {
    if (next === unit) return;
    const sequence = beginServiceOperation();
    try {
      if (account.user) await saveUnit(next);
      else {
        saveGuestUnit(next);
        rerender();
      }
      recover({ scope: 'unit-write', sequence });
    } catch (e) {
      const failure = serviceFailure('unit-write', sequence, e);
      if ((e as { status: number }).status === 409)
        failure.text =
          'Налаштування змінено в іншій сесії. Відкрийте профіль і завантажте актуальні дані.';
      showFailure(failure);
    }
  }
  async function removeFavorite(id: string) {
    const sequence = beginServiceOperation();
    try {
      if (await setFavorite(id, false)) recover({ scope: 'favorite-write', sequence });
    } catch (e) {
      showFailure(serviceFailure('favorite-write', sequence, e));
    }
  }
  const placeButton = (p: Place) => (
    <button key={p.locationId} type="button" className="location-item" onClick={() => open(p)}>
      <strong>{locationName(p)}</strong>
      <span className="muted small">{locationDescription(p)}</span>
    </button>
  );
  return (
    <>
      <StatusMessage id="storageNotice" kind="warning" hidden={!storageWarning}>
        Сховище браузера недоступне. Історія й гостьові одиниці працюватимуть у пам’яті цієї
        сторінки.
      </StatusMessage>
      <StatusMessage
        id="offlineNotice"
        kind="warning"
        hidden={!isOffline || (!packet && !!state?.network)}
      >
        Ви не в мережі. Новий прогноз зараз недоступний.
      </StatusMessage>
      <StatusMessage
        id="notice"
        kind={feedback.kind}
        hidden={!feedback.text || (!packet && !!state?.network && !!feedback.service?.network)}
      >
        {feedback.text}
      </StatusMessage>
      <section className="search-panel" aria-label="Вибір локації">
        <div className="search-widget" id="citySearch">
          <Search
            label="Пошук населеного пункту"
            ref={search}
            onQueryChange={() => {
              notice('');
              manual.current = true;
              ++geoId.current;
              previewRequest.current?.abort();
              proposalRef.current = null;
              propose(null);
              geo(false);
            }}
            selected={(v) => resolve({ provider: v.provider, externalId: v.externalId })}
          />
        </div>
        <button
          id="geolocate"
          type="button"
          className="button secondary"
          onClick={locate}
          disabled={geoBusy}
        >
          <span aria-hidden="true">⌖</span> Моя локація
        </button>
        {geoBusy && (
          <Button className="button secondary" onClick={cancelLocation}>
            Скасувати визначення
          </Button>
        )}
      </section>
      {proposal && (
        <LocationConfirmation
          proposal={proposal}
          cancel={cancelLocation}
          confirm={confirmLocation}
        />
      )}
      <div className="weather-layout">
        <div className="forecast-column">
          <section
            id="weatherState"
            className="empty-card card"
            aria-live="polite"
            aria-busy={!!state?.busy}
            hidden={!!packet}
          >
            {state ? (
              <>
                {state.busy ? (
                  <LoadingState title={state.title} description={state.message} />
                ) : (
                  <ErrorState title={state.title} description={state.message} />
                )}
                {state.search && (
                  <Button onClick={() => search.current?.focus()}>Знайти місто</Button>
                )}
                {state.retry && (
                  <button
                    className="button primary"
                    onClick={() => last.current && open(last.current)}
                  >
                    Повторити запит
                  </button>
                )}
              </>
            ) : (
              <>
                <div className="empty-art" id="emptyIcon">
                  <Icon condition="PartlyCloudy" isDay />
                </div>

                <h2>Знайдіть своє місто</h2>
                <p className="muted">
                  Оберіть локацію в пошуку або дозвольте визначити координати.
                </p>
              </>
            )}
          </section>
          <section id="forecast" aria-label="П’ятиденний прогноз" hidden={!packet}>
            {packet && (
              <>
                <WeatherCard
                  key={packet.received}
                  {...packet}
                  unit={unit}
                  changeUnit={changeUnit}
                  saved={saved}
                  limit={!saved && full}
                  favorite={favorite}
                  favoriteBusy={saving}
                  refresh={() => last.current && open(last.current)}
                  expire={(message) => {
                    show(null);
                    setState({
                      title: 'Прогноз потребує оновлення',
                      message,
                      retry: true,
                    });
                  }}
                />
              </>
            )}
          </section>
        </div>
        <aside className="sidebar">
          <section className="card sidebar-card">
            <div className="section-heading">
              <h2>Нещодавно</h2>
              <button
                id="clearHistory"
                className="text-button small"
                disabled={!items.length}
                onClick={() => {
                  clearHistory();
                  notice('Історію очищено.', 'info', true);
                }}
              >
                Очистити
              </button>
            </div>
            <p className="muted small">Останні 5 відкритих локацій</p>
            <div id="history">
              {items.length ? (
                items.map(placeButton)
              ) : (
                <p className="empty-list">Ваша історія почнеться з першого прогнозу.</p>
              )}
            </div>
          </section>
          <section className="card sidebar-card" id="favoritesPanel">
            <div className="section-heading">
              <h2 id="favoritesHeading" aria-live="polite">
                {favoriteHeading()}
              </h2>
              <span aria-hidden="true">☆</span>
            </div>
            <p id="favoriteLimitNote" className="favorite-limit-note" hidden={!full}>
              Можна зберегти до 5 обраних міст. Видаліть одне з них, щоб додати нове.
            </p>
            <div id="favorites">
              {!account.user ? (
                <>
                  <p className="muted small">
                    {account.pendingLogout
                      ? 'Вихід ще не завершено. Приватні дані приховано.'
                      : 'Увійдіть, щоб зберігати важливі для вас міста на різних пристроях.'}
                  </p>
                  <a href={loginLink()} className="button secondary full">
                    Увійти до акаунта
                  </a>
                </>
              ) : account.favorites.length ? (
                account.favorites.map((p) => (
                  <div className="favorite-row" key={p.locationId}>
                    {placeButton(p)}
                    <button
                      className="icon-button small"
                      aria-label={'Видалити ' + locationName(p) + ' з обраного'}
                      onClick={() => void removeFavorite(p.locationId)}
                    >
                      ×
                    </button>
                  </div>
                ))
              ) : (
                <p className="empty-list">Додайте місто з погодної картки.</p>
              )}
            </div>
          </section>
        </aside>
        {packet && <Credits />}
      </div>
    </>
  );
}
// Атрибуція описує джерела й умови використання незалежно від повноти конкретного пакета.
function Credits() {
  const link = (name: string, href: string) => (
    <a href={href} target="_blank" rel="noopener noreferrer">
      {name}
    </a>
  );
  return (
    <div id="sources" className="attribution" aria-label="Джерела погодних даних">
      <div id="sourceContent">
        Використовувані сервіси: {link('Open-Meteo', 'https://open-meteo.com/')} ·{' '}
        {link('MET Norway', 'https://www.met.no/')} ·{' '}
        {link('Powered by WeatherAPI.com', 'https://www.weatherapi.com/')}
        <span className="openweather-credit">
          {' '}
          {link('Weather data provided by OpenWeather', 'https://openweathermap.org/')}{' '}
          <a href="https://openweathermap.org/">
            <img src="/assets/openweather-logo.png" width="60" height="34" alt="OpenWeather" />
          </a>{' '}
        </span>
        <p>
          Open-Meteo та MET Norway:{' '}
          {link('CC BY 4.0', 'https://creativecommons.org/licenses/by/4.0/')} · OpenWeather:{' '}
          {link('ODbL', 'https://openweathermap.org/guide')}. Дані узгоджено сервісом MeteoAgregat.{' '}
          <a href="/terms.html#weather-sources">Умови джерел</a>
        </p>
        <p>Прогноз орієнтовний. За небезпечних погодних умов перевіряйте офіційні попередження.</p>
      </div>
    </div>
  );
}
