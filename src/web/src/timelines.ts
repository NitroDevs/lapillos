import { useCallback, useEffect, useRef, useState } from "react";
import {
  fetchTimeline,
  type DatedEventView,
  type EraView,
  type TimelineView,
} from "./ai.ts";
import { whenOf, type When } from "./eventDate.ts";

export type DatedEvent = DatedEventView & { when: When };
export type Era = EraView & { when: When };

/** What a journey dates, in the order of time. Empty for most journeys. */
export interface JourneyTimeline {
  events: DatedEvent[];
  eras: Era[];
}

/** With each date read. One that can't be, from a newer server, is left out. */
const read = <T extends { date: string }>(dated: T[]) =>
  dated.flatMap((d) => {
    const when = whenOf(d.date);
    return when ? [{ ...d, when }] : [];
  });
const NOTHING: JourneyTimeline = { events: [], eras: [] };

/** What a journey dates, read. When it is all within a year, the short words for a date are the whole of it. */
export function readTimeline(view: TimelineView): JourneyTimeline {
  const [events, eras] = [read(view.events), read(view.eras)];
  const all = [...events, ...eras].map((d) => d.when);
  const isShort =
    Math.max(...all.map((w) => w.end)) - Math.min(...all.map((w) => w.start)) <
    1;
  const named = <T extends { when: When }>(dated: T[]) =>
    isShort
      ? dated.map((d) => ({ ...d, when: { ...d.when, years: d.when.text } }))
      : dated;
  return { events: named(events), eras: named(eras) };
}

/** What a journey dates, looked up as it opens and again whenever `look` is called, as an agent may date it meanwhile. */
export function useTimeline(journeyId: string, publicToken?: string) {
  const [timeline, setTimeline] = useState(NOTHING);
  const latest = useRef(0);
  const last = useRef("");
  /** Answers whether it could be looked up. */
  const look = useCallback((): Promise<boolean> => {
    const asked = ++latest.current;
    return fetchTimeline(journeyId, publicToken).then(
      (view: TimelineView) => {
        if (asked !== latest.current) return true;
        // The same as before is not drawn again.
        const text = JSON.stringify(view);
        if (text === last.current) return true;
        last.current = text;
        setTimeline(readTimeline(view));
        return true;
      },
      // The map is whole without it. It is looked for again the next time.
      (error: unknown) => {
        console.warn(error);
        return false;
      },
    );
  }, [journeyId, publicToken]);
  useEffect(() => {
    void look();
    // An answer that comes after leaving is dropped.
    const asked = latest;
    return () => {
      asked.current++;
    };
  }, [look]);
  return { timeline, look };
}

/** Events that follow each other within one Era, or outside them all. */
export interface EventGroup {
  era: Era | null;
  events: DatedEvent[];
}

/** Whether something that starts then does so in the Era. An Era's last day is part of it. */
const isDuring = (start: number, { when }: Era) =>
  when.start <= start &&
  (start < when.end || (when.endsOnDay && start === when.end));

/** The Events by the Era each starts in, both in the order of time. Where two share a year or a day, the later has begun. */
export function byEra({ events, eras }: JourneyTimeline): EventGroup[] {
  const groups: EventGroup[] = [];
  for (const event of events) {
    const { start } = event.when;
    const era = eras.findLast((e) => isDuring(start, e)) ?? null;
    const group = groups.at(-1);
    if (group && group.era === era) group.events.push(event);
    else groups.push({ era, events: [event] });
  }
  return groups;
}

/**
 * The Concepts with an Event during each Era, by the Era's id: one that starts in it, as `byEra` says, or that was under
 * way as it began, as a term can be. Two Eras can share a year, whose Events are only the later one's. What fell
 * somewhere within a decade was not under way all through it.
 */
export function conceptsByEra(timeline: JourneyTimeline) {
  const during = new Map(
    timeline.eras.map(({ id, when }) => [
      id,
      new Set(
        timeline.events
          .filter(
            (e) =>
              e.when.kind === "stretch" &&
              e.when.start < when.start &&
              e.when.end > when.start,
          )
          .map((e) => e.conceptId),
      ),
    ]),
  );
  for (const { era, events } of byEra(timeline))
    for (const e of events) if (era) during.get(era.id)!.add(e.conceptId);
  return during;
}
