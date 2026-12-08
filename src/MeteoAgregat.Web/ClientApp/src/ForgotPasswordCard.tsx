import { AuthForm, type prepareAuth } from './AuthForm';
// Запит відновлення пояснюється без підтвердження наявності облікового запису.
export function ForgotPasswordCard(props: ReturnType<typeof prepareAuth>) {
  return (
    <>
      <h1>Відновлення доступу</h1>
      <p className="muted">
        Вкажіть електронну пошту. Якщо акаунт існує, ми надішлемо інструкцію для нового пароля.
      </p>
      <AuthForm {...props} />
      <div className="auth-links">
        <a href="/login.html">← Повернутися до входу</a>
      </div>
    </>
  );
}
