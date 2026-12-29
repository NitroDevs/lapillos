import { useEffect, useRef, useState } from "react";
import {
  answerProposal,
  changePlan,
  ConceptError,
  dropPlan,
  fetchPlan,
  writeNext,
  writeAfresh,
  type PlanProgress,
} from "./ai";
import { failureOf } from "./citations";
import { money } from "./spending";

const STATES = {
  Pending: "Waiting",
  Writing: "Being written",
  Failed: "Couldn’t be written",
  Written: "Written",
  Gone: "No longer on the map",
};

/** Whether a step may still do something without the reader. */
const hasMore = (p: PlanProgress) =>
  p.busy || !p.linked || p.concepts.some((c) => c.state === "Pending");

/** Drives a plan the server keeps, one step at a time, so that any browser can go on with it. */
export function WriteJourney({
  id,
  onOpen,
  onClose,
}: {
  id: string;
  onOpen: (id: string) => void;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [progress, setProgress] = useState<PlanProgress | null>(null);
  const [running, setRunning] = useState(true);
  const [pausing, setPausing] = useState(false);
  const [error, setError] = useState("");
  const [threshold, setThreshold] = useState<string | null>(null);
  const stop = useRef(false);
  const retry = useRef(false);
  /** The Concept being written again, by its id. */
  const [again, setAgain] = useState<string | null>(null);

  useEffect(() => dialog.current?.showModal(), []);

  useEffect(() => {
    if (!running) return;
    const leaving = new AbortController();
    const { signal } = leaving;
    async function write() {
      let now = await fetchPlan(id);
      while (!signal.aborted) {
        setProgress(now);
        if (stop.current || now.stopped || !(retry.current || hasMore(now)))
          break;
        if (now.busy) {
          // Only reads while another request writes, as each step asked for counts toward the writing limit.
          await new Promise((r) => setTimeout(r, 2000));
          if (signal.aborted) return;
          now = await fetchPlan(id);
          if (now.busy) continue;
        }
        const again = retry.current;
        retry.current = false;
        now = await writeNext(id, again);
      }
    }
    void write()
      .catch((e) => {
        if (!signal.aborted)
          setError(
            e instanceof ConceptError ? e.message : "Writing was interrupted.",
          );
      })
      .finally(() => {
        if (signal.aborted) return;
        setRunning(false);
        setPausing(false);
      });
    return () => {
      leaving.abort();
    };
  }, [id, running]);

  /** Does one thing beside the writing, and says what went wrong. */
  async function change(act: () => Promise<PlanProgress | void>) {
    setError("");
    try {
      const now = await act();
      if (now) setProgress(now);
      return true;
    } catch (e) {
      setError(
        e instanceof ConceptError ? e.message : "That couldn’t be saved.",
      );
      return false;
    }
  }

  /** The text it has stays until the new one is whole, and is kept as an earlier Version. */
  async function writeAgain(conceptId: string) {
    setAgain(conceptId);
    await change(async () => {
      const events = writeAfresh(id, conceptId, new AbortController().signal);
      // Only the end matters here, as the card shows the text.
      while (!(await events.next()).done);
      return fetchPlan(id);
    });
    setAgain(null);
  }

  async function resume(again: boolean) {
    if (!progress) return;
    const stopAt =
      threshold === null
        ? progress.stopAt
        : threshold
          ? Number(threshold)
          : null;
    if (
      stopAt !== progress.stopAt &&
      !(await change(() => changePlan(id, progress.detailed, stopAt)))
    )
      return;
    stop.current = false;
    retry.current = again;
    setError("");
    setRunning(true);
  }

  const written =
    progress?.concepts.filter((c) => c.state === "Written").length ?? 0;
  const total = progress?.concepts.length ?? 0;
  const failed = progress?.concepts.some((c) => c.state === "Failed") ?? false;
  const without =
    progress?.concepts.filter((c) => c.without.length > 0).length ?? 0;
  const more = progress !== null && hasMore(progress);
  const active = running
    ? progress?.concepts.find(
        (c) => c.state === "Writing" || c.state === "Pending",
      )
    : undefined;

  return (
    <dialog
      className="dialog plan-journey"
      aria-labelledby="writing-title"
      ref={dialog}
      onCancel={onClose}
    >
      <h2 id="writing-title">
        {running
          ? "Writing your journey"
          : progress?.finished
            ? "Journey written"
            : more || !progress
              ? "Writing paused"
              : "Journey written, with gaps"}
      </h2>
      <progress
        aria-label="Concepts written"
        max={total || 1}
        value={written}
      />
      <p role="status">
        {written} of {total} Concepts written
        {pausing
          ? " · Pausing after this step"
          : active
            ? ` · ${active.name}`
            : running && progress && !progress.linked && total === written
              ? " · Looking for relationships"
              : ""}
      </p>
      {(error || (!running && progress?.stopped)) && (
        <p role="alert">{error || progress?.stopped}</p>
      )}
      {progress && (
        <>
          {!running && without > 0 && (
            <p>
              {without === 1 ? "1 Concept was" : `${without} Concepts were`}{" "}
              written without a Source that didn’t answer, so{" "}
              {without === 1 ? "it has" : "they have"} less to go by. Writing
              one again may cost money, and keeps the text it had.
            </p>
          )}
          <details
            className="plan-progress"
            open={!running && (failed || without > 0)}
          >
            <summary>Progress by Concept</summary>
            <ul>
              {progress.concepts.map((c) => (
                <li key={c.name} data-state={c.state}>
                  <strong>{c.name}</strong> · {STATES[c.state]}
                  {c.problem && <small>{c.problem}</small>}
                  {c.without.length > 0 && (
                    <small>
                      {c.without
                        .map((s) => failureOf(s.sourceId, s.use))
                        .join(", ")}
                    </small>
                  )}
                  {!running && c.id && c.without.length > 0 && (
                    <button
                      type="button"
                      className="button small"
                      disabled={again !== null}
                      onClick={() => void writeAgain(c.id!)}
                    >
                      {again === c.id
                        ? `Writing ${c.name} again…`
                        : `Write ${c.name} again`}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </details>
          {!running && progress.missing.length > 0 && (
            <p>Not covered yet: {progress.missing.join(", ")}</p>
          )}
          {!running && progress.linked && progress.gaps.length > 0 && (
            <p>
              Steps not joined yet:{" "}
              {progress.gaps.map((g) => `${g.from} to ${g.to}`).join(", ")}
            </p>
          )}
          {!running && progress.proposals.length > 0 && (
            <section>
              <h3>Worth a Concept of its own?</h3>
              <ul>
                {progress.proposals.map((p) => (
                  <li key={p.name}>
                    <strong>{p.name}</strong> · {p.why}
                    <small>
                      Under {p.parent}, {p.label} {p.other}
                    </small>
                    <div className="writing-actions">
                      <button
                        className="button small"
                        onClick={() =>
                          void change(() => answerProposal(id, p.name, true))
                        }
                      >
                        Add {p.name}
                      </button>
                      <button
                        className="button small"
                        onClick={() =>
                          void change(() => answerProposal(id, p.name, false))
                        }
                      >
                        Leave out {p.name}
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            </section>
          )}
          <p>
            Spent on this journey:{" "}
            {progress.spent === null ? "unknown" : money(progress.spent)}.
            Cross-links: {progress.crossLinks} of at most{" "}
            {progress.maxCrossLinks}.
          </p>
          {!running && !progress.finished && (
            <label>
              Pause at USD (optional)
              <input
                type="number"
                min="0.01"
                step="0.01"
                value={threshold ?? progress.stopAt?.toString() ?? ""}
                onChange={(e) => setThreshold(e.target.value)}
                placeholder="No threshold"
              />
            </label>
          )}
          {!progress.finished && (
            <p>
              The map and the plan are saved. Closing pauses after the current
              Concept. Resume from the start page, in any browser.
            </p>
          )}
        </>
      )}
      <div className="writing-actions">
        {running ? (
          <button
            className="button"
            disabled={pausing}
            onClick={() => {
              stop.current = true;
              setPausing(true);
            }}
          >
            Pause
          </button>
        ) : (
          <button
            className="button primary"
            onClick={() => {
              onClose();
              onOpen(id);
            }}
          >
            Open journey
          </button>
        )}
        {!running && (more || !progress) && (
          <button
            className="button"
            disabled={!!threshold && !(Number(threshold) >= 0.01)}
            onClick={() => void resume(false)}
          >
            Resume
          </button>
        )}
        {!running &&
          progress &&
          (failed || (progress.linked && progress.gaps.length > 0)) && (
            <button className="button" onClick={() => void resume(true)}>
              Try again
            </button>
          )}
        <button className="button" onClick={onClose}>
          Close
        </button>
        {!running && progress && !progress.finished && (
          <button
            className="button"
            onClick={() =>
              void change(() => dropPlan(id)).then((ok) => ok && onClose())
            }
          >
            Stop and keep map
          </button>
        )}
      </div>
    </dialog>
  );
}
