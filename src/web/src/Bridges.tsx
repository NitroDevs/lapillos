import { useRef, useState } from "react";
import {
  addLooseTopic,
  ConceptError,
  deleteLooseTopic,
  RefusedError,
  type BridgeReach,
  type BridgeView,
  type ConceptView,
  type LooseTopicView,
} from "./ai";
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

/** What happened to the last Bridge asked for, shown under its topic until the reader moves on. */
export type Bridging =
  | { looseId: string; steps: string[] }
  | {
      looseId: string;
      noBridge: string;
      from: string | null;
      reach: BridgeReach;
    }
  | { looseId: string; error: string };

interface BuildProps {
  journeyId: string;
  looseTopics: LooseTopicView[];
  /** The explored Concept the reader is at, which a Bridge can start from. */
  at: Concept | null;
  readerId: string | null;
  isOwner: boolean;
  bridging: Bridging | null;
  onBridge: (
    loose: LooseTopicView,
    reach: BridgeReach,
    from: string | null,
  ) => void;
  /** Told of the Loose topics as the server has them after a change. */
  onChanged: (looseTopics: LooseTopicView[]) => void;
  /** A name typed for a new topic is explored on the map already: it is opened instead. */
  onOnMap: (conceptId: string) => void;
  /** A Loose topic to open with its choices showing, such as one just kept from a Chat. */
  choose?: string | null;
  onClose: () => void;
}

type Tab = "topics" | "new";

/**
 * Build a bridge: a panel beside the map, as the Chat is, with the Loose topics waiting for a Bridge in one tab and a
 * new one to name in the other. Only for those who may add to the journey.
 */
export function BuildBridge({
  journeyId,
  looseTopics,
  at,
  readerId,
  isOwner,
  bridging,
  onBridge,
  onChanged,
  onOnMap,
  choose = null,
  onClose,
}: BuildProps) {
  const [tab, setTab] = useState<Tab>(
    looseTopics.length || choose ? "topics" : "new",
  );
  const [name, setName] = useState("");
  const [why, setWhy] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [choosing, setChoosing] = useState<string | null>(choose);
  const tabs = useRef<Record<Tab, HTMLButtonElement | null>>({
    topics: null,
    new: null,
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
        show(id === "topics" ? "new" : "topics", true);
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
            Name a topic that isn’t on the map, and the AI can find a way to it
            from here.
          </span>
        </h2>
        <button
          className="close"
          onClick={onClose}
          aria-label="Close Build a bridge"
          title="Escape"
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
      </div>

      {tab === "new" ? (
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
            <button disabled={!name.trim() || saving}>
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
              <button className="link" onClick={() => show("new")}>
                Name one
              </button>
            </p>
          )}
          <ul>
            {looseTopics.map((loose) => {
              const busy = bridging?.looseId === loose.id ? bridging : null;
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
                        <li key={i}>{s}</li>
                      ))}
                      {busy.steps.length === 0 && <li>Starting…</li>}
                    </ol>
                  ) : choosing === loose.id ? (
                    <BridgePanel
                      at={at}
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
                            onClick={() =>
                              onBridge(loose, further(busy.reach)!, busy.from)
                            }
                          >
                            Reach further
                          </button>
                        )}
                        <button
                          className={
                            busy && "noBridge" in busy ? "link" : undefined
                          }
                          onClick={() => setChoosing(loose.id)}
                        >
                          {busy ? "Try again…" : "Bridge it"}
                        </button>
                        {(isOwner || !theirs) && (
                          <button
                            className="link"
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

/** Where a Bridge starts, and how far it may reach. */
function BridgePanel({
  at,
  start,
  onBridge,
  onCancel,
}: {
  at: Concept | null;
  /** Where to begin, after a try that found no bridge. */
  start: { reach: BridgeReach; from: string | null } | null;
  onBridge: (reach: BridgeReach, from: string | null) => void;
  onCancel: () => void;
}) {
  const [reach, setReach] = useState<BridgeReach>(start?.reach ?? "middling");
  const [fromHere, setFromHere] = useState(
    !!start?.from && start.from === at?.id,
  );
  const chosen = REACHES.find((r) => r.reach === reach)!;
  return (
    <form
      className="bridge-panel"
      onSubmit={(e) => {
        e.preventDefault();
        onBridge(reach, fromHere && at ? at.id : null);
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
      <fieldset className="reach">
        <legend>How far it may reach</legend>
        <div className="reach-stones" role="radiogroup" aria-label="Reach">
          {REACHES.map((r, i) => (
            <label key={r.reach} data-step={i} title={r.says}>
              <input
                type="radio"
                name="reach"
                checked={reach === r.reach}
                onChange={() => setReach(r.reach)}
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
      <div className="tray-actions">
        <button title="Planning a Bridge is one call to the AI, which thinks harder than when writing: usually a few cents.">
          Bridge it
        </button>
        <button type="button" className="link" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  );
}

/** The bar for the Bridge the reader is at: who asked for it, and Try another, Reach further and Remove. */
export function BridgeBar({
  bridge,
  stones,
  from,
  canRemove,
  canAsk,
  confirming,
  working,
  onTryAnother,
  onRemove,
  onConfirm,
  onCancel,
  onClose,
  grown,
  readerId,
  status,
}: {
  /** Hides the bar until the reader leaves this Bridge. */
  onClose: () => void;
  /** What became of asking for another: its latest step, or why there was none. */
  status: string | null;
  bridge: BridgeView;
  /** Its stones in order, ending with the Loose topic. */
  stones: ConceptView[];
  from: Concept | undefined;
  canRemove: boolean;
  canAsk: boolean;
  confirming: boolean;
  working: boolean;
  onTryAnother: (reach: BridgeReach) => void;
  onRemove: () => void;
  onConfirm: () => void;
  onCancel: () => void;
  /** How many Concepts grew from its stones, which go with it. */
  grown: number;
  readerId: string | null;
}) {
  const end = stones.at(-1);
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
      {confirming ? (
        <>
          <p>
            Remove this bridge
            {grown > 0
              ? `, with ${grown} more ${grown === 1 ? "stone" : "stones"} grown from it`
              : ""}
            ? {end?.name} goes back to Build a bridge.
          </p>
          <div className="bridge-actions">
            <button onClick={onCancel}>Keep it</button>
            <button className="remove" data-confirm onClick={onConfirm}>
              Remove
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
              Bridge from <strong>{from?.name ?? "the map"}</strong> to{" "}
              <strong>{end?.name}</strong>
              {asker}
            </span>
          </p>
          {(canAsk || canRemove) && (
            <div className="bridge-actions">
              {canAsk && (
                <>
                  <button
                    disabled={working}
                    onClick={() => onTryAnother(bridge.reach)}
                  >
                    Try another
                  </button>
                  {wider && (
                    <button
                      disabled={working}
                      onClick={() => onTryAnother(wider)}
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
                  onClick={onRemove}
                >
                  <svg viewBox="0 0 16 16" aria-hidden="true">
                    <path d="M2.5 4h11M6 4V2.5h4V4M4 4l.7 9.5h6.6L12 4M6.8 6.5v5M9.2 6.5v5" />
                  </svg>
                  Remove bridge
                </button>
              )}
            </div>
          )}
          {status && (
            <p className="bridge-status" role="status">
              {status}
            </p>
          )}
        </>
      )}
    </div>
  );
}
