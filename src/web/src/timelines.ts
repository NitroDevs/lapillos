import { useCallback, useEffect, useRef, useState } from "react";
import {
  fetchTimeline,
  type DatedEventView,
  type EraView,
  type TimelineView,
} from "./ai";
import { whenOf, type When } from "./eventDate";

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

/** What a journey dates, looked up as it opens and again whenever `look` is called, as an agent may date it meanwhile. */
export function useTimeline(journeyId: string, publicToken?: string) {
  const [timeline, setTimeline] = useState(NOTHING);
  const latest = useRef(0);
  const last = useRef("");
  const look = useCallback(() => {
    const asked = ++latest.current;
    fetchTimeline(journeyId, publicToken).then(
      (view: TimelineView) => {
        if (asked !== latest.current) return;
        // The same as before is not drawn again.
        const text = JSON.stringify(view);
        if (text === last.current) return;
        last.current = text;
        setTimeline({ events: read(view.events), eras: read(view.eras) });
      },
      // The map is whole without it. It is looked for again the next time.
      console.warn,
    );
  }, [journeyId, publicToken]);
  useEffect(() => {
    look();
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

/** The Events by the Era each starts in, both in the order of time. Where two share a year, the later has begun. */
export function byEra({ events, eras }: JourneyTimeline): EventGroup[] {
  const groups: EventGroup[] = [];
  for (const event of events) {
    const { start } = event.when;
    const era =
      eras.findLast((e) => e.when.start <= start && start < e.when.end) ?? null;
    const group = groups.at(-1);
    if (group && group.era === era) group.events.push(event);
    else groups.push({ era, events: [event] });
  }
  return groups;
}
