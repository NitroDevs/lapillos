import type { PlanDates } from "./ai";

const many = (n: number, one: string) => `${n} ${n === 1 ? one : `${one}s`}`;

/** Whether looking for dates left something that only the reader can have tried again. */
export const hasFailedDates = (dates: PlanDates) =>
  dates.on && (dates.failed.length > 0 || dates.erasProblem !== null);

/** What became of a planned journey's dates, in a line, once no step has more to read. Null when there is nothing to say. */
export function datesOutcome(dates: PlanDates): string | null {
  const { on, failed, events, eras, withoutDates } = dates;
  if (on && failed.length > 0)
    return `${many(failed.length, "Concept")} couldn’t be read for dates, as the call to the model failed: ${failed.map((c) => c.name).join(", ")}.`;
  if (on && dates.erasProblem !== null)
    return "The Events are on the Timeline. Its Eras couldn’t be looked for.";
  // Turned off, the rest wasn't read, so nothing is said of what has no dates.
  if (events === 0)
    return on ? "No dates were found, so this journey has no Timeline." : null;
  const found = [many(events, "Event"), ...(eras ? [many(eras, "Era")] : [])];
  const are = events === 1 && !eras ? "is" : "are";
  const none =
    on && withoutDates > 0
      ? ` ${many(withoutDates, "Concept")} ${withoutDates === 1 ? "has" : "have"} no dates.`
      : "";
  return `${found.join(" and ")} ${are} on the Timeline.${none}`;
}
