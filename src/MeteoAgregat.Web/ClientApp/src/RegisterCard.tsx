import { AuthForm, type prepareAuth } from './AuthForm';
// Сторінка реєстрації використовує спільну форму зі збереженням маршруту повернення.
export function RegisterCard(props: ReturnType<typeof prepareAuth>) {
  return (
    <>
      <h1>Створити акаунт</h1>
      <p className="muted">Зберігайте улюблені міста та обирайте зручні налаштування.</p>
      <AuthForm {...props} />
      <div className="auth-links">
        <span>
          Вже є акаунт?{' '}
          <a href={'/login.html?returnUrl=' + encodeURIComponent(props.returnTo)}>Увійти</a>
        </span>
      </div>
    </>
  );
}
