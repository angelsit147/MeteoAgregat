import { AuthForm, type prepareAuth } from './AuthForm';
// Сторінка нового пароля використовує спільну форму з параметрами посилання відновлення.
export function ResetPasswordCard(props: ReturnType<typeof prepareAuth>) {
  return (
    <>
      <h1>Новий пароль</h1>
      <p className="muted">
        Створіть новий пароль для свого акаунта. Посилання працює лише один раз.
      </p>
      <AuthForm {...props} />
      <div className="auth-links">
        <a href="/login.html">Повернутися до входу</a>
      </div>
    </>
  );
}
