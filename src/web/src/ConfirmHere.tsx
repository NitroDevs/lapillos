import { useEffect, useRef, useState } from "react";

/**
 * Asks, in the place of what would go, before it does. The focus starts on keeping it, and goes back to the button that
 * asked: hide that button meanwhile rather than taking it off the page.
 */
export function ConfirmHere({
  label,
  action,
  busyAction,
  keep = "Keep",
  onConfirm,
  onKeep,
  children,
}: {
  /** What the question is called, for a screen reader. */
  label: string;
  /** The words of the button that does it, which repeat the question’s verb. */
  action: string;
  busyAction?: string;
  keep?: string;
  onConfirm: () => Promise<unknown>;
  onKeep: () => void;
  children: React.ReactNode;
}) {
  const [busy, setBusy] = useState(false);
  const keeping = useRef<HTMLButtonElement>(null);
  // Seen before the button is hidden, which takes the focus off it.
  const [pressed] = useState(() => document.activeElement);
  const opener = useRef<Element | null>(null);
  useEffect(() => {
    // A menu gives the focus back to its own button by now. Only the first time: in development this runs twice, and by
    // then the focus is on keeping it.
    const now = document.activeElement;
    opener.current ??= now === document.body ? pressed : now;
    keeping.current?.focus();
    // Back to what asked, where it is still there.
    return () => (opener.current as HTMLElement | null)?.focus();
  }, [pressed]);
  return (
    <div className="confirm-here" role="group" aria-label={label}>
      <p>{children}</p>
      <div className="row-buttons">
        <button
          type="button"
          className="button destroy small"
          // Not disabled, which would lose the focus if it fails.
          aria-disabled={busy}
          onClick={() => {
            if (busy) return;
            setBusy(true);
            void onConfirm().finally(() => setBusy(false));
          }}
        >
          {busy && busyAction ? busyAction : action}
        </button>
        <button
          ref={keeping}
          type="button"
          className="button small"
          disabled={busy}
          onClick={onKeep}
        >
          {keep}
        </button>
      </div>
    </div>
  );
}
