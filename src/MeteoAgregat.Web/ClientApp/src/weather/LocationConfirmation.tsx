import { useEffect, useRef } from 'react';
import { Button } from '../components/Feedback';

export interface DevicePosition {
  lat: number;
  lon: number;
  accuracy: number | null;
}
export interface LocationLabel {
  name: string;
  adminRegion?: string | null;
  countryCode: string;
}
export interface LocationProposal extends DevicePosition {
  label: LocationLabel | null;
  warning?: string;
}

export function placeLabel(label: LocationLabel) {
  const country = new Intl.DisplayNames(['uk'], { type: 'region' }).of(label.countryCode);
  return [label.name, label.adminRegion, country].filter(Boolean).join(', ');
}

// Діалог дозволяє прийняти або відхилити визначене місце до зміни поточного прогнозу.
export function LocationConfirmation({
  proposal,
  cancel,
  confirm,
}: {
  proposal: LocationProposal;
  cancel: () => void;
  confirm: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const reject = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    const element = dialog.current!;
    element.showModal();
    reject.current?.focus();
    return () => element.close();
  }, []);
  return (
    <dialog
      ref={dialog}
      id="locationConfirmation"
      className="location-confirmation"
      role="dialog"
      aria-modal="true"
      aria-labelledby="locationConfirmationTitle"
      aria-describedby="locationConfirmationDescription"
      onKeyDown={(event) => {
        if (event.key !== 'Tab') return;
        // Клавіатурний фокус утримується серед доступних дій діалогу підтвердження.
        const controls = dialog.current!.querySelectorAll<HTMLElement>(
          'button:not(:disabled), a[href]',
        );
        const first = controls[0];
        const last = controls[controls.length - 1];
        if (event.shiftKey && document.activeElement === first) {
          event.preventDefault();
          last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault();
          first.focus();
        }
      }}
      onCancel={(event) => {
        event.preventDefault();
        cancel();
      }}
    >
      <button
        type="button"
        className="icon-button"
        aria-label="Закрити підтвердження"
        onClick={cancel}
      >
        <svg width="18" height="18" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
          <path
            d="m6 6 12 12M18 6 6 18"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
          />
        </svg>
      </button>
      <h2 id="locationConfirmationTitle">Підтвердження місцеперебування</h2>
      <div id="locationConfirmationDescription">
        {proposal.label ? (
          <>
            <p>Ми приблизно визначили ваше місце:</p>
            <p id="recognizedPlace">
              <strong>{placeLabel(proposal.label)}</strong>
            </p>
          </>
        ) : (
          <>
            <p>Не вдалося визначити назву населеного пункту.</p>
            <p>{proposal.warning}</p>
          </>
        )}
        <p>
          Координати від браузера: {proposal.lat.toFixed(4)}, {proposal.lon.toFixed(4)}.
        </p>
        <p>
          <strong>Це ваше місцеперебування?</strong>
        </p>
      </div>
      <div className="form-actions">
        <button
          ref={reject}
          id="rejectLocation"
          type="button"
          className="button secondary"
          onClick={cancel}
        >
          {proposal.label ? 'Ні, інше місце' : 'Вибрати місто вручну'}
        </button>
        <Button id="confirmLocation" onClick={confirm}>
          {proposal.label ? 'Так, продовжити' : 'Використати ці координати'}
        </Button>
      </div>
    </dialog>
  );
}
