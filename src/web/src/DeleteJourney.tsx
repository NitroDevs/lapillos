import { useEffect, useRef, useState } from "react";
import { ConceptError, deleteJourney, fetchOthersChatting } from "./ai";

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
  // Other People's Chats go with the journey. The Owner is told how many, never what was said.
  const [othersChatting, setOthersChatting] = useState(0);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  useEffect(() => {
    let current = true;
    fetchOthersChatting(journeyId).then(
      (n) => current && setOthersChatting(n),
      () => {},
    );
    return () => {
      current = false;
    };
  }, [journeyId]);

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
      {othersChatting > 0 && (
        <p className="others-chatting">
          {othersChatting === 1
            ? "Someone else has a Chat in it, which goes too."
            : `${othersChatting} other people have Chats in it, which go too.`}
        </p>
      )}
      {error && <p role="alert">{error}</p>}
      <div>
        <button
          className="button destroy"
          onClick={confirm}
          disabled={deleting}
        >
          {deleting ? "Deleting…" : "Delete journey"}
        </button>
        <button
          className="button"
          onClick={onCancel}
          disabled={deleting}
          autoFocus
        >
          Keep it
        </button>
      </div>
    </dialog>
  );
}
