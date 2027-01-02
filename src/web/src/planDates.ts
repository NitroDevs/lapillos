import type { PlanDates, PlanProgress } from "./ai.ts";

/** Whether a Concept or the relationships are still to be written, which comes before finding dates. */
export const isWriting = (p: PlanProgress) =>
  !p.linked ||
  p.concepts.some((c) => c.state === "Pending" || c.state === "Writing");

/** Whether a step may still do something without the reader. */
export const hasMore = (p: PlanProgress) =>
  p.busy || isWriting(p) || !!p.dates?.more;

/** Whether only dates are left for the steps, those that failed and wait for the reader included. */
export const needsDates = (p: PlanProgress) =>
  !isWriting(p) && !!p.dates?.on && !p.dates.finished;

/** Whether the journey is written, and nothing is left for its Timeline either. */
export const isEnded = (p: PlanProgress) =>
  p.finished && (!p.dates?.on || p.dates.finished);

export const many = (n: number, one: string) =>
  `${n} ${n === 1 ? one : `${one}s`}`;

/** Whether looking for dates left something that only the reader can have tried again. */
export const hasFailedDates = (
  dates: Pick<PlanDates, "on" | "failed" | "erasProblem">,
) => dates.on && (dates.failed.length > 0 || dates.erasProblem !== null);

/** What became of a journey's dates, in a line, once no step has more to read. Null when there is nothing to say. */
export function datesOutcome(
  dates: Omit<PlanDates, "tried" | "total" | "more" | "finished">,
  /** What a Concept is called there. */
  concept = "Concept",
): string | null {
  const { on, failed, events, eras, withoutDates } = dates;
  if (on && failed.length > 0)
    return `${many(failed.length, concept)} couldn’t be read for dates, as the call to the model failed: ${failed.map((c) => c.name).join(", ")}.`;
  if (on && dates.erasProblem !== null)
    return "The Events are on the Timeline. Its Eras couldn’t be looked for.";
  // Turned off, the rest wasn't read, so nothing is said of what has no dates.
  if (events === 0)
    return on ? "No dates were found, so this journey has no Timeline." : null;
  const found = [many(events, "Event"), ...(eras ? [many(eras, "Era")] : [])];
  const are = events === 1 && !eras ? "is" : "are";
  const none =
    on && withoutDates > 0
      ? ` ${many(withoutDates, concept)} ${withoutDates === 1 ? "has" : "have"} no dates.`
      : "";
  return `${found.join(" and ")} ${are} on the Timeline.${none}`;
}
