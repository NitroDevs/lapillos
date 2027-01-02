import { useEffect, useRef, useState } from "react";
import {
  addLooseTopic,
  ConceptError,
  deleteLooseTopic,
  fetchBridgeCosts,
  RefusedError,
  type AskView,
  type BridgeCosts,
  type BridgeReach,
  type BridgeView,
  type ConceptView,
  type LooseTopicView,
} from "./ai";
import { askLine, isOpenAsk } from "./agentAsks";
import { useDailyCap } from "./dailyCap";
import type { Concept } from "./journey";

/** The reach a Bridge is asked for, closest first, with what each means to the reader. No numbers: the server sets them. */
export const REACHES: { reach: BridgeReach; name: string; says: string }[] = [
  {
    reach: "close",
    name: "Close",
    says: "A short way across, in plain steps.",
  },
  {
    reach: "middling",
    name: "Middling",
    says: "A few stones, some of them unexpected.",
  },
  {
    reach: "far",
    name: "Far",
    says: "The long way round: more surprising, and less sure.",
  },
];

const further = (reach: BridgeReach): BridgeReach | null =>
  reach === "close" ? "middling" : reach === "middling" ? "far" : null;

/** What a Bridge is asked for: to a Loose topic, or between two explored Concepts by another way than the map's. */
export type BridgeAsk =
  | { kind: "loose"; looseId: string }
  | { kind: "between"; from: string; to: string; why: string };

/** Whether two asks are for the same Bridge: the same Loose topic, or the same two Concepts the same way round. */
export const sameAsk = (a: BridgeAsk, b: BridgeAsk) =>
  a.kind === "loose"
    ? b.kind === "loose" && a.looseId === b.looseId
    : b.kind === "between" && a.from === b.from && a.to === b.to;

/**
 * What happened to the last Bridge asked for, shown where it was asked for until the reader moves on. `bridgeId` is the
 * Bridge it is about, the one being replaced or removed, whose bar shows it: several Bridges may join the same two.
 */
export type Bridging = {
  ask: BridgeAsk;
  bridgeId?: string;
  /** The Ask it was left to the reader's own agent with. */
  askId?: string;
} &
  /** `spent`: what this try has cost so far, in US dollars. */
  (
    | { steps: string[]; spent: number; reach?: BridgeReach }
    /** The reader's own agent has it, or is still to take it. */
    | { waiting: string; reach: BridgeReach }
    | {
        noBridge: string;
        /** Where a Bridge to a Loose topic was to start, or null where the model picked. */
        from: string | null;
        reach: BridgeReach;
      }
    | { error: string }
    /** The try spent its cap with no Bridge: one more may be asked for, with the same choices. */
    | {
        capReached: { spent: number; more: number };
        from: string | null;
        reach: BridgeReach;
        replacing?: BridgeView;
      }
  );

/** How the Bridges left to the reader's own agent are going, the newest first, with one for each place they were asked at. */
export function askedBridges(asks: AskView[]): Bridging[] {
  const seen: { ask: BridgeAsk; bridgeId?: string }[] = [];
  return asks.toReversed().flatMap((a): Bridging[] => {
    if (a.kind !== "bridge" || !a.bridge) return [];
    const { looseTopicId, reach, why, replacing } = a.bridge;
    const at = {
      ask: looseTopicId
        ? { kind: "loose" as const, looseId: looseTopicId }
        : {
            kind: "between" as const,
            from: a.conceptIds[0],
            to: a.conceptIds[1],
            why: why ?? "",
          },
      bridgeId: replacing ?? undefined,
      askId: a.id,
    };
    if (seen.some((s) => sameAsk(s.ask, at.ask) && s.bridgeId === at.bridgeId))
      return [];
    seen.push(at);
    if (isOpenAsk(a)) return [{ ...at, waiting: askLine(a), reach }];
    switch (a.state) {
      case "declined":
        return [
          {
            ...at,
            noBridge: askLine(a),
            from: looseTopicId ? (a.conceptIds[0] ?? null) : null,
            reach,
          },
        ];
      case "failed":
      case "expired":
        return [{ ...at, error: askLine(a) }];
      default:
        return [];
    }
  });
}

/** A small sum in US dollars as a reader thinks of it: 3¢ under a dollar, never less than 1¢; $1.20 from a dollar. */
export const cents = (dollars: number) =>
  dollars < 1
    ? `${Math.max(1, Math.round(dollars * 100))}¢`
    : `$${dollars.toFixed(2)}`;

/** What a try has cost so far, after its latest step, where a price is set. */
export const spentSoFar = (spent: number) =>
  spent > 0 ? ` (${cents(spent)} so far)` : "";

/** The question put once a try reaches its cap. */
const moreQuestion = (more: number) =>
  `It needs more thinking to find this one. Let it spend up to ${cents(more)} more?`;

interface BuildProps {
  journeyId: string;
  looseTopics: LooseTopicView[];
  /** The explored Concept the reader is at, which a Bridge can start from. */
  at: Concept | null;
  /** Every explored Concept, which a Bridge between two Concepts can join. */
  explored: Concept[];
  readerId: string | null;
  isOwner: boolean;
  bridging: Bridging | null;
  /** Those left to the reader's own agent, newest first. */
  asked: Bridging[];
  /** A new one goes to that agent. */
  withAgent: boolean;
  onCancelAsk: (askId: string) => void;
  onBridge: (
    loose: LooseTopicView,
    reach: BridgeReach,
    from: string | null,
  ) => void;
  /** Asks for a Bridge between two explored Concepts. */
  onBridgeBetween: (
    from: string,
    to: string,
    reach: BridgeReach,
    why: string,
  ) => void;
  /** One more try, after the first reached its cap. */
  onMore: () => void;
  /** No more try: what the first found is let go. */
  onNoMore: () => void;
  /** Told of the Loose topics as the server has them after a change. */
  onChanged: (looseTopics: LooseTopicView[]) => void;
  /** A name typed for a new topic is explored on the map already: it is opened instead. */
  onOnMap: (conceptId: string) => void;
  /** A Loose topic to open with its choices showing, such as one just kept from a Chat. */
  choose?: string | null;
  /** Opens on Between two Concepts, starting from this Concept: "Another way to…" on a stone. */
  betweenFrom?: string | null;
  onClose: () => void;
}

type Tab = "topics" | "new" | "between";
const TABS: Tab[] = ["topics", "new", "between"];

/**
 * Build a bridge: a panel beside the map, as the Chat is, with the Loose topics waiting for a Bridge in one tab and a
 * new one to name in the other. Only for those who may add to the journey.
 */
export function BuildBridge({
  journeyId,
  looseTopics,
  at,
  explored,
  readerId,
  isOwner,
  bridging,
  asked,
  withAgent,
  onCancelAsk,
  onBridge,
  onBridgeBetween,
  onMore,
  onNoMore,
  onChanged,
  onOnMap,
  choose = null,
  betweenFrom = null,
  onClose,
}: BuildProps) {
  // The cap is on the in-app model.
  const isCapped = !!useDailyCap() && !withAgent;
  const busyWith = (ask: BridgeAsk) =>
    [bridging, ...asked].find((b) => b && sameAsk(b.ask, ask)) ?? null;
  const [tab, setTab] = useState<Tab>(
    // A Loose topic chosen, as from the Chat, comes first.
    choose
      ? "topics"
      : betweenFrom
        ? "between"
        : looseTopics.length
          ? "topics"
          : "new",
  );
  // Kept here, not in the tab, so that going to another tab and back keeps them; and, opened again, taken from the
  // Bridge being asked for between two, so that its progress or one more try shows where it was asked.
  const [between, setBetween] = useState<BetweenChoice>(() => {
    for (const b of [bridging, ...asked.filter((a) => "waiting" in a)])
      if (
        b?.ask.kind === "between" &&
        (!betweenFrom || betweenFrom === b.ask.from)
      )
        return {
          from: b.ask.from,
          to: b.ask.to,
          why: b.ask.why,
          reach: ("reach" in b && b.reach) || "middling",
        };
    const start = betweenFrom ?? at?.id;
    return {
      from: explored.some((c) => c.id === start)
        ? start!
        : (explored[0]?.id ?? ""),
      to: "",
      why: "",
      reach: "middling",
    };
  });
  const [name, setName] = useState("");
  const [why, setWhy] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [choosing, setChoosing] = useState<string | null>(choose);
  const tabs = useRef<Record<Tab, HTMLButtonElement | null>>({
    topics: null,
    new: null,
    between: null,
  });

  const show = (next: Tab, focus = false) => {
    setTab(next);
    setError(null);
    if (focus) tabs.current[next]?.focus();
  };

  const add = async () => {
    if (!name.trim() || saving) return;
    setSaving(true);
    setError(null);
    try {
      const made = await addLooseTopic(journeyId, name, why);
      if (!looseTopics.some((l) => l.id === made.id))
        onChanged([...looseTopics, made]);
      setName("");
      setWhy("");
      // Straight on to where it starts from and how far it may reach.
      setChoosing(made.id);
      setTab("topics");
    } catch (e) {
      const onMap =
        e instanceof RefusedError && e.code === "alreadyOnMap"
          ? e.conceptId
          : null;
      if (onMap) {
        setName("");
        onOnMap(onMap);
        return;
      }
      setError(
        e instanceof ConceptError ? e.message : "That couldn't be added.",
      );
    } finally {
      setSaving(false);
    }
  };

  const remove = async (loose: LooseTopicView) => {
    setError(null);
    try {
      await deleteLooseTopic(journeyId, loose.id);
      onChanged(looseTopics.filter((l) => l.id !== loose.id));
    } catch (e) {
      setError(
        e instanceof ConceptError ? e.message : "That couldn't be removed.",
      );
    }
  };

  const tabButton = (id: Tab, label: string) => (
    <button
      ref={(b) => {
        tabs.current[id] = b;
      }}
      role="tab"
      id={`bridge-tab-${id}`}
      aria-selected={tab === id}
      aria-controls={`bridge-panel-${id}`}
      tabIndex={tab === id ? 0 : -1}
      onClick={() => show(id)}
      onKeyDown={(e) => {
        if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
        e.preventDefault();
        const step = e.key === "ArrowRight" ? 1 : TABS.length - 1;
        show(TABS[(TABS.indexOf(id) + step) % TABS.length], true);
      }}
    >
      {label}
    </button>
  );

  return (
    <aside
      className="chat build-bridge"
      aria-labelledby="build-bridge-title"
      onKeyDown={(e) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        onClose();
      }}
    >
      <header>
        <h2 id="build-bridge-title">
          Build a bridge
          <span>
            Name a topic that isn’t on the map, or pick two that are, and{" "}
            {withAgent ? "your agent" : "the AI"} can find a way across.
          </span>
        </h2>
        <button
          className="close"
          onClick={onClose}
          aria-label="Close Build a bridge"
          data-tip="Close Build a bridge"
          data-key="Esc"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M3.5 3.5l9 9m0-9l-9 9" />
          </svg>
        </button>
      </header>
      <div className="bridge-tabs" role="tablist" aria-label="Build a bridge">
        {tabButton(
          "topics",
          looseTopics.length ? `Topics (${looseTopics.length})` : "Topics",
        )}
        {tabButton("new", "New topic")}
        {tabButton("between", "Between two")}
      </div>

      {tab === "between" ? (
        <div
          className="bridge-body"
          role="tabpanel"
          id="bridge-panel-between"
          aria-labelledby="bridge-tab-between"
        >
          <BetweenPanel
            journeyId={journeyId}
            explored={explored}
            choice={onMap(between, explored)}
            onChoice={(c) =>
              setBetween((b) => ({ ...onMap(b, explored), ...c }))
            }
            bridging={bridging}
            busyWith={busyWith}
            withAgent={withAgent}
            onCancelAsk={onCancelAsk}
            onBridge={onBridgeBetween}
            onMore={onMore}
            onNoMore={onNoMore}
          />
        </div>
      ) : tab === "new" ? (
        <form
          className="bridge-body tray-new"
          role="tabpanel"
          id="bridge-panel-new"
          aria-labelledby="bridge-tab-new"
          onSubmit={(e) => {
            e.preventDefault();
            void add();
          }}
        >
          <label>
            <span>Topic</span>
            <input
              autoFocus
              value={name}
              onChange={(e) => setName(e.target.value)}
              maxLength={80}
              placeholder="Such as Jazz harmony"
            />
          </label>
          <label>
            <span>
              Why it interests you <small>(if you like)</small>
            </span>
            <textarea
              value={why}
              onChange={(e) => setWhy(e.target.value)}
              maxLength={120}
              rows={3}
              placeholder="Such as how it fits with what’s here"
            />
          </label>
          <div className="tray-actions">
            <button
              className="button primary small"
              disabled={!name.trim() || saving}
            >
              {saving ? "Adding…" : "Add and bridge it"}
            </button>
          </div>
          {error && (
            <p className="bridge-none" role="alert">
              {error}
            </p>
          )}
        </form>
      ) : (
        <div
          className="bridge-body"
          role="tabpanel"
          id="bridge-panel-topics"
          aria-labelledby="bridge-tab-topics"
        >
          {looseTopics.length === 0 && (
            <p className="tray-empty">
              No topics are waiting for a bridge.{" "}
              <button className="button inline" onClick={() => show("new")}>
                Name one
              </button>
            </p>
          )}
          <ul>
            {looseTopics.map((loose) => {
              const busy = busyWith({ kind: "loose", looseId: loose.id });
              const theirs = !!loose.readerId && loose.readerId !== readerId;
              return (
                <li
                  key={loose.id}
                  className="loose"
                  data-busy={!!busy || undefined}
                >
                  <div className="loose-stone">
                    <strong>{loose.name}</strong>
                    <span>
                      {loose.why || "Not on the map yet"}
                      {theirs && loose.reader ? ` · ${loose.reader}’s` : ""}
                    </span>
                  </div>
                  {busy && "steps" in busy ? (
                    <ol
                      className="bridge-steps"
                      role="status"
                      aria-live="polite"
                    >
                      {busy.steps.map((s, i) => (
                        <li key={i}>
                          {s}
                          {i === busy.steps.length - 1 &&
                            spentSoFar(busy.spent)}
                        </li>
                      ))}
                      {busy.steps.length === 0 && <li>Starting…</li>}
                    </ol>
                  ) : busy && "waiting" in busy ? (
                    <AgentWaiting
                      busy={busy}
                      name={loose.name}
                      onCancel={onCancelAsk}
                    />
                  ) : busy && "capReached" in busy ? (
                    <div
                      className="bridge-more"
                      role="group"
                      aria-label={`One more try at ${loose.name}`}
                    >
                      <p>{moreQuestion(busy.capReached.more)}</p>
                      <div className="tray-actions">
                        <button
                          className="button primary small"
                          disabled={isCapped}
                          onClick={onMore}
                        >
                          Let it
                        </button>
                        <button className="button small" onClick={onNoMore}>
                          No
                        </button>
                      </div>
                    </div>
                  ) : choosing === loose.id ? (
                    <BridgePanel
                      journeyId={journeyId}
                      at={at}
                      waiting={!!bridging && "steps" in bridging}
                      withAgent={withAgent}
                      start={
                        busy && "noBridge" in busy
                          ? {
                              reach: further(busy.reach) ?? busy.reach,
                              from: busy.from,
                            }
                          : null
                      }
                      onBridge={(reach, from) => {
                        setChoosing(null);
                        onBridge(loose, reach, from);
                      }}
                      onCancel={() => setChoosing(null)}
                    />
                  ) : (
                    <>
                      {busy && "noBridge" in busy && (
                        <p className="bridge-none" role="alert">
                          {busy.noBridge}{" "}
                          {further(busy.reach)
                            ? "It might be found further away, or from another stone."
                            : "It might be found from another stone."}
                        </p>
                      )}
                      {busy && "error" in busy && (
                        <p className="bridge-none" role="alert">
                          {busy.error}
                        </p>
                      )}
                      <div className="tray-actions">
                        {busy && "noBridge" in busy && further(busy.reach) && (
                          <button
                            className="button primary small"
                            disabled={isCapped}
                            onClick={() =>
                              onBridge(loose, further(busy.reach)!, busy.from)
                            }
                          >
                            Reach further
                          </button>
                        )}
                        <button
                          className={
                            busy && "noBridge" in busy
                              ? "button small"
                              : "button primary small"
                          }
                          disabled={isCapped}
                          onClick={() => setChoosing(loose.id)}
                        >
                          {busy && !isCapped ? "Try again…" : "Bridge it"}
                        </button>
                        {(isOwner || !theirs) && (
                          <button
                            className="button plain danger small"
                            aria-label={`Remove ${loose.name}`}
                            onClick={() => void remove(loose)}
                          >
                            Remove
                          </button>
                        )}
                      </div>
                    </>
                  )}
                </li>
              );
            })}
          </ul>
          {error && (
            <p className="bridge-none" role="alert">
              {error}
            </p>
          )}
        </div>
      )}
    </aside>
  );
}

/** How it goes with the reader's own agent, until it has built the Bridge or says there is none. */
function AgentWaiting({
  busy,
  name,
  onCancel,
}: {
  busy: Bridging & { waiting: string };
  name: string;
  onCancel: (askId: string) => void;
}) {
  return (
    <>
      <p className="bridge-waiting" role="status">
        {busy.waiting}
      </p>
      <div className="tray-actions">
        <button
          type="button"
          className="button small"
          aria-label={`Cancel the bridge to ${name}`}
          onClick={() => busy.askId && onCancel(busy.askId)}
        >
          Cancel
        </button>
      </div>
    </>
  );
}

/** Where a Bridge starts, and how far it may reach. */
function BridgePanel({
  journeyId,
  at,
  start,
  waiting,
  withAgent,
  onBridge,
  onCancel,
}: {
  journeyId: string;
  at: Concept | null;
  withAgent: boolean;
  /** Another Bridge is being asked for, and one is asked at a time. */
  waiting: boolean;
  /** Where to begin, after a try that found no bridge. */
  start: { reach: BridgeReach; from: string | null } | null;
  onBridge: (reach: BridgeReach, from: string | null) => void;
  onCancel: () => void;
}) {
  const [reach, setReach] = useState<BridgeReach>(start?.reach ?? "middling");
  const [fromHere, setFromHere] = useState(
    !!start?.from && start.from === at?.id,
  );
  const cost = useBridgeCost(journeyId);
  return (
    <form
      className="bridge-panel"
      onSubmit={(e) => {
        e.preventDefault();
        if (!waiting) onBridge(reach, fromHere && at ? at.id : null);
      }}
      onKeyDown={(e) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        onCancel();
      }}
    >
      <fieldset className="bridge-from">
        <legend>From</legend>
        <label>
          <input
            type="radio"
            name="from"
            checked={!fromHere}
            onChange={() => setFromHere(false)}
          />
          Wherever it fits on the map
        </label>
        {at && (
          <label>
            <input
              type="radio"
              name="from"
              checked={fromHere}
              onChange={() => setFromHere(true)}
            />
            {at.name}
          </label>
        )}
      </fieldset>
      <ReachChoice reach={reach} onChange={setReach} />
      <div className="tray-actions">
        <button
          className="button primary small"
          disabled={waiting}
          data-tip={
            withAgent
              ? WITH_AGENT_TIP
              : `Planning a Bridge asks the AI, which thinks harder than when writing: ${cost}.`
          }
        >
          Bridge it
        </button>
        <button type="button" className="button small" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  );
}

const WITH_AGENT_TIP = "Your agent plans it, in its own chat.";

/** What a Bridge may cost, said for the reader, once the server has said. */
function useBridgeCost(journeyId: string) {
  const [costs, setCosts] = useState<BridgeCosts | null>(null);
  useEffect(() => {
    let gone = false;
    fetchBridgeCosts(journeyId)
      .then((c) => !gone && setCosts(c))
      // Without it, the button says only that it is a few cents.
      .catch(console.warn);
    return () => {
      gone = true;
    };
  }, [journeyId]);
  return !costs
    ? "usually a few cents"
    : costs.low === null
      ? `up to ${cents(costs.cap)}`
      : `about ${cents(costs.low)} to ${cents(costs.cap)}`;
}

/** How far a Bridge may reach, as stepping stones: more of them, further. */
function ReachChoice({
  reach,
  onChange,
  disabled = false,
}: {
  reach: BridgeReach;
  onChange: (reach: BridgeReach) => void;
  disabled?: boolean;
}) {
  const chosen = REACHES.find((r) => r.reach === reach)!;
  return (
    <fieldset className="reach" disabled={disabled}>
      <legend>How far it may reach</legend>
      <div className="reach-stones" role="radiogroup" aria-label="Reach">
        {REACHES.map((r, i) => (
          <label key={r.reach} data-step={i} data-tip={r.says}>
            <input
              type="radio"
              name="reach"
              checked={reach === r.reach}
              onChange={() => onChange(r.reach)}
            />
            <span className="reach-track" aria-hidden="true">
              {Array.from({ length: i + 2 }, (_, k) => (
                <i key={k} />
              ))}
            </span>
            <span className="reach-name">{r.name}</span>
          </label>
        ))}
      </div>
      <p className="reach-says">{chosen.says}</p>
    </fieldset>
  );
}

/** What the reader has picked on Between two. */
interface BetweenChoice {
  from: string;
  to: string;
  why: string;
  reach: BridgeReach;
}

/**
 * The choice with only ends still explored on the map: one deleted, or no longer explored, since it was picked is let go,
 * the start falling back to the first explored Concept and the end to none, so nothing is asked that would be refused.
 */
const onMap = (choice: BetweenChoice, explored: Concept[]): BetweenChoice => {
  const here = (id: string) => explored.some((c) => c.id === id);
  const from = here(choice.from) ? choice.from : (explored[0]?.id ?? "");
  const to = here(choice.to) && choice.to !== from ? choice.to : "";
  return from === choice.from && to === choice.to
    ? choice
    : { ...choice, from, to };
};

/**
 * Between two Concepts: two explored Concepts, picked from the map, and another way between them than the one it shows,
 * with a line to steer it if the reader likes. Its stones hang from the first; its last Hop reaches the second.
 */
function BetweenPanel({
  journeyId,
  explored,
  choice: { from, to, why, reach },
  onChoice,
  bridging,
  busyWith,
  withAgent,
  onCancelAsk,
  onBridge,
  onMore,
  onNoMore,
}: {
  journeyId: string;
  explored: Concept[];
  choice: BetweenChoice;
  onChoice: (choice: Partial<BetweenChoice>) => void;
  bridging: Bridging | null;
  /** What became of the last one asked for at the same place. */
  busyWith: (ask: BridgeAsk) => Bridging | null;
  withAgent: boolean;
  onCancelAsk: (askId: string) => void;
  onBridge: (from: string, to: string, reach: BridgeReach, why: string) => void;
  onMore: () => void;
  onNoMore: () => void;
}) {
  const isCapped = !!useDailyCap() && !withAgent;
  const cost = useBridgeCost(journeyId);
  const busy = busyWith({ kind: "between", from, to, why });
  // While any Bridge is being asked for, or one more try is offered for this one, the choices stay as they were asked:
  // the answer, or the one more try, is for them.
  const offered = !!busy && "capReached" in busy;
  const locked = (!!bridging && "steps" in bridging) || offered;
  const isWaiting = !!busy && "waiting" in busy;
  const nameOf = (id: string) => explored.find((c) => c.id === id)?.name;

  if (explored.length < 2)
    return (
      <p className="tray-empty">
        A bridge between two needs two explored topics. Explore another one
        first.
      </p>
    );

  const ask = (r: BridgeReach) => onBridge(from, to, r, why);
  return (
    <form
      className="bridge-panel bridge-between"
      onSubmit={(e) => {
        e.preventDefault();
        // Only its own buttons answer an offer of one more try: Enter in the steer asks nothing.
        if (to && to !== from && !locked && !isWaiting) ask(reach);
      }}
    >
      <div className="between-ends">
        <label>
          <span>From</span>
          <select
            value={from}
            disabled={locked}
            onChange={(e) =>
              onChoice({
                from: e.target.value,
                to: e.target.value === to ? "" : to,
              })
            }
          >
            {explored.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <button
          type="button"
          className="swap-ends"
          disabled={!to || locked}
          onClick={() => onChoice({ from: to, to: from })}
          aria-label="Swap the ends"
          data-tip="Swap the ends: the stones hang from where it starts"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M4 2.5v11m0 0L1.5 11M4 13.5L6.5 11M12 13.5v-11m0 0L9.5 5M12 2.5L14.5 5" />
          </svg>
        </button>
        <label>
          <span>To</span>
          <select
            value={to}
            disabled={locked}
            onChange={(e) => onChoice({ to: e.target.value })}
          >
            <option value="" disabled>
              Pick a topic
            </option>
            {explored
              .filter((c) => c.id !== from)
              .map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
          </select>
        </label>
      </div>
      <label className="between-why">
        <span>
          The way you’d like it to go <small>(if you like)</small>
        </span>
        <input
          value={why}
          disabled={locked}
          onChange={(e) => onChoice({ why: e.target.value })}
          maxLength={80}
          placeholder="Such as by way of the music"
        />
      </label>
      <ReachChoice
        reach={reach}
        onChange={(r) => onChoice({ reach: r })}
        disabled={locked}
      />
      {busy && "steps" in busy ? (
        <ol className="bridge-steps" role="status" aria-live="polite">
          {busy.steps.map((s, i) => (
            <li key={i}>
              {s}
              {i === busy.steps.length - 1 && spentSoFar(busy.spent)}
            </li>
          ))}
          {busy.steps.length === 0 && <li>Starting…</li>}
        </ol>
      ) : busy && "waiting" in busy ? (
        <AgentWaiting
          busy={busy}
          name={nameOf(to) ?? "it"}
          onCancel={onCancelAsk}
        />
      ) : busy && "capReached" in busy ? (
        <div
          className="bridge-more"
          role="group"
          aria-label={`One more try between ${nameOf(from)} and ${nameOf(to)}`}
        >
          <p>{moreQuestion(busy.capReached.more)}</p>
          <div className="tray-actions">
            <button
              type="button"
              className="button primary small"
              disabled={isCapped}
              onClick={onMore}
            >
              Let it
            </button>
            <button type="button" className="button small" onClick={onNoMore}>
              No
            </button>
          </div>
        </div>
      ) : (
        <>
          {busy && "noBridge" in busy && (
            <p className="bridge-none" role="alert">
              {busy.noBridge}{" "}
              {further(busy.reach)
                ? "It might be found further away, or with another steer."
                : "It might be found with another steer."}
            </p>
          )}
          {busy && "error" in busy && (
            <p className="bridge-none" role="alert">
              {busy.error}
            </p>
          )}
          <div className="tray-actions">
            {busy && "noBridge" in busy && further(busy.reach) && (
              <button
                type="button"
                className="button primary small"
                disabled={locked || isCapped}
                onClick={() => {
                  onChoice({ reach: further(busy.reach)! });
                  ask(further(busy.reach)!);
                }}
              >
                Reach further
              </button>
            )}
            <button
              className={
                busy && "noBridge" in busy
                  ? "button small"
                  : "button primary small"
              }
              disabled={!to || to === from || locked || isCapped}
              data-tip={
                withAgent
                  ? WITH_AGENT_TIP
                  : `Planning a Bridge asks the AI, which thinks harder than when writing: ${cost}.`
              }
            >
              {busy && !isCapped ? "Try again" : "Bridge them"}
            </button>
          </div>
        </>
      )}
    </form>
  );
}

/** The bar for the Bridge the reader is at: who asked for it, and Try another, Reach further and Remove. */
export function BridgeBar({
  bridge,
  stones,
  from,
  to,
  canRemove,
  canAsk,
  working,
  onTryAnother,
  onRemove,
  onClose,
  grown,
  readerId,
  status,
  canWrite,
  writing,
  onWrite,
  more,
  onMore,
  onNoMore,
  withAgent,
  onCancelAsk,
}: {
  /** Another, and writing its stones, goes to the reader's own agent. */
  withAgent: boolean;
  /** Stops waiting for that agent, while it has another to find or its stones to write. */
  onCancelAsk: (() => void) | null;
  /** Some of its stones are still Unexplored, and the reader may write them. */
  canWrite: boolean;
  /** Write the bridge is running for it, for this reader or another. */
  writing: boolean;
  onWrite: () => void;
  /** Try another spent its cap with no Bridge: what one more try may spend. */
  more: { spent: number; more: number } | null;
  onMore: () => void;
  onNoMore: () => void;
  /** Hides the bar until the reader leaves this Bridge. */
  onClose: () => void;
  /** What became of asking for another: its latest step, or why there was none. */
  status: string | null;
  bridge: BridgeView;
  /** Its stones in order, ending with the Loose topic, or with the last before the Concept it ends on. */
  stones: ConceptView[];
  from: Concept | undefined;
  /** The Concept a Bridge between two Concepts ends on. */
  to: Concept | undefined;
  canRemove: boolean;
  canAsk: boolean;
  working: boolean;
  onTryAnother: (reach: BridgeReach) => void;
  onRemove: () => void;
  /** How many Concepts grew from its stones, which go with it. */
  grown: number;
  readerId: string | null;
}) {
  const capped = useDailyCap();
  const cantAsk = !!capped && !withAgent;
  const [pending, setPending] = useState<"remove" | BridgeReach | null>(null);
  const total = bridge.removesConcepts ?? stones.length + grown;
  const others = bridge.removesBridges ?? 0;
  const act = (action: "remove" | BridgeReach) => {
    if (pending !== action && (total > stones.length || others > 0)) {
      setPending(action);
      return;
    }
    setPending(null);
    if (action === "remove") onRemove();
    else onTryAnother(action);
  };
  const between = !!bridge.toId;
  const endName = between ? to?.name : stones.at(-1)?.name;
  const wider = further(bridge.reach);
  const asker =
    bridge.readerId && bridge.readerId !== readerId && bridge.reader
      ? ` · asked for by ${bridge.reader}`
      : "";
  return (
    <div className="bridge-bar" role="region" aria-label="Bridge">
      <button
        className="close"
        onClick={onClose}
        aria-label="Close the bridge's bar"
      >
        <svg viewBox="0 0 16 16" aria-hidden="true">
          <path d="M3.5 3.5l9 9m0-9l-9 9" />
        </svg>
      </button>
      {pending && canRemove && (pending === "remove" || canAsk) ? (
        <>
          <p>
            {pending === "remove"
              ? "Remove this bridge?"
              : "Replace this bridge if another is found?"}{" "}
            This deletes {total} {total === 1 ? "stone" : "stones"} in total
            {others > 0 &&
              ` and ${others} other ${others === 1 ? "bridge" : "bridges"}`}
            .
            {between
              ? " Both ends stay."
              : pending === "remove" &&
                ` ${endName} goes back to Build a bridge.`}
          </p>
          <div className="bridge-actions">
            <button onClick={() => setPending(null)}>Keep it</button>
            <button
              className="remove"
              data-confirm
              disabled={working || (pending !== "remove" && cantAsk)}
              onClick={() => act(pending)}
            >
              {pending === "remove"
                ? "Remove"
                : pending === bridge.reach
                  ? "Try another"
                  : "Reach further"}
            </button>
          </div>
        </>
      ) : (
        <>
          <p>
            <svg viewBox="0 0 24 12" aria-hidden="true">
              <path d="M2 10Q12 -2 22 10" />
              <circle cx="7" cy="5.2" r="1.6" />
              <circle cx="12" cy="3.6" r="1.6" />
              <circle cx="17" cy="5.2" r="1.6" />
            </svg>
            <span>
              {between ? "Another way from" : "Bridge from"}{" "}
              <strong>{from?.name ?? "the map"}</strong> to{" "}
              <strong>{endName}</strong>
              {bridge.why ? ` · ${bridge.why}` : ""}
              {asker}
            </span>
          </p>
          {more ? (
            <div className="bridge-more" role="group" aria-label="One more try">
              <p>{moreQuestion(more.more)}</p>
              <div className="bridge-actions">
                <button disabled={!!capped} onClick={onMore}>
                  Let it
                </button>
                <button onClick={onNoMore}>No</button>
              </div>
            </div>
          ) : (
            (canAsk || canRemove || canWrite || writing) && (
              <div className="bridge-actions">
                {(canWrite || writing) && (
                  <button
                    className="write-bridge"
                    disabled={working || cantAsk}
                    onClick={onWrite}
                    data-tip={
                      withAgent
                        ? "Your agent writes each of its topics in turn, from the first to the last."
                        : "Explores each of its topics in turn, from the first to the last, each knowing its neighbours."
                    }
                  >
                    {writing ? "Writing the bridge…" : "Write the bridge"}
                  </button>
                )}
                {canAsk && (
                  <>
                    <button
                      disabled={working || cantAsk}
                      onClick={() => act(bridge.reach)}
                    >
                      Try another
                    </button>
                    {wider && (
                      <button
                        disabled={working || cantAsk}
                        onClick={() => act(wider)}
                      >
                        Reach further
                      </button>
                    )}
                  </>
                )}
                {canRemove && (
                  <button
                    className="remove"
                    disabled={working}
                    onClick={() => act("remove")}
                  >
                    <svg viewBox="0 0 16 16" aria-hidden="true">
                      <path d="M2.5 4h11M6 4V2.5h4V4M4 4l.7 9.5h6.6L12 4M6.8 6.5v5M9.2 6.5v5" />
                    </svg>
                    Remove bridge
                  </button>
                )}
              </div>
            )
          )}
          {status && (
            <p className="bridge-status" role="status">
              {status}
            </p>
          )}
          {onCancelAsk && (
            <div className="bridge-actions">
              <button onClick={onCancelAsk}>Cancel</button>
            </div>
          )}
        </>
      )}
    </div>
  );
}
