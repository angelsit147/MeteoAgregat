import { AuthForm, type prepareAuth } from './AuthForm';
export function LoginCard(props: ReturnType<typeof prepareAuth>) {
  return (
    <>
      <h1>Вхід до акаунта</h1>
      <AuthForm {...props} />
      <div className="auth-links">
        <a href="/forgot-password.html">Не пам’ятаю пароль</a>
        <span>
          Ще немає акаунта?{' '}
          <a href={'/register.html?returnUrl=' + encodeURIComponent(props.returnTo)}>
            Зареєструватися
          </a>
        </span>
      </div>
    </>
  );
}
