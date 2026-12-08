import type { ReactNode } from 'react';
import { Header, Footer } from './PageChrome.tsx';
export type PageKind = 'home' | 'profile' | 'terms' | 'auth';

// Спільна оболонка узгоджує навігацію, основний вміст і повідомлення різних сторінок.
export function AppLayout({
  page,
  children,
  notice,
  accountLink,
}: {
  page: PageKind;
  children: ReactNode;
  notice?: ReactNode;
  accountLink?: ReactNode;
}) {
  const home = page === 'home',
    auth = page === 'auth';
  const shell = auth
    ? 'auth-shell'
    : 'page-shell' +
      (page === 'profile' ? ' profile-shell' : page === 'terms' ? ' terms-shell' : '');
  return (
    <>
      <a className="skip-link" href="#main">
        {home ? 'Перейти до прогнозу' : 'Перейти до вмісту'}
      </a>
      <Header home={home} accountLink={accountLink} />
      <main id="main" className={shell}>
        {home && (
          <div className="page-intro">
            <div>
              <h1>Погода</h1>
              <p className="muted">Узгоджений прогноз із кількох джерел.</p>
            </div>
            <span className="edition">Прогноз на 5 днів · крок 3 години</span>
          </div>
        )}
        {page !== 'terms' && <div id="sessionNoticeRoot">{notice}</div>}
        {auth ? (
          <>
            <section className="auth-card card" id="authCard">
              {children}
            </section>
            <p className="auth-footnote">Чотири джерела прогнозу. Ваші міста: завжди поруч.</p>
          </>
        ) : page === 'terms' ? (
          <article className="card form-card" id="termsContent">
            {children}
          </article>
        ) : (
          <div id={home ? 'weatherApp' : 'profileApp'}>{children}</div>
        )}
      </main>
      <Footer />
    </>
  );
}
