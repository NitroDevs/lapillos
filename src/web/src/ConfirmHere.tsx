import { useEffect, useRef, useState } from "react";

/** Asks, in the place of what would go, before it does. The focus starts on keeping it. */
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
  useEffect(() => {
    const before = document.activeElement as HTMLElement | null;
    keeping.current?.focus();
    // Back to what asked, where it is still there.
    return () => before?.focus();
  }, []);
  return (
    <div className="confirm-here" role="group" aria-label={label}>
      <p>{children}</p>
      <div className="row-buttons">
        <button
          type="button"
          className="button destroy small"
          disabled={busy}
          onClick={() => {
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
