import { useEffect, useRef, useState } from "react";
import { ConceptError, LONGEST_GOAL, renameJourney, setGoal } from "./ai";

interface Props {
  journeyId: string;
  name?: string;
  /** The goal it has now, or null for an organic journey. */
  goal: string | null;
  /** Who else sees it, apart from those the journey is shared with, or null. */
  seenBy?: string | null;
  onSaved: (goal: string | null) => void;
  onClose: () => void;
}

/** Renames the Start or changes the goal. Only its owner sees this. */
export function JourneyGoal({
  journeyId,
  name,
  goal,
  seenBy,
  onSaved,
  onClose,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [text, setText] = useState(name ?? goal ?? "");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const save = async (next: string) => {
    setSaving(true);
    setError(null);
    try {
      if (name !== undefined) await renameJourney(journeyId, next);
      else await setGoal(journeyId, next);
      onSaved(next.trim() || null);
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
      setSaving(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm goal-dialog"
      aria-labelledby="goal-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!saving) onClose();
      }}
    >
      <form
        onSubmit={(e) => {
          e.preventDefault();
          if (text.trim()) void save(text);
        }}
      >
        <h2 id="goal-title">
          {name !== undefined
            ? "Rename journey"
            : goal
              ? "Change goal"
              : "Set goal"}
        </h2>
        {name !== undefined ? (
          <div className="goal-field">
            <label htmlFor="journey-name">Journey name</label>
            <input
              id="journey-name"
              value={text}
              onChange={(e) => setText(e.target.value)}
              maxLength={200}
              autoComplete="off"
              autoFocus
            />
          </div>
        ) : (
          <GoalField value={text} onChange={setText} autoFocus />
        )}
        <p className="goal-note">
          {name !== undefined
            ? "This renames the Start. Existing text may still use the old name."
            : "This shapes what is written from now on."}
          {seenBy && ` ${seenBy} sees it too.`}
        </p>
        {error && <p role="alert">{error}</p>}
        <div>
          <button
            className="button primary"
            disabled={saving || !text.trim() || text.trim() === (name ?? goal)}
          >
            {saving ? "Saving…" : "Save"}
          </button>
          {goal && (
            <button
              type="button"
              className="button"
              disabled={saving}
              onClick={() => void save("")}
            >
              Clear goal
            </button>
          )}
          <button
            type="button"
            className="button"
            onClick={onClose}
            disabled={saving}
          >
            Cancel
          </button>
        </div>
      </form>
    </dialog>
  );
}

/** One line for a journey's goal, which says how much room is left once it nears the end. */
export function GoalField({
  value,
  onChange,
  id = "goal",
  autoFocus,
}: {
  value: string;
  onChange: (value: string) => void;
  id?: string;
  autoFocus?: boolean;
}) {
  const left = LONGEST_GOAL - value.length;
  return (
    <div className="goal-field">
      <label htmlFor={id}>
        What do you want this journey to help you understand?
      </label>
      <input
        id={id}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        maxLength={LONGEST_GOAL}
        autoComplete="off"
        autoFocus={autoFocus}
        aria-describedby={left <= 40 ? `${id}-left` : undefined}
      />
      {left <= 40 && (
        <small id={`${id}-left`} className="goal-left">
          {left} {left === 1 ? "character" : "characters"} left
        </small>
      )}
    </div>
  );
}
