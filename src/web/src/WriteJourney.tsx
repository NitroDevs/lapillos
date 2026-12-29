import { useEffect, useRef, useState } from "react";
import { ConceptError, fetchJourney, writePlannedConcept } from "./ai";
import { money } from "./spending";

export interface JourneyRun {
  id: string;
  ids: string[];
  maxCrossLinks: number;
  detailed: boolean;
  stopAt: number | null;
}

// Keep only the queue and its limits in this tab. The server owns the map and completion state.
const storageKey = "lapillos.plannedJourney";
export function rememberRun(run: JourneyRun | null) {
  try {
    if (run) sessionStorage.setItem(storageKey, JSON.stringify(run));
    else sessionStorage.removeItem(storageKey);
  } catch {
    // Storage may be disabled. Keep writing from React state rather than creating a second map.
  }
}

export function savedRun(): JourneyRun | null {
  try {
    const saved = sessionStorage.getItem(storageKey);
    return saved ? (JSON.parse(saved) as JourneyRun) : null;
  } catch {
    return null;
  }
}

export function WriteJourney({
  run,
  onOpen,
  onChange,
  onClose,
}: {
  run: JourneyRun;
  onOpen: (id: string) => void;
  onChange: (updated: JourneyRun) => void;
  onClose: (keep: boolean) => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [progress, setProgress] = useState(0);
  const [active, setActive] = useState("");
  const [paused, setPaused] = useState(false);
  const [done, setDone] = useState(false);
  const [error, setError] = useState("");
  const [attempt, setAttempt] = useState(0);
  const [threshold, setThreshold] = useState(run.stopAt?.toString() ?? "");
  const stop = useRef(false);

  useEffect(() => {
    dialog.current?.showModal();
    let left = false;
    async function write() {
      const journey = await fetchJourney(run.id);
      if (left) return;
      if (journey.access !== "owner")
        throw new ConceptError("Only the owner can resume this plan.");
      const concepts = new Map(journey.concepts.map((c) => [c.id, c]));
      let count = 0;
      for (const id of run.ids) {
        if (left) return;
        const c = concepts.get(id);
        if (!c)
          throw new ConceptError(
            "The planned map has changed. Open the journey to review it.",
          );
        if (c.status !== "Reading") {
          if (stop.current) {
            setPaused(true);
            return;
          }
          setActive(c.name);
          await writePlannedConcept(
            run.id,
            id,
            run.maxCrossLinks,
            run.detailed,
            run.stopAt,
          );
          if (left) return;
        }
        setProgress(++count);
      }
      const final = await fetchJourney(run.id);
      if (left) return;
      if (
        !run.ids.every((id) =>
          final.concepts.some((c) => c.id === id && c.status === "Reading"),
        )
      ) {
        throw new ConceptError("Some planned Concepts are still unfinished.");
      }
      rememberRun(null);
      setDone(true);
    }
    void write().catch((e) => {
      if (left) return;
      setError(
        e instanceof ConceptError ? e.message : "Writing was interrupted.",
      );
      setPaused(true);
    });
    return () => {
      left = true;
    };
  }, [run, attempt]);

  function close(keep: boolean) {
    if (!keep) rememberRun(null);
    onClose(keep);
  }

  return (
    <dialog
      className="dialog plan-journey"
      aria-labelledby="writing-title"
      ref={dialog}
      onCancel={() => close(!done)}
    >
      <h2 id="writing-title">
        {done
          ? "Journey written"
          : paused
            ? "Writing paused"
            : "Writing your journey"}
      </h2>
      <progress
        aria-label="Concepts written"
        max={run.ids.length}
        value={progress}
      />
      <p role="status">
        {progress} of {run.ids.length} Concepts written
        {!paused && !done && active ? ` · ${active}` : ""}
      </p>
      {error && <p role="alert">{error}</p>}
      {paused && (
        <label>
          Pause at USD (optional)
          <input
            type="number"
            min="0.01"
            step="0.01"
            value={threshold}
            onChange={(e) => setThreshold(e.target.value)}
            placeholder="No threshold"
          />
        </label>
      )}
      {!done && (
        <p>
          The map is saved in your Library. Closing pauses after the current
          Concept. Resume from the start page in this tab.
          {run.stopAt !== null ? ` Pause threshold ${money(run.stopAt)}.` : ""}
        </p>
      )}
      <div className="writing-actions">
        {done || paused ? (
          <button
            className="button primary"
            onClick={() => {
              close(!done);
              onOpen(run.id);
            }}
          >
            Open journey
          </button>
        ) : (
          <button
            className="button"
            onClick={() => {
              stop.current = true;
              setActive("Pausing after this Concept");
            }}
          >
            Pause
          </button>
        )}
        {paused && (
          <button
            className="button"
            disabled={threshold !== "" && !(Number(threshold) >= 0.01)}
            onClick={() => {
              const updated = {
                ...run,
                stopAt: threshold ? Number(threshold) : null,
              };
              rememberRun(updated);
              onChange(updated);
              stop.current = false;
              setPaused(false);
              setError("");
              setActive("");
              setAttempt((a) => a + 1);
            }}
          >
            Resume
          </button>
        )}
        <button className="button" onClick={() => close(!done)}>
          Close
        </button>
        {paused && (
          <button className="button" onClick={() => close(false)}>
            Stop and keep map
          </button>
        )}
      </div>
    </dialog>
  );
}
