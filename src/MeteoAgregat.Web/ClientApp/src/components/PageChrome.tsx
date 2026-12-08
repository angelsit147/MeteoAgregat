import type { ReactNode } from 'react';
// Спільна навігація враховує головну сторінку та переданий стан облікового запису.
export function Header({ home = false, accountLink }: { home?: boolean; accountLink?: ReactNode }) {
  return (
    <header className="site-header">
      <a className="brand" href="/" aria-label="MeteoAgregat">
        <img src="/assets/brand.svg" alt="" width="34" height="34" />
        <span>
          Meteo<span className="brand-accent">Agregat</span>
        </span>
      </a>
      <nav aria-label="Основна навігація">
        {home ? (
          <>
            <a href="/" aria-current="page">
              Прогноз
            </a>
            <span id="authNav">{accountLink}</span>
          </>
        ) : (
          <a href="/">← До прогнозу</a>
        )}
      </nav>
    </header>
  );
}

// Спільний футер надає доступ до умов, приватності та офіційних сторінок джерел.
export function Footer() {
  return (
    <footer className="site-footer">
      <span>MeteoAgregat · вебсервіс прогнозування погоди</span>
      <a href="/terms.html">Про сервіс та умови</a>
      <a href="/privacy.html">Політика приватності</a>
      <span>
        {[
          ['Open-Meteo', 'https://open-meteo.com/'],
          ['OpenWeather', 'https://openweathermap.org/'],
          ['MET Norway', 'https://www.met.no/'],
          ['WeatherAPI.com', 'https://www.weatherapi.com/'],
        ].map(([name, href], index) => (
          <span key={href}>
            {index > 0 && ' · '}
            <a href={href} target="_blank" rel="noopener noreferrer">
              {name}
            </a>
          </span>
        ))}
      </span>
    </footer>
  );
}
