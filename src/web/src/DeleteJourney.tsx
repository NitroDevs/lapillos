import { useEffect, useRef, useState } from "react";
import { ConceptError, deleteJourney } from "./ai";

interface Props {
  journeyId: string;
  name: string;
  /** Concepts with text, which are lost with the journey. */
  explored: number;
  onDeleted: () => void;
  onCancel: () => void;
}

/** Asks before deleting a whole Knowledge Journey, which cannot be undone. */
export function DeleteJourney({
  journeyId,
  name,
  explored,
  onDeleted,
  onCancel,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [deleting, setDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const confirm = async () => {
    setDeleting(true);
    setError(null);
    try {
      await deleteJourney(journeyId);
      onDeleted();
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
      setDeleting(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm"
      aria-labelledby="confirm-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!deleting) onCancel();
      }}
    >
      <h2 id="confirm-title">Delete “{name}” for good?</h2>
      <p>
        {explored === 0
          ? "Nothing in it has been written yet."
          : `${explored === 1 ? "Its one explored concept goes" : `All ${explored} explored concepts go`} with it, with their text and Cross-links.`}{" "}
        This can’t be undone.
      </p>
      {error && <p role="alert">{error}</p>}
      <div>
        <button className="danger" onClick={confirm} disabled={deleting}>
          {deleting ? "Deleting…" : "Delete journey"}
        </button>
        <button onClick={onCancel} disabled={deleting} autoFocus>
          Keep it
        </button>
      </div>
    </dialog>
  );
}
