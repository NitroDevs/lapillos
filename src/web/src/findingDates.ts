import { useCallback, useEffect, useRef, useState } from "react";
import {
  changePlan,
  ConceptError,
  fetchDates,
  fetchPlan,
  findNextDates,
  giveUpDates,
  pressDates,
  type DatesView,
  type PlanProgress,
} from "./ai.ts";
import { many } from "./planDates.ts";
import { datingTokens, readingTokens, roughly } from "./spending.ts";

// Find dates answered by the in-app model (docs/adr/0049). The server keeps a press, and does a step each time it is asked.

/** How often to ask after a step that another tab asked for. */
const BUSY_EVERY = 2000;

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/** The button's words. The number is of topics with something to read. */
export const datesLabel = (view: DatesView | null) =>
  view?.toRead.concepts
    ? `Find dates (${view.toRead.concepts} new)`
    : "Find dates";

/** Whether the Eras are looked at in the end. Where an agent or a file gave some, that is the reader's to say. */
export const looksAtEras = ({ toRead }: DatesView, revise: boolean) =>
  toRead.erasToAsk > 0 ? revise : toRead.eras;

/** Whether a press would do anything. */
export const hasToRead = (view: DatesView, revise: boolean) =>
  view.toRead.concepts > 0 || looksAtEras(view, revise);

const costOf = (
  price: DatesView["price"],
  { input, output }: { input: number; output: number },
) => {
  if (!price) return "at a cost that isn’t known";
  const dollars = (price.input * input + price.output * output) / 1e6;
  return dollars < 0.01 ? roughly(dollars) : `about ${roughly(dollars)}`;
};

/** What a press would read and about what that costs, such as "4 topics with new text, then the Eras, about $0.04". */
export function toReadLine(view: DatesView, revise: boolean): string {
  const { toRead } = view;
  const eras = looksAtEras(view, revise);
  const topics =
    toRead.concepts > 0 &&
    `${many(toRead.concepts, "topic")} ${toRead.withNewText === toRead.concepts ? "with new text" : "to read"}`;
  const what = [
    topics,
    eras && (topics ? "then the Eras" : "The Eras to revise"),
  ];
  return [
    ...what.filter(Boolean),
    costOf(
      view.price,
      readingTokens(
        { ...toRead, calls: toRead.calls + (eras ? 1 : 0) },
        view.concepts,
      ),
    ),
  ].join(", ");
}

/** About what the dates add to a plan that is still being written. */
export const planDatesCost = (
  view: DatesView,
  plan: Pick<PlanProgress, "concepts" | "detailed">,
) => costOf(view.price, datingTokens(plan.concepts.length, plan.detailed));

/** What the reader has agreed to have read. */
export interface Agreed {
  characters: number;
  calls: number;
  eras: boolean;
}

export const agreedTo = (view: DatesView, revise: boolean): Agreed => ({
  characters: view.toRead.characters,
  calls: view.toRead.calls,
  eras: looksAtEras(view, revise),
});

/** What is left of it after a step. What was explored meanwhile isn't part of it. */
export const leftOf = (agreed: Agreed, { toRead }: DatesView): Agreed => ({
  ...agreed,
  characters: Math.min(agreed.characters, toRead.characters),
  calls: Math.min(agreed.calls, toRead.calls),
});

/** Whether going on would read more than that, so that the cost is to be shown again. */
export const hasGrown = (agreed: Agreed, view: DatesView) =>
  view.toRead.characters > agreed.characters ||
  // What failed is tried again in a call for each topic.
  view.toRead.calls > agreed.calls ||
  (looksAtEras(view, view.revisesEras) && !agreed.eras);

/**
 * Find dates with the in-app model, for the journey's owner. Who can only edit sees what is new.
 * @param isEditor Whether the reader may edit the journey now.
 * @param changes Goes up whenever text was written, as there may be more to read.
 * @param dated What the journey dates now. Events corrected by hand call for a look at the Eras.
 * @param onFound Told after each step, to show what it found.
 * @param onPlan Told when the plan is to go on first, with dates after.
 */
export function useFindDates({
  journeyId,
  isEditor,
  changes,
  dated,
  onFound,
  onPlan,
}: {
  journeyId: string;
  isEditor: boolean;
  changes: number;
  dated: unknown;
  onFound: () => void;
  onPlan: () => void;
}) {
  const [view, setView] = useState<DatesView | null>(null);
  /** "asking" shows what there is to read and its cost. "ended" says how it went, or that it paused. */
  const [phase, setPhase] = useState<"closed" | "asking" | "running" | "ended">(
    "closed",
  );
  const [pausing, setPausing] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  /** The box for the Eras, once the reader touched it. */
  const [chosen, setChosen] = useState<boolean | null>(null);
  /** The plan still being written, for what its dates would cost. */
  const [plan, setPlan] = useState<PlanProgress | null>(null);
  const isRunning = useRef(false);
  const stop = useRef(false);
  const gone = useRef(false);
  const agreed = useRef<Agreed | null>(null);
  /** The number of the last answer asked for: an older one says nothing new. */
  const latest = useRef(0);
  const found = useRef(onFound);
  found.current = onFound;

  useEffect(() => {
    gone.current = false;
    return () => {
      gone.current = true;
    };
  }, []);

  const look = useCallback(async () => {
    const asked = ++latest.current;
    const now = await fetchDates(journeyId);
    if (asked === latest.current) setView(now);
    return now;
  }, [journeyId]);
  const running = phase === "running";
  useEffect(() => {
    if (isEditor && !running) void look().catch(console.warn);
  }, [isEditor, running, changes, dated, look]);

  const run = useCallback(
    async (reviseEras?: boolean) => {
      if (isRunning.current) return;
      isRunning.current = true;
      stop.current = false;
      setPausing(false);
      setProblem(null);
      setPhase("running");
      try {
        let now = await pressDates(journeyId, reviseEras);
        while (!gone.current) {
          latest.current++;
          setView(now);
          found.current();
          agreed.current =
            now.underway && agreed.current ? leftOf(agreed.current, now) : null;
          if (now.stopped) setProblem(now.stopped);
          if (
            stop.current ||
            now.stopped ||
            !now.underway ||
            !(now.more || now.busy)
          )
            break;
          if (now.busy) {
            // Only looks while another request reads, as each step asked for counts toward the writing limit.
            await new Promise((r) => setTimeout(r, BUSY_EVERY));
            if (gone.current) return;
            now = await fetchDates(journeyId);
          } else now = await findNextDates(journeyId);
        }
      } catch (e) {
        setProblem(messageOf(e));
        // The step may have been done all the same.
        found.current();
      } finally {
        isRunning.current = false;
        setPausing(false);
        setPhase("ended");
      }
    },
    [journeyId],
  );

  /** Shows the cost, or goes on at once where the reader agreed to it before the pause and there is no more to read. */
  const press = useCallback(async () => {
    if (isRunning.current) return;
    setProblem(null);
    setChosen(null);
    setPlan(null);
    try {
      const now = await look();
      if (
        now.underway &&
        !now.writing &&
        !now.agentAsked &&
        agreed.current &&
        !hasGrown(agreed.current, now)
      )
        return await run();
      if (now.writing) setPlan(await fetchPlan(journeyId));
    } catch (e) {
      setProblem(messageOf(e));
    }
    setPhase("asking");
  }, [journeyId, look, run]);

  const revise = chosen ?? view?.revisesEras ?? false;
  const close = useCallback(() => {
    if (!isRunning.current) setPhase("closed");
  }, []);

  return {
    view,
    phase,
    pausing,
    problem,
    plan,
    /** Whether the Eras of an agent or a file are to be revised too. */
    revise,
    setRevise: setChosen,
    look,
    press,
    close,
    /** The reader has seen the cost. */
    start: () => {
      if (!view) return;
      agreed.current = agreedTo(view, revise);
      void run(view.toRead.erasToAsk > 0 ? revise : undefined);
    },
    pause: () => {
      stop.current = true;
      setPausing(true);
    },
    giveUp: async () => {
      setProblem(null);
      try {
        await giveUpDates(journeyId);
        agreed.current = null;
        setPhase("closed");
        await look().catch(console.warn);
      } catch (e) {
        setProblem(messageOf(e));
      }
    },
    /** Has the plan look for dates once all of it is written, and goes on with it. */
    planFirst: async () => {
      if (!plan) return;
      setProblem(null);
      try {
        await changePlan(journeyId, plan.detailed, plan.stopAt, true);
        setPhase("closed");
        onPlan();
      } catch (e) {
        setProblem(messageOf(e));
      }
    },
  };
}
