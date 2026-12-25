import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { ConceptError, fetchHistory, type JourneyHistory } from "./ai";
import { describe, journeyAt, momentsOf, type Moment } from "./history";
import type { KnowledgeJourney } from "./journey";
import { prefersReducedMotion } from "./motion";

/** How long each step stays, so that a short journey can be followed and a long one does not drag on. */
const pace = (steps: number) => Math.max(700, Math.min(1800, 45_000 / steps));

/** Shows a journey as it was at each step of its history. */
export function useReplay(
  journey: KnowledgeJourney,
  /** Called with the Concept a step is about, for every step but the first. */
  onStep: (conceptId: string) => void,
) {
  const [told, setStory] = useState<{
    history: JourneyHistory;
    moments: Moment[];
  } | null>(null);
  // One of its Concepts may be deleted or merged away elsewhere while it plays: then it can't go on.
  const story =
    told?.moments.every((m) => journey.concepts[m.conceptId]) === true
      ? told
      : null;
  const [step, setStep] = useState(0);
  const [isPlaying, setIsPlaying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const latest = useRef(onStep);
  latest.current = onStep;

  const last = story ? story.moments.length - 1 : 0;
  const goTo = useCallback(
    (to: number) => {
      if (!story || !story.moments[to]) return;
      setStep(to);
      latest.current(story.moments[to].conceptId);
    },
    [story],
  );

  useEffect(() => {
    if (!isPlaying) return;
    if (step === last) return setIsPlaying(false);
    const timer = setTimeout(() => goTo(step + 1), pace(last));
    return () => clearTimeout(timer);
  }, [isPlaying, step, last, goTo]);

  /** Resolves to whether there is anything to show. */
  const start = async () => {
    try {
      const history = await fetchHistory(journey.id);
      const explored = history.explored.filter(
        (e) => journey.concepts[e.conceptId],
      );
      const known = { ...history, explored };
      const moments = momentsOf(known);
      if (!moments.length) return false;
      setError(null);
      setStep(0);
      setStory({ history: known, moments });
      setIsPlaying(!prefersReducedMotion());
      return true;
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
      return false;
    }
  };

  const then = useMemo(
    () =>
      story ? journeyAt(journey, story.history, story.moments, step) : null,
    [journey, story, step],
  );

  return {
    /** The journey as it was, or null when not replaying. */
    asItWas: then,
    moment: story?.moments[step] ?? null,
    caption: story ? describe(story.moments[step], journey, story.history) : "",
    step,
    last,
    isPlaying,
    error,
    start,
    stop: () => {
      setStory(null);
      setIsPlaying(false);
    },
    /** Goes to a step and stays there. */
    moveTo: (to: number) => {
      setIsPlaying(false);
      goTo(to);
    },
    togglePlaying: () => {
      if (!isPlaying && step === last) goTo(0);
      setIsPlaying(!isPlaying);
    },
  };
}

export function ReplayBar({
  replay,
  onDone,
}: {
  replay: ReturnType<typeof useReplay>;
  onDone: () => void;
}) {
  const { moment, caption, step, last, isPlaying } = replay;
  const when = new Date(moment!.at).toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
  return (
    <section className="replay" aria-label="Replay">
      <p>
        <strong>{caption}</strong>
        <span>
          <time dateTime={new Date(moment!.at).toISOString()}>{when}</time>,
          step {step + 1} of {last + 1}
        </span>
      </p>
      <div>
        <button
          onClick={replay.togglePlaying}
          aria-label={isPlaying ? "Pause" : "Play"}
          data-tip={isPlaying ? "Pause" : "Play"}
          data-key="Space"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path
              d={
                isPlaying ? "M4 3h3v10H4zM9 3h3v10H9z" : "M4.5 2.5l9 5.5-9 5.5z"
              }
            />
          </svg>
        </button>
        <input
          type="range"
          autoFocus
          aria-label="Step"
          aria-valuetext={`${caption}, ${when}`}
          min={0}
          max={last}
          value={step}
          onChange={(e) => replay.moveTo(Number(e.target.value))}
        />
        <button onClick={onDone} data-tip="Back to the map" data-key="Esc">
          Done
        </button>
      </div>
    </section>
  );
}
