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

/** What happened to the last Bridge asked for, shown in the tray until the reader moves on. */
export type Bridging =
  | { looseId: string; steps: string[] }
  | {
      looseId: string;
      noBridge: string;
      from: string | null;
      reach: BridgeReach;
    }
  | { looseId: string; error: string };

interface TrayProps {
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
  /** Told of the tray as the server has it after a change. */
  onChanged: (looseTopics: LooseTopicView[]) => void;
  /** A name typed for the tray is explored on the map already: it is opened instead. */
  onOnMap: (conceptId: string) => void;
  /** Folded to its title while a card is open, so that it doesn't cover it. */
  folded: boolean;
}

/**
 * Loose topics: topics named apart from the map, each waiting, as long as anyone likes, to be bridged to it. Only for
 * those who may add to the journey.
 */
export function LooseTray({
  journeyId,
  looseTopics,
  at,
  readerId,
  isOwner,
  bridging,
  onBridge,
  onChanged,
  onOnMap,
  folded,
}: TrayProps) {
  const [naming, setNaming] = useState(false);
  const [name, setName] = useState("");
  const [why, setWhy] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [choosing, setChoosing] = useState<string | null>(null);
  const box = useRef<HTMLInputElement>(null);
  const [opened, setOpened] = useState(false);
  const [wasFolded, setWasFolded] = useState(folded);
  // Each time the card opens, the tray folds again; the reader can open it over the card.
  if (folded !== wasFolded) {
    setWasFolded(folded);
    setOpened(false);
  }
  const shut = folded && !opened && !bridging;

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
      setNaming(false);
      setChoosing(made.id);
    } catch (e) {
      const onMap =
        e instanceof RefusedError && e.code === "alreadyOnMap"
          ? e.conceptId
          : null;
      if (onMap) {
        setNaming(false);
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

  if (shut)
    return (
      <button
        className="tray tray-shut"
        aria-expanded="false"
        onClick={() => setOpened(true)}
      >
        Loose topics
        {looseTopics.length > 0 && <span>{looseTopics.length}</span>}
      </button>
    );

  return (
    <section className="tray" aria-labelledby="tray-title">
      <header>
        <h2 id="tray-title">Loose topics</h2>
        {!naming && (
          <button className="link" onClick={() => setNaming(true)}>
            New topic
          </button>
        )}
      </header>
      {naming && (
        <form
          className="tray-new"
          onSubmit={(e) => {
            e.preventDefault();
            void add();
          }}
          onKeyDown={(e) => {
            if (e.key !== "Escape") return;
            e.stopPropagation();
            setNaming(false);
          }}
        >
          <input
            ref={box}
            autoFocus
            value={name}
            onChange={(e) => setName(e.target.value)}
            maxLength={80}
            placeholder="A topic, such as Jazz harmony"
            aria-label="Name of the topic"
          />
          <input
            value={why}
            onChange={(e) => setWhy(e.target.value)}
            maxLength={120}
            placeholder="Why it interests you (if you like)"
            aria-label="Why it interests you"
          />
          <div className="tray-actions">
            <button disabled={!name.trim() || saving}>
              {saving ? "Adding…" : "Add"}
            </button>
            <button
              type="button"
              className="link"
              onClick={() => setNaming(false)}
            >
              Cancel
            </button>
          </div>
        </form>
      )}
      {looseTopics.length === 0 && !naming && (
        <p className="tray-empty">
          Name a topic that isn’t on the map, and the AI can find a way to it
          from here.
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
                <ol className="bridge-steps" role="status" aria-live="polite">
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
                        aria-label={`Remove ${loose.name} from the tray`}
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
    </section>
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
  grown,
  readerId,
  status,
}: {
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
      {confirming ? (
        <p>
          Remove this bridge
          {grown > 0
            ? `, with ${grown} more ${grown === 1 ? "stone" : "stones"} grown from it`
            : ""}
          ? {end?.name} goes back to the tray.{" "}
          <button className="link danger" onClick={onConfirm}>
            Remove
          </button>{" "}
          <button className="link" onClick={onCancel}>
            Keep it
          </button>
        </p>
      ) : (
        <>
          <p>
            <svg viewBox="0 0 24 12" aria-hidden="true">
              <path d="M2 10Q12 -2 22 10" />
              <circle cx="7" cy="5.2" r="1.6" />
              <circle cx="12" cy="3.6" r="1.6" />
              <circle cx="17" cy="5.2" r="1.6" />
            </svg>
            Bridge from <strong>{from?.name ?? "the map"}</strong> to{" "}
            <strong>{end?.name}</strong>
            {asker}
          </p>
          {canAsk && (
            <>
              <button
                disabled={working}
                onClick={() => onTryAnother(bridge.reach)}
              >
                Try another
              </button>
              {wider && (
                <button disabled={working} onClick={() => onTryAnother(wider)}>
                  Reach further
                </button>
              )}
            </>
          )}
          {canRemove && (
            <button
              className="link danger"
              disabled={working}
              onClick={onRemove}
            >
              Remove bridge
            </button>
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
