import { useCallback, useEffect, useRef, useState } from "react";
import {
  askAgent,
  askBridge,
  askDates,
  askToWriteBridge,
  cancelAsk,
  ConceptError,
  fetchAsks,
  fetchMcpStatus,
  nameOwners,
  RefusedError,
  SignInExpiredError,
  type AskView,
  type Details,
  type ConceptView,
} from "./ai.ts";

// Explore left to the reader's own agent over MCP (docs/explore-with-your-own-agent.md).

const WITH_AGENT_KEY = "lapillos.exploreWithAgent";
/** How often to ask after the agent while something waits for it, and while nothing does. */
const ASKED_EVERY = 2000;
const IDLE_EVERY = 10_000;
/** How soon to ask the server again whether it has this on, when it didn't answer, and at most how late. */
const ASK_AGAIN = 2000;
const ASK_AGAIN_MOST = 30_000;

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

const wasWithAgent = () => {
  try {
    return localStorage.getItem(WITH_AGENT_KEY) === "true";
  } catch {
    return false;
  }
};

export const isOpenAsk = (ask: AskView) =>
  ask.state === "waiting" || ask.state === "taken";

/** What asking answers when the Section or words lead to a topic already, so that no agent is needed. */
export const ALREADY_TOPIC = "alreadyTopic";

/** The Concept whose card an ask belongs to: the one that was pressed. */
export const askedAt = (ask: AskView) =>
  ask.kind === "dates" || ask.kind === "bridge" || ask.kind === "writeBridge"
    ? undefined
    : ask.conceptIds[0];

export function askName(ask: AskView, name: string) {
  switch (ask.kind) {
    case "dates":
      return "Find dates";
    case "bridge":
      return `Bridge ${name}`;
    case "writeBridge":
      return `Write the bridge ${name}`;
    case "tellMeMore":
      return `${name} · Tell me more`;
    case "moreTopics":
      return `${name} · More topics`;
    case "question":
      return `${name} · ${ask.question}`;
    case "highlight":
      return `${name} · “${ask.highlight}”`;
    case "ownTopic":
      return `${name} · A topic from its text`;
    case "refresh":
      return `${name} · Write afresh`;
    case "tieTogether":
      return `${name} · Its new links`;
    default:
      return name;
  }
}

/** The Concepts whose first text an ask has the agent write. */
export const exploredBy = (ask: AskView): string[] =>
  ask.kind === "explore" || ask.kind === "writeBridge"
    ? ask.conceptIds
    : ask.topicId
      ? [ask.topicId]
      : [];

/** What each topic an open ask has the agent write says of it: a Bridge's are written one after another. */
export function askedTopics(
  ask: AskView,
  hasText: (conceptId: string) => boolean,
): [string, string][] {
  if (ask.kind !== "writeBridge")
    return exploredBy(ask).map((id) => [id, askLine(ask)]);
  return exploredBy(ask)
    .filter((id) => !hasText(id))
    .map((id, i) => [
      id,
      ask.state === "taken" && i > 0
        ? "Your agent writes it after the one before."
        : askLine({ ...ask, progress: null }),
    ]);
}

/** What is said of an ask, after the topic's name. */
export function askLine(ask: AskView): string {
  const agent = ask.by ?? "Your agent";
  const dates = ask.kind === "dates";
  const bridge = ask.kind === "bridge";
  switch (ask.state) {
    case "waiting":
      return "Waiting for your agent…";
    case "taken":
      return [
        dates
          ? `${agent} is finding dates…`
          : bridge
            ? `${agent} is looking for a way…`
            : `${agent} is writing…`,
        ask.progress && `${ask.progress.done} of ${ask.progress.of}.`,
        ask.note,
      ]
        .filter(Boolean)
        .join(" ");
    case "done":
      return (
        ask.note ??
        (dates
          ? `${agent} finished looking for dates.`
          : bridge
            ? `${agent} built it.`
            : `${agent} wrote it.`)
      );
    case "declined":
    case "failed":
      if (dates)
        return `${agent} couldn’t finish looking for dates. ${ask.note ?? ""}`.trim();
      if (bridge)
        return `${ask.state === "declined" ? `${agent} found no way.` : `${agent} couldn’t build it.`} ${ask.note ?? ""}`.trim();
      return `${agent} didn’t write ${ask.kind === "writeBridge" ? "all of it" : "it"}. ${ask.note ?? ""}`.trim();
    case "cancelled":
      return "Cancelled.";
    case "expired":
      return "No agent took it within an hour.";
  }
}

/** The Concept that exploring one leads to: itself, or the explored one that has its name already. */
export function exploreTarget(
  concepts: Record<string, ConceptView | undefined>,
  id: string,
): string {
  const concept = concepts[id];
  // One just made isn't on the map yet.
  if (concept?.status !== "Unexplored") return id;
  return (
    nameOwners(Object.values(concepts).filter((c) => !!c))(concept.name)?.id ??
    id
  );
}

/**
 * The reader's asks to their own agent on this journey, kept up to date.
 * @param canAsk Whether the reader may add to the journey at all.
 * @param onDates Refresh the Timeline even between progress reports.
 * @param onChanged Told when an ask moved on, as the agent may have written something.
 */
export function useAgentAsks(
  journeyId: string,
  canAsk: boolean,
  onChanged: () => void,
  onDates: () => void,
) {
  /** Whether the server has it on. Null until it says, which only a reader who chose their agent waits for. */
  const [offered, setOffered] = useState<boolean | null>(null);
  const [chosen, setChosen] = useState(wasWithAgent);
  const [listening, setListening] = useState(false);
  /** An agent of theirs is writing something, on this journey or another. */
  const [isAtWork, setIsAtWork] = useState(false);
  const [asks, setAsks] = useState<AskView[]>([]);
  const [error, setError] = useState<string | null>(null);
  const changed = useRef(onChanged);
  changed.current = onChanged;
  const known = useRef<string | null>(null);
  /** The number of the last look, and of the latest one whose answer was taken in: an older answer says nothing new. */
  const looks = useRef({ asked: 0, seen: 0 });

  useEffect(() => {
    if (!canAsk || offered !== null) return;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let gone = false;
    const find = (wait: number) =>
      fetchMcpStatus().then(
        (mcp) => gone || setOffered(!!mcp.asks),
        // Not taken for a no: Explore would go to the in-app model, which the reader chose against.
        (e: unknown) => {
          if (gone || !chosen || e instanceof SignInExpiredError) return;
          timer = setTimeout(
            () => void find(Math.min(wait * 2, ASK_AGAIN_MOST)),
            wait,
          );
        },
      );
    void find(ASK_AGAIN);
    return () => {
      gone = true;
      clearTimeout(timer);
    };
  }, [canAsk, offered, chosen]);

  const look = useCallback(async () => {
    const at = ++looks.current.asked;
    const found = await fetchAsks();
    if (at < looks.current.seen) return;
    looks.current.seen = at;
    const mine = found.asks.filter((a) => a.journeyId === journeyId);
    setListening(found.listening);
    setIsAtWork(found.asks.some((a) => a.state === "taken"));
    // set_timeline can add Events between two progress reports.
    const now = JSON.stringify(mine);
    if (
      mine.some(
        (a) =>
          a.kind === "dates" && (a.state === "taken" || known.current !== now),
      )
    )
      onDates();
    // The same asks again are the same list, so that nothing is drawn again.
    if (known.current === now) return;
    setAsks(mine);
    if (known.current !== null) changed.current();
    known.current = now;
  }, [journeyId, onDates]);

  const isOn = canAsk && offered === true;
  const withAgent = isOn && chosen;
  const isAsked = asks.some(isOpenAsk);
  // Once in any case: something may wait from before the reader chose the in-app model.
  useEffect(() => {
    if (isOn) void look().catch(console.warn);
  }, [isOn, chosen, look]);
  // The panel still shows live agent availability alongside a finished date Ask or an error.
  const follows =
    isOn &&
    (chosen ||
      isAsked ||
      asks.some((a) => a.kind === "dates") ||
      error !== null);
  useEffect(() => {
    if (!follows) return;
    const again = () => {
      if (!document.hidden) void look().catch(console.warn);
    };
    const timer = setInterval(again, isAsked ? ASKED_EVERY : IDLE_EVERY);
    document.addEventListener("visibilitychange", again);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", again);
    };
  }, [follows, isAsked, look]);

  const ask = useCallback(
    async (
      conceptId: string | null,
      kind?: Parameters<typeof askAgent>[2],
      details?: Details,
    ) => {
      setError(null);
      try {
        const created =
          conceptId === null
            ? await askDates(journeyId)
            : await askAgent(journeyId, conceptId, kind, details);
        return created.id;
      } catch (e) {
        if (e instanceof RefusedError && e.code === ALREADY_TOPIC)
          return ALREADY_TOPIC;
        setError(messageOf(e));
        return undefined;
      } finally {
        await look().catch(console.warn);
      }
    },
    [journeyId, look],
  );
  /** Leaves a Bridge to the agent. Fails with why it can't be asked for, which is shown where it was pressed. */
  const askForBridge = useCallback(
    async (wish: Parameters<typeof askBridge>[1]) => {
      setError(null);
      try {
        await askBridge(journeyId, wish);
      } finally {
        await look().catch(console.warn);
      }
    },
    [journeyId, look],
  );
  /** Leaves a Bridge's text to the agent. Fails as askForBridge does. */
  const askToWrite = useCallback(
    async (bridgeId: string) => {
      setError(null);
      try {
        await askToWriteBridge(journeyId, bridgeId);
      } finally {
        await look().catch(console.warn);
      }
    },
    [journeyId, look],
  );
  const cancel = useCallback(
    async (askId: string) => {
      setError(null);
      try {
        await cancelAsk(askId);
      } catch (e) {
        setError(messageOf(e));
      }
      await look().catch(console.warn);
    },
    [look],
  );
  /** Cancels what waits or is being written for a Concept, as the in-app model is to write it now. */
  const openAsks = useRef<AskView[]>([]);
  openAsks.current = asks.filter(isOpenAsk);
  const stopAsking = useCallback(
    (conceptId: string) => {
      for (const a of openAsks.current)
        // One for a whole Bridge goes on with the rest of it.
        if (a.kind !== "writeBridge" && exploredBy(a).includes(conceptId))
          void cancel(a.id);
    },
    [cancel],
  );
  const choose = useCallback((on: boolean) => {
    setChosen(on);
    try {
      localStorage.setItem(WITH_AGENT_KEY, String(on));
    } catch {
      // Without storage, it is chosen again next time.
    }
  }, []);

  return {
    isOn,
    follows,
    withAgent,
    /** False while it isn't known yet whether Explore goes to the agent. */
    isKnown: !canAsk || !chosen || offered !== null,
    listening,
    isAtWork,
    asks,
    error,
    ask,
    askForBridge,
    askToWrite,
    cancel,
    stopAsking,
    choose,
  };
}
