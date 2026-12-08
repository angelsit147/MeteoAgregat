import type { ButtonHTMLAttributes, ReactNode } from 'react';

export function Button({
  className = 'button primary',
  type = 'button',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement>) {
  return <button type={type} className={className} {...props} />;
}

// Роль і пріоритет оголошення повідомлення залежать від його інформаційного стану.
export function StatusMessage({
  id,
  children,
  kind = 'info',
  hidden = false,
}: {
  id: string;
  children: ReactNode;
  kind?: string;
  hidden?: boolean;
}) {
  return (
    <div
      id={id}
      className={'notice ' + kind}
      role={kind === 'error' ? 'alert' : 'status'}
      aria-live={kind === 'error' ? 'assertive' : 'polite'}
      hidden={hidden}
    >
      {children}
    </div>
  );
}

type StateProps = { title: string; description: string; children?: ReactNode };
export function LoadingState({ title, description, children }: StateProps) {
  return (
    <>
      <div className="loader" aria-hidden="true" />
      <h2>{title}</h2>
      <p className="muted">{description}</p>
      {children}
    </>
  );
}
export function ErrorState({ title, description, children }: StateProps) {
  return (
    <>
      <div className="state-symbol" aria-hidden="true">
        ☁
      </div>
      <h2>{title}</h2>
      <p className="muted">{description}</p>
      {children}
    </>
  );
}
