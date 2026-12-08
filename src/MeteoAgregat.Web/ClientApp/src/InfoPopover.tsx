import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';

// Спливаюча довідка узгоджує відкриття, позицію та повернення клавіатурного фокуса.
export function InfoPopover({
  title,
  label,
  children,
}: {
  title: string;
  label?: string;
  children: ReactNode;
}) {
  const id = useId();
  const button = useRef<HTMLButtonElement>(null);
  const dialog = useRef<HTMLDivElement>(null);
  const root = useRef<HTMLDivElement>(null);
  const pinned = useRef(false);
  const restoring = useRef(false);
  const timer = useRef<number | undefined>(undefined);
  const [expanded, setExpanded] = useState(false);
  function position() {
    const el = dialog.current,
      anchor = button.current;
    if (!el?.matches(':popover-open') || !anchor) return;
    const box = anchor.getBoundingClientRect();
    // Позиція підказки обмежується видимою областю вікна.
    el.style.left = Math.max(12, Math.min(box.left, innerWidth - el.offsetWidth - 12)) + 'px';
    el.style.top =
      Math.max(12, Math.min(box.bottom + 6, innerHeight - el.offsetHeight - 12)) + 'px';
  }
  useEffect(() => {
    window.addEventListener('resize', position);
    return () => {
      clearTimeout(timer.current);
      window.removeEventListener('resize', position);
    };
  }, []);
  function open() {
    clearTimeout(timer.current);
    dialog.current?.showPopover();
    setExpanded(true);
    position();
  }
  function close() {
    clearTimeout(timer.current);
    dialog.current?.hidePopover();
    pinned.current = false;
    setExpanded(false);
  }
  // Закриття клавішею Escape повертає фокус без повторного відкриття підказки.
  function escape(e: KeyboardEvent<HTMLElement>) {
    if (e.key === 'Escape' && expanded) {
      e.preventDefault();
      close();
      restoring.current = true;
      button.current?.focus({ preventScroll: true });
      restoring.current = false;
    }
  }
  return (
    <div
      className="source-count"
      ref={root}
      onMouseLeave={() => {
        clearTimeout(timer.current);
        timer.current = window.setTimeout(() => {
          if (
            !pinned.current &&
            !root.current?.contains(document.activeElement) &&
            !root.current?.matches(':hover')
          )
            close();
        }, 140);
      }}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget) && !pinned.current) close();
      }}
    >
      <button
        type="button"
        ref={button}
        className="source-info"
        aria-label={label ?? 'Джерела: ' + title}
        aria-controls={id}
        aria-haspopup="dialog"
        aria-expanded={expanded}
        onKeyDown={escape}
        onMouseEnter={open}
        onFocus={() => {
          if (!restoring.current) open();
        }}
        onClick={() => {
          if (pinned.current) close();
          else {
            open();
            pinned.current = true;
          }
        }}
      >
        i
      </button>
      <div
        ref={dialog}
        id={id}
        className="source-popover"
        popover="auto"
        role="dialog"
        aria-label={title}
        onKeyDown={escape}
        onMouseEnter={() => clearTimeout(timer.current)}
        onToggle={() => {
          const visible = !!dialog.current?.matches(':popover-open');
          setExpanded(visible);
          if (!visible) pinned.current = false;
        }}
      >
        <strong>{title}</strong>
        {children}
      </div>
    </div>
  );
}
