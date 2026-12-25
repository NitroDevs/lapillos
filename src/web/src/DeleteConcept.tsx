import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  deleteConcept,
  RefusedError,
  type ConceptDeletion,
} from "./ai";
import type { Concept } from "./journey";

interface Props {
  journeyId: string;
  /** The Concept to delete and everything that grew from it, the Concept first. */
  branch: Concept[];
  /** Bridges not yet cemented that end on the branch and start outside it, which go with it, and what goes with them. */
  bridgesEnding?: { bridges: number; topics: Concept[] };
  onDeleted: (deletion: ConceptDeletion) => void;
  onCancel: () => void;
}

/** Asks before deleting a Concept with its branch, which cannot be undone. */
export function DeleteConcept({
  journeyId,
  branch,
  bridgesEnding = { bridges: 0, topics: [] },
  onDeleted,
  onCancel,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [deleting, setDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [concept, ...grown] = branch;
  const explored = grown.filter((c) => c.status !== "Unexplored").length;

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const confirm = async () => {
    setDeleting(true);
    setError(null);
    try {
      onDeleted(await deleteConcept(journeyId, concept.id));
    } catch (e) {
      setError(
        e instanceof RefusedError && e.code === "conceptBusy"
          ? "Part of this branch is being written. Try again once it’s done."
          : e instanceof ConceptError
            ? e.message
            : "Something went wrong.",
      );
      setDeleting(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm"
      aria-labelledby="delete-concept-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!deleting) onCancel();
      }}
    >
      <h2 id="delete-concept-title">Delete “{concept.name}” for good?</h2>
      <p>
        {whatGoes(concept, grown.length, explored)}
        {bridgesEnding.bridges > 0 &&
          ` ${bridgeWords(bridgesEnding.bridges, bridgesEnding.topics)}`}{" "}
        This can’t be undone.
      </p>
      {error && <p role="alert">{error}</p>}
      <div>
        <button
          className="button destroy"
          onClick={confirm}
          disabled={deleting}
        >
          {deleting ? "Deleting…" : "Delete"}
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

/** Says which Bridges go with the Concept, and what grew from their stones that was explored. */
function bridgeWords(count: number, topics: Concept[]) {
  const one = count === 1;
  const explored = topics.filter((c) => c.status !== "Unexplored").length;
  const which = `${one ? "A bridge" : `${count} bridges`} not yet explored that ${one ? "ends" : "end"} on it ${one ? "goes" : "go"} too`;
  return explored === 0
    ? `${which}.`
    : `${which}, with ${explored} explored ${explored === 1 ? "topic" : "topics"} that grew from ${one ? "its" : "their"} stones.`;
}

/** Says what goes with the Concept, counted from the map. */
function whatGoes(concept: Concept, grown: number, explored: number) {
  const itself =
    concept.status === "Unexplored"
      ? "This Related Topic hasn’t been explored."
      : "Its text and earlier versions go, with its Cross-links and highlights.";
  if (grown === 0) return itself;
  const topics = `${grown} ${grown === 1 ? "concept" : "concepts"} that grew from it`;
  const written =
    explored === 0
      ? "none of them explored yet"
      : explored === grown
        ? grown === 1
          ? "explored"
          : "all explored"
        : `${explored} of them explored`;
  return `${itself} The ${topics} go too, ${written}.`;
}
