import './styles';
import { StrictMode, useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { AppLayout } from './components/AppLayout';
import { SessionNotice } from './SessionNotice';
import { prepareAuth, type AuthPage } from './AuthForm';
import { RegisterCard } from './RegisterCard';
import { LoginCard } from './LoginCard';
import { ForgotPasswordCard } from './ForgotPasswordCard';
import { ResetPasswordCard } from './ResetPasswordCard';
import { Home } from './weather/Home';
import { Profile } from './Profile';
import { account } from './session';

// Посилання облікового запису оновлюється за спільними подіями зміни сеансу.
function AccountLink() {
  const [, refresh] = useState(0);
  useEffect(() => {
    const changed = () => refresh((v) => v + 1);
    window.addEventListener('accountchanged', changed);
    changed();
    return () => window.removeEventListener('accountchanged', changed);
  }, []);
  return (
    <a id="authLink" href={account.user ? '/profile.html' : '/login.html'}>
      {account.user ? 'Мій профіль ↗' : 'Увійти ↗'}
    </a>
  );
}
// Варіант сторінки визначає форму автентифікації у спільній оболонці.
export function mountAuth(container: HTMLElement, page: AuthPage) {
  const props = prepareAuth(page);
  const Card = {
    register: RegisterCard,
    login: LoginCard,
    'forgot-password': ForgotPasswordCard,
    'reset-password': ResetPasswordCard,
  }[page];
  createRoot(container).render(
    <StrictMode>
      <AppLayout page="auth" notice={<SessionNotice />}>
        <Card {...props} />
      </AppLayout>
    </StrictMode>,
  );
}
export function mountWeather(container: HTMLElement) {
  createRoot(container).render(
    <StrictMode>
      <AppLayout page="home" notice={<SessionNotice />} accountLink={<AccountLink />}>
        <Home />
      </AppLayout>
    </StrictMode>,
  );
}
export function mountProfile(container: HTMLElement) {
  createRoot(container).render(
    <StrictMode>
      <AppLayout page="profile" notice={<SessionNotice />}>
        <Profile />
      </AppLayout>
    </StrictMode>,
  );
}
export { passwordChecks } from './password';
export { request, csrf } from './api';
export { loadAccount, completeIdentityChange, logout, setFavorite } from './session';
export { timeLabel, nearestPoint } from './weather/model';

// HTML-вхід задає сторінку, для якої створюється кореневий React-компонент.
const root = document.getElementById('root');
if (root) {
  const page = document.body.dataset.page;
  if (page === 'home') mountWeather(root);
  else if (page === 'profile') mountProfile(root);
  else if (
    page === 'register' ||
    page === 'login' ||
    page === 'forgot-password' ||
    page === 'reset-password'
  )
    mountAuth(root, page);
}
