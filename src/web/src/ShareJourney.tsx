import { useEffect, useRef, useState } from "react";
import { ConceptError, shareJourney, type Sharing } from "./ai";

interface Props {
  journeyId: string;
  name: string;
  sharing: Sharing;
  onShared: (sharing: Sharing) => void;
  onClose: () => void;
}

const SAYS: Record<Sharing, string> = {
  private: "Only you",
  read: "Everyone can read it",
  edit: "Everyone can read it and add to it",
};

/** What each wider choice lets others do, said before they're asked to confirm it. */
const LETS: Record<"read" | "edit", string> = {
  read: "Everyone with a sign-in can open it, read every Concept, play its Replay and export it. They can't add to it.",
  edit: "Everyone with a sign-in can open it and add to it as you can: explore, ask, highlight and write afresh, at their own cost. Only you can delete it.",
};

const WIDER: Record<Sharing, ("read" | "edit")[]> = {
  private: ["read", "edit"],
  read: ["edit"],
  edit: [],
};

/**
 * Shares a journey with every Person, those invited later too. Sharing only widens, so each step is asked about first,
 * and the choices narrower than what it has are not offered.
 */
export function ShareJourney({
  journeyId,
  name,
  sharing,
  onShared,
  onClose,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [asking, setAsking] = useState<"read" | "edit" | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const confirm = async () => {
    if (!asking) return;
    setSaving(true);
    setError(null);
    try {
      await shareJourney(journeyId, asking);
      onShared(asking);
      setAsking(null);
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm share"
      aria-labelledby="share-title"
      onCancel={(e) => {
        e.preventDefault();
        if (saving) return;
        if (asking) setAsking(null);
        else onClose();
      }}
    >
      {asking ? (
        <>
          <h2 id="share-title">
            {asking === "read"
              ? `Let everyone read “${name}”?`
              : `Let everyone add to “${name}”?`}
          </h2>
          <p>{LETS[asking]}</p>
          <p>
            This shares it with every Person here, including those invited
            later. It can be widened later, but never narrowed or undone.
          </p>
          {error && <p role="alert">{error}</p>}
          <div>
            <button className="danger" onClick={confirm} disabled={saving}>
              {saving
                ? "Sharing…"
                : asking === "read"
                  ? "Share to read"
                  : "Share to add to"}
            </button>
            <button onClick={() => setAsking(null)} disabled={saving} autoFocus>
              Not now
            </button>
          </div>
        </>
      ) : (
        <>
          <h2 id="share-title">Share “{name}”</h2>
          <p>
            Who can see it now: <strong>{SAYS[sharing]}</strong>.
          </p>
          {WIDER[sharing].length === 0 ? (
            <p>It is shared as widely as it can be.</p>
          ) : (
            <p>
              Sharing is with everyone or nobody, and once shared it stays
              shared.
            </p>
          )}
          {error && <p role="alert">{error}</p>}
          <div>
            {WIDER[sharing].map((wider) => (
              <button key={wider} onClick={() => setAsking(wider)}>
                {SAYS[wider]}…
              </button>
            ))}
            <button onClick={onClose} autoFocus>
              Done
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
