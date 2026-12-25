import { useLayoutEffect, useRef, useState } from "react";
import { ConceptError, mergeConcepts, type ConceptMerge } from "./ai";
import type { Concept } from "./journey";

/** What becomes of the text: left as it is, or given to the AI in one of two ways. */
export type MergedText = "keep" | "section" | "afresh";

interface Props {
  journeyId: string;
  /** The explored Concept it was asked from: the one kept, unless the reader says otherwise. */
  concept: Concept;
  /** Every other Concept of the journey. */
  others: Concept[];
  /** Resolves once the map shows the merge. */
  onMerged: (
    merge: ConceptMerge,
    /** The name of the one that went. */
    name: string,
    text: MergedText,
  ) => Promise<void>;
  onCancel: () => void;
}

const isExplored = (c: Concept) => c.status !== "Unexplored";
const byName = (a: Concept, b: Concept) => a.name.localeCompare(b.name);

/**
 * Merges two Concepts that are one topic under two names, for good: which other, which of the two is kept, and what
 * becomes of the text.
 */
export function MergeConcepts({
  journeyId,
  concept,
  others,
  onMerged,
  onCancel,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [otherId, setOtherId] = useState("");
  const [keepsOther, setKeepsOther] = useState(false);
  const [text, setText] = useState<MergedText>("keep");
  const [merging, setMerging] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  /** The merge the server has done, until the map shows it: it can't be left, or what to do with the text is lost. */
  const [done, setDone] = useState<{ merge: ConceptMerge; name: string }>();

  useLayoutEffect(() => {
    const shown = dialog.current;
    shown?.showModal();
    // Closed rather than only taken away, so that the focus goes back to what opened it.
    return () => shown?.close();
  }, []);

  const other = others.find((c) => c.id === otherId);
  const [kept, goes] = keepsOther ? [other, concept] : [concept, other];
  const explored = others.filter(isExplored).toSorted(byName);
  const unexplored = others.filter((c) => !isExplored(c)).toSorted(byName);
  // A Related Topic has no text of its own.
  const both = !other || isExplored(other);
  const all = [concept, ...others];
  const parentOf = (c: Concept | undefined) =>
    all.find((p) => p.id === c?.parentId);
  const isAbove = (top: Concept, c: Concept) => {
    for (let at = parentOf(c); at; at = parentOf(at))
      if (at.id === top.id) return true;
    return false;
  };

  const merge = async () => {
    if (merging) return;
    setMerging(true);
    setProblem(null);
    let merged = done;
    try {
      if (!merged) {
        if (!kept || !goes) return;
        merged = {
          merge: await mergeConcepts(journeyId, kept.id, goes.id),
          name: goes.name,
        };
        setDone(merged);
      }
      await onMerged(merged.merge, merged.name, text);
    } catch (e) {
      const why =
        e instanceof ConceptError ? e.message : "Something went wrong.";
      setProblem(
        merged
          ? `The two are merged, but the map couldn’t be loaded again. ${why}`
          : why,
      );
    } finally {
      setMerging(false);
    }
  };

  const ways: { id: MergedText; label: string; note: string }[] = [
    {
      id: "keep",
      label: both ? "Keep both texts" : "Keep the text as it is",
      note: both
        ? "One after the other. The AI isn’t asked."
        : "The AI isn’t asked.",
    },
    {
      id: "section",
      label: "Add a Section",
      note: `${both ? "Keeps both texts, and the" : "The"} AI writes how the Concept bears on what the merge joins it to.`,
    },
    {
      id: "afresh",
      label: "Write it all afresh",
      note: both
        ? "The AI makes one text of the two. Both are kept, to bring back."
        : "The text it has now is kept, to bring back.",
    },
  ];

  return (
    <dialog
      ref={dialog}
      className="dialog merge-concepts"
      aria-labelledby="merge-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!merging && !done) onCancel();
      }}
      // Escape pressed again closes it in some browsers, whatever onCancel says.
      onClose={() => (merging || done) && dialog.current?.showModal()}
    >
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void merge();
        }}
      >
        <h2 id="merge-title">Merge “{concept.name}” with another</h2>
        {!done && (
          <p className="hint">For one topic that is here under two names.</p>
        )}
        <label className="field" hidden={!!done}>
          The other one
          <select
            value={other ? otherId : ""}
            required
            autoFocus
            disabled={merging}
            onChange={(e) => {
              setOtherId(e.target.value);
              setProblem(null);
            }}
          >
            <option value="" disabled>
              Choose a Concept
            </option>
            {explored.length > 0 && (
              <optgroup label="Explored">
                {explored.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </optgroup>
            )}
            {unexplored.length > 0 && (
              <optgroup label="Not explored yet">
                {unexplored.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}, from {parentOf(c)?.name}
                  </option>
                ))}
              </optgroup>
            )}
          </select>
        </label>
        {!done && other && kept && goes && (
          <>
            <fieldset disabled={merging}>
              <legend>Which one to keep</legend>
              {[concept, other].map((c) => (
                <label key={c.id} className="check">
                  <input
                    type="radio"
                    name="kept"
                    checked={kept.id === c.id}
                    onChange={() => {
                      setKeepsOther(c.id === other.id);
                      setProblem(null);
                    }}
                  />
                  <span>{c.name}</span>
                </label>
              ))}
            </fieldset>
            <fieldset disabled={merging}>
              <legend>What to do with the text</legend>
              {ways.map((w) => (
                <label key={w.id} className="check">
                  <input
                    type="radio"
                    name="text"
                    checked={text === w.id}
                    onChange={() => setText(w.id)}
                  />
                  <span>
                    {w.label}
                    <small>{w.note}</small>
                  </span>
                </label>
              ))}
            </fieldset>
            <p>
              “{goes.name}” goes for good. “{kept.name}” takes in all that is
              kept with it and everything that grew from it, and is also called
              “{goes.name}”.
              {isAbove(goes, kept) &&
                (goes.parentId === null
                  ? " It becomes the journey’s start, and the journey goes by its name."
                  : " It moves to that one’s place on the map, as it grew from it.")}{" "}
              This can’t be undone.
            </p>
          </>
        )}
        {problem && (
          <p className="notice problem" role="alert">
            {problem}
          </p>
        )}
        <div className="row-buttons">
          {done ? (
            <button className="button primary" disabled={merging}>
              {merging ? "Loading…" : "Load the map again"}
            </button>
          ) : (
            <>
              <button className="button destroy" disabled={!other || merging}>
                {merging ? "Merging…" : "Merge"}
              </button>
              <button
                type="button"
                className="button"
                onClick={onCancel}
                disabled={merging}
              >
                Cancel
              </button>
            </>
          )}
        </div>
      </form>
    </dialog>
  );
}
