import { useEffect, useId, useRef, useState } from "react";
import {
  hasToRead,
  isAtThreshold,
  planDatesCost,
  toReadLine,
  type useFindDates,
} from "./findingDates";
import { datesOutcome, hasFailedDates, many } from "./planDates";

/** Finding dates with the in-app model: what it costs before it starts, how far it is, and what became of it. */
export function FindDates({
  dates,
}: {
  dates: ReturnType<typeof useFindDates>;
}) {
  const { view, phase, problem, plan, revise, toFocus } = dates;
  const about = useId();
  /** Where to pause, as the reader typed it. */
  const [threshold, setThreshold] = useState<string | null>(null);
  const panel = useRef<HTMLElement>(null);
  useEffect(() => {
    // Only for a press: it is drawn anew as the reader goes between the map and the Timeline.
    if (phase !== "asking" || !toFocus.current) return;
    toFocus.current = false;
    panel.current?.focus({ preventScroll: true });
  }, [phase, toFocus]);
  if (phase === "closed") return null;

  /** What was pressed goes with what it changes, so the keyboard stays with the panel. */
  const then = (act: () => unknown) => () => {
    panel.current?.focus({ preventScroll: true });
    void act();
  };
  const giveFocusBack = () => {
    const button = document.querySelector<HTMLElement>(".find-dates-button");
    button?.focus();
    // Hidden among a small screen's options, it can't have the focus.
    if (document.activeElement !== button)
      document.querySelector<HTMLElement>(".map-options > button")?.focus();
  };
  const close = () => {
    dates.close();
    giveFocusBack();
  };

  const asking = phase === "asking" && view !== null;
  const waits = asking && view.agentAsked;
  const isWriting = asking && !waits && view.writing;
  const canStart = asking && !waits && hasToRead(view, revise);
  const asksAboutEras = asking && !waits && view.toRead.erasToAsk > 0;
  const progress = view?.progress;
  const isPaused = !!view?.underway && phase !== "running";
  const paused =
    isPaused && progress
      ? `Paused after ${progress.done} of ${many(progress.of, "topic")}.`
      : "";
  const isHeld = phase === "ended" && isPaused && !!plan && isAtThreshold(plan);
  const typed = threshold ?? plan?.stopAt?.toString() ?? "";
  const badThreshold = isHeld && !!typed && !(Number(typed) >= 0.01);
  const ended =
    phase === "ended" && view && !view.underway && !problem
      ? { ...view, on: true, withoutDates: 0 }
      : null;

  const status = () => {
    if (!view) return "";
    if (phase === "running")
      return !progress
        ? "Finding dates…"
        : progress.done < progress.of
          ? `Finding dates… ${progress.done} of ${many(progress.of, "topic")}.`
          : "Looking at the Eras…";
    if (ended)
      return `${datesOutcome(ended, "topic")}${hasFailedDates(ended) ? " Find dates tries again." : ""}`;
    if (phase === "ended") return paused;
    if (waits)
      return "An agent has been asked to find this journey’s dates. Wait until it is done, or cancel that.";
    const start = [
      isWriting && "This journey’s plan is still being written.",
      paused,
    ];
    const what = canStart
      ? `${isWriting ? "Written so far: " : ""}${toReadLine(view, revise)}.`
      : isWriting
        ? "Nothing new is written yet."
        : asksAboutEras
          ? "No topic has anything new to read."
          : "Dates are up to date.";
    return [...start, what].filter(Boolean).join(" ");
  };

  return (
    <section
      ref={panel}
      className="agent-asks dates-panel"
      aria-label="Dates"
      aria-describedby={about}
      tabIndex={-1}
    >
      <p role="status" id={about}>
        <strong>Find dates</strong> {status()}
        {phase === "running" && dates.pausing && " Pausing after this step."}
      </p>
      {phase === "running" && progress && progress.of > 0 && (
        <progress
          aria-label="Topics looked through"
          value={progress.done}
          max={progress.of}
        />
      )}
      {problem && <p role="alert">{problem}</p>}
      {isHeld && (
        <label className="threshold">
          Pause at USD (optional)
          <input
            type="number"
            min="0.01"
            step="0.01"
            value={typed}
            onChange={(e) => setThreshold(e.target.value)}
            placeholder="No threshold"
          />
        </label>
      )}
      {asksAboutEras && (
        <label className="check">
          <input
            type="checkbox"
            checked={revise}
            onChange={(e) => dates.setRevise(e.target.checked)}
          />
          <span>
            Also revise the {many(view.toRead.erasToAsk, "Era")} your agent made
            <small>
              Or that came with a file. They stay as they are otherwise.
            </small>
          </span>
        </label>
      )}
      {isWriting && plan && (
        <p>
          The plan can go on first, and look for dates once all of it is
          written. The dates then add {planDatesCost(view, plan)}.
        </p>
      )}
      <div className="row-buttons">
        {phase === "running" ? (
          <button
            className="button small"
            disabled={dates.pausing}
            onClick={then(dates.pause)}
          >
            Pause
          </button>
        ) : (
          <>
            {isWriting && plan && (
              <button className="button small" onClick={then(dates.planFirst)}>
                Go on with the plan
              </button>
            )}
            {asking && !waits && (canStart || asksAboutEras) && (
              <button
                className="button primary small"
                disabled={!canStart}
                onClick={then(dates.start)}
              >
                {isWriting
                  ? "Date what is written"
                  : isPaused
                    ? "Go on"
                    : "Find dates"}
              </button>
            )}
            {phase === "ended" && isPaused && (
              <button
                className="button primary small"
                disabled={badThreshold}
                onClick={then(() =>
                  isHeld
                    ? dates.goOnPast(typed ? Number(typed) : null)
                    : dates.press(),
                )}
              >
                Go on
              </button>
            )}
            {isPaused && (
              <button
                className="button small"
                data-tip="Keeps the dates found so far"
                onClick={then(async () => {
                  if (await dates.giveUp()) giveFocusBack();
                })}
              >
                Stop here
              </button>
            )}
            <button className="button small" onClick={close}>
              {canStart || asksAboutEras || isWriting ? "Cancel" : "Close"}
            </button>
          </>
        )}
      </div>
    </section>
  );
}
