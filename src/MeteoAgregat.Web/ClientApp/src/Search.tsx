import { useEffect, useId, useImperativeHandle, useRef, useState, type Ref } from 'react';
import { errorMessage, request } from './api';
export interface Candidate {
  provider: string;
  externalId: string;
  name: string;
  adminRegion?: string;
  country?: string;
}
export interface SearchHandle {
  clear(expectedRevision?: number): void;
  revision(): number;
  focus(): void;
}
// Пошуковий компонент керує підказками, клавіатурним вибором і скасуванням запитів.
export function LocationSearch({
  label,
  selected,
  ref,
  onQueryChange,
}: {
  label: string;
  selected: (item: Candidate) => Promise<void | boolean>;
  ref: Ref<SearchHandle>;
  onQueryChange?: () => void;
}) {
  const id = useId(),
    field = useRef<HTMLInputElement>(null);
  const [query, setQuery] = useState(''),
    [items, setItems] = useState<Candidate[]>([]);
  const [active, setActive] = useState(-1),
    [expanded, expand] = useState(false),
    [busy, setBusy] = useState(false),
    [status, setStatus] = useState('');
  const timer = useRef<number | undefined>(undefined),
    controller = useRef<AbortController | null>(null),
    retryAt = useRef(0),
    generation = useRef(0);
  // Покоління запиту відсіює застарілі результати після зміни пошукового тексту.
  function cancel() {
    ++generation.current;
    clearTimeout(timer.current);
    controller.current?.abort();
  }
  useEffect(() => cancel, []);
  function clear(expectedRevision?: number) {
    if (expectedRevision !== undefined && expectedRevision !== generation.current) return;
    cancel();
    setQuery('');
    setItems([]);
    setActive(-1);
    expand(false);
    setBusy(false);
    setStatus('');
  }
  useImperativeHandle(ref, () => ({
    clear,
    revision: () => generation.current,
    focus: () => field.current?.focus(),
  }));
  function update(text: string) {
    onQueryChange?.();
    cancel();
    setQuery(text);
    setActive(-1);
    const q = text.trim().normalize('NFC');
    if (q.length < 2) {
      setItems([]);
      expand(false);
      setBusy(false);
      setStatus(q ? 'Введіть щонайменше 2 символи.' : '');
      return;
    }
    setBusy(true);
    setStatus(items.length ? 'Оновлюємо підказки…' : 'Шукаємо міста…');
    const current = generation.current;
    // Пошук відкладається на 500 мс і враховує строк повтору, заданий сервером.
    timer.current = window.setTimeout(async () => {
      if (Date.now() < retryAt.current) {
        setItems([]);
        expand(false);
        setBusy(false);
        setStatus(
          'Повторіть пошук через ' + Math.ceil((retryAt.current - Date.now()) / 1000) + ' с.',
        );
        return;
      }
      const abort = new AbortController();
      controller.current = abort;
      try {
        const results = await request<Candidate[]>(
          '/api/locations/search?' + new URLSearchParams({ q, limit: '10' }),
          { signal: abort.signal },
        );
        if (current !== generation.current) return;
        if (!Array.isArray(results)) throw Error('Некоректна відповідь пошуку.');
        setItems(results);
        setActive(results.length ? 0 : -1);
        expand(!!results.length && document.activeElement === field.current);
        setStatus(
          results.length
            ? 'Знайдено ' +
                results.length +
                '. Enter вибирає виділене місто; стрілки змінюють вибір.'
            : 'Нічого не знайдено. Уточніть назву міста.',
        );
      } catch (error) {
        if (current === generation.current) {
          setItems([]);
          expand(false);
          retryAt.current =
            Date.now() + Number((error as { retryAfter?: number }).retryAfter || 0) * 1000;
          setStatus(errorMessage(error));
        }
      } finally {
        if (current === generation.current) setBusy(false);
      }
    }, 500);
  }
  function choose(i: number) {
    // Підказки попереднього запиту не можна вибрати під час їх оновлення.
    if (busy || !items[i]) return;
    const value = items[i];
    cancel();
    setItems([]);
    expand(false);
    setActive(-1);
    setStatus('');
    const current = generation.current;
    Promise.resolve()
      .then(() => (current === generation.current ? selected(value) : false))
      .then((success) => {
        if (success !== false) clear(current);
      })
      .catch((e) => {
        if (current === generation.current) setStatus(errorMessage(e));
      });
  }
  return (
    <>
      <label className="sr-only" htmlFor={id}>
        {label}
      </label>
      <input
        ref={field}
        id={id}
        className="search-input"
        role="combobox"
        type="search"
        placeholder="Пошук міста…"
        autoComplete="off"
        maxLength={100}
        aria-autocomplete="list"
        aria-controls={id + '-results'}
        aria-expanded={expanded}
        aria-busy={busy}
        aria-describedby={id + '-status'}
        aria-activedescendant={expanded && active >= 0 ? id + '-' + active : undefined}
        value={query}
        onInput={(e) => update(e.currentTarget.value)}
        onFocus={() => expand(!!items.length && !busy)}
        onBlur={(e) => {
          if (!e.relatedTarget?.closest('.search-results')) expand(false);
        }}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            cancel();
            expand(false);
            setBusy(false);
            setItems([]);
            setStatus('');
          }
          if (!expanded) return;
          if (e.key === 'Enter') {
            e.preventDefault();
            choose(active);
          }
          if (!busy && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
            e.preventDefault();
            const i = (active + (e.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length;
            setActive(i);
            document.getElementById(id + '-' + i)?.scrollIntoView({ block: 'nearest' });
          }
        }}
      />
      <ul
        className="search-results"
        id={id + '-results'}
        role="listbox"
        hidden={!expanded}
        aria-busy={busy || undefined}
        onBlur={(e) => {
          if (!e.currentTarget.contains(e.relatedTarget) && e.relatedTarget !== field.current)
            expand(false);
        }}
      >
        {items.map((item, i) => (
          <li
            key={item.provider + ':' + item.externalId}
            className="search-option"
            id={id + '-' + i}
            role="option"
            aria-selected={i === active && !busy}
            aria-disabled={busy || undefined}
            onPointerDown={(e) => e.preventDefault()}
            onClick={() => choose(i)}
          >
            <strong>{item.name}</strong>
            <span className="muted small">
              {[item.adminRegion, item.country].filter(Boolean).join(', ')}
            </span>
          </li>
        ))}
        <li className="geocoding-credit" role="presentation">
          Дані:{' '}
          <a href="https://open-meteo.com/" target="_blank" rel="noopener noreferrer">
            Open-Meteo
          </a>
          {' / '}
          <a href="https://www.geonames.org/" target="_blank" rel="noopener noreferrer">
            GeoNames
          </a>
          {' · '}
          <a href="/terms.html">Джерела й ліцензії</a>
        </li>
      </ul>
      <p className="search-status" role="status" id={id + '-status'}>
        {status}
      </p>
    </>
  );
}

export { LocationSearch as Search };
