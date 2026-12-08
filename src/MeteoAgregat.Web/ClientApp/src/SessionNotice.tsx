import { useEffect, useState } from 'react';
import { account, logout, storageAvailable } from './session';
// Повідомлення сеансу відображає причину завершення та стан незавершеного виходу.
export function SessionNotice() {
  const [reason, setReason] = useState(''),
    [pending, setPending] = useState(account.pendingLogout),
    [busy, setBusy] = useState(false);
  useEffect(() => {
    const change = (e: Event) => {
      setReason((e as CustomEvent<string>).detail || '');
      setPending(account.pendingLogout);
    };
    window.addEventListener('accountchanged', change);
    return () => window.removeEventListener('accountchanged', change);
  }, []);
  return (
    <div id="sessionNotice" className="notice warning" role="status" hidden={!pending && !reason}>
      {pending ? (
        <>
          Вихід на сервері ще не завершено. Приватні запити заблоковано.{' '}
          {!storageAvailable() &&
            'Сховище вкладки недоступне; завершіть вихід до перезавантаження сторінки. '}
          <button
            type="button"
            className="text-button"
            disabled={busy}
            data-no-activity=""
            onClick={async () => {
              setBusy(true);
              try {
                if (await logout()) location.assign('/');
              } finally {
                setBusy(false);
              }
            }}
          >
            Повторити вихід
          </button>
        </>
      ) : (
        <>
          {reason} {reason && !account.user && <a href="/login.html">Увійти</a>}
        </>
      )}
    </div>
  );
}
