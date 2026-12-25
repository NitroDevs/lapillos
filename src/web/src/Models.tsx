import { CloseButton } from "./CloseButton";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  checkModel,
  ConceptError,
  getModels,
  switchModel,
  type ModelState,
  type ModelsView,
  type ModelView,
} from "./ai";
import { PageHead } from "./PageHead";

/** Why the dialog opened by itself: writing failed because the provider writing ran out of credit. */
export interface RanOut {
  provider: string | null;
  message: string;
  /** The Concept whose writing failed. */
  conceptId: string;
}

/** How often to ask again while a provider's key is being checked. */
const CHECKING_EVERY = 1500;

interface Working {
  provider: string;
  action: "use" | "check";
}

const STATE: Record<ModelState, string> = {
  Checking: "Checking…",
  Ready: "Ready",
  NotAccepted: "Key not accepted",
  OutOfQuota: "Out of credit",
  Unavailable: "Unavailable",
};

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/** The page of the AI providers this server has keys for. */
export function ModelsPage() {
  const [switchedTo, setSwitchedTo] = useState<string | null>(null);
  return (
    <>
      <PageHead title="AI models">
        Which provider writes, for everyone using this Lapillos. The choice
        lasts after a restart.
      </PageHead>
      {switchedTo && (
        <p className="notice good" role="status">
          <strong>{switchedTo}</strong> writes from now on.
        </p>
      )}
      <section className="sheet" aria-label="Providers">
        <Providers onSwitched={setSwitchedTo} />
      </section>
    </>
  );
}

/** Opens over a map when writing ran out of credit, to go on from there with another provider. */
export function ModelsDialog({
  onClose,
  ranOut = null,
  onTryAgain,
}: {
  onClose: () => void;
  /** Set when writing has just run out of credit, to say so and offer the others. */
  ranOut?: RanOut | null;
  /** Writes what failed again, offered once another provider writes. */
  onTryAgain?: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  /** The provider switched to while the dialog was open, to say what happens next. */
  const [switchedTo, setSwitchedTo] = useState<string | null>(null);
  useEffect(() => {
    dialog.current?.showModal();
  }, []);
  const heading =
    ranOut && !switchedTo
      ? `${ranOut.provider ?? "The AI provider"} is out of credit`
      : "AI models";

  return (
    <dialog
      ref={dialog}
      className="models"
      aria-labelledby="models-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="models-title">{heading}</h2>
        <CloseButton onClose={onClose} autoFocus={!switchedTo} />
      </header>
      {switchedTo ? (
        <p role="status">
          <strong>{switchedTo}</strong> writes from now on, for everyone using
          this Lapillos.
          {ranOut &&
            !onTryAgain &&
            " Ask again on the card to write it with the new model."}
        </p>
      ) : ranOut ? (
        <p>
          Nothing was written. Switch to another provider to keep going, or add
          credit to the account and check it again.
        </p>
      ) : (
        <p>
          Choose which provider writes. The choice is for everyone using this
          Lapillos, and lasts after a restart.
        </p>
      )}
      <Providers onSwitched={setSwitchedTo} />
      {switchedTo && ranOut && onTryAgain && (
        <div className="models-actions">
          <button
            className="button primary"
            onClick={() => {
              onTryAgain();
              onClose();
            }}
          >
            Write it now
          </button>
        </div>
      )}
    </dialog>
  );
}

/**
 * The AI providers this server has keys for, and which one writes. Switching is for everyone using this Lapillos, and
 * lasts after a restart. Keys stay on the server: only names, models and states are shown.
 */
function Providers({ onSwitched }: { onSwitched: (provider: string) => void }) {
  const [models, setModels] = useState<ModelsView | null>(null);
  /** The provider being switched to or checked, and which. */
  const [working, setWorking] = useState<Working | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setModels(await getModels());
    } catch (e) {
      setError(messageOf(e));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  // Keys are checked when the server starts, and before a switch: follow along until each has an answer.
  const checking = models?.models.some((m) => m.state === "Checking") ?? false;
  useEffect(() => {
    if (!checking) return;
    const timer = setTimeout(() => void load(), CHECKING_EVERY);
    return () => clearTimeout(timer);
  }, [checking, load, models]);

  const use = async (provider: string) => {
    setWorking({ provider, action: "use" });
    setError(null);
    try {
      const { switched, models: now } = await switchModel(provider);
      setModels(now);
      if (switched) onSwitched(provider);
      else {
        const refused = now.models.find((m) => m.provider === provider);
        setError(
          `${provider} can't write yet${refused?.problem ? `: ${refused.problem}` : "."}`,
        );
      }
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setWorking(null);
    }
  };

  const check = async (provider: string) => {
    setWorking({ provider, action: "check" });
    setError(null);
    try {
      setModels(await checkModel(provider));
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setWorking(null);
    }
  };

  const others = models?.models.filter((m) => !m.current) ?? [];
  return (
    <>
      {models === null && !error && <p className="hint">Loading…</p>}
      {models && (
        <ul className="rows" aria-label="Providers">
          {models.models.map((m) => (
            <Provider
              key={m.provider}
              model={m}
              working={working}
              onUse={() => void use(m.provider)}
              onCheck={() => void check(m.provider)}
            />
          ))}
        </ul>
      )}
      {models && others.length === 0 && (
        <p className="hint">
          Only {models.current} has a key. To switch, give the server another
          provider’s key, such as <code>Gemini:ApiKey</code> or{" "}
          <code>Anthropic:ApiKey</code> in user secrets, and restart it.
        </p>
      )}
      {error && <p role="alert">{error}</p>}
    </>
  );
}

interface ProviderProps {
  model: ModelView;
  working: Working | null;
  onUse: () => void;
  onCheck: () => void;
}

function Provider({ model: m, working, onUse, onCheck }: ProviderProps) {
  const busy = working !== null;
  const mine = working?.provider === m.provider ? working.action : null;
  // Only a provider whose key has been accepted can write; the server checks again before switching if it must.
  const canUse =
    !m.current && (m.state === "Ready" || m.state === "Unavailable");
  const canCheck =
    m.state !== "Checking" && (m.state !== "Ready" || !m.current);
  return (
    <li data-state={m.state} aria-current={m.current || undefined}>
      <div className="model-name">
        <strong>{m.provider}</strong>
        <code>{m.model}</code>
      </div>
      <span className="model-state">
        {m.current ? `Writing now · ${STATE[m.state]}` : STATE[m.state]}
      </span>
      {m.problem && <p className="model-problem">{m.problem}</p>}
      {m.state === "OutOfQuota" && (
        <p className="model-note">
          Checking it again asks for a few words, which costs a fraction of a
          cent.
        </p>
      )}
      <div className="model-buttons">
        {canUse && (
          <button className="button small" onClick={onUse} disabled={busy}>
            {mine === "use" ? "Switching…" : "Use this one"}
          </button>
        )}
        {canCheck && (
          <button
            className="button plain small"
            onClick={onCheck}
            disabled={busy}
          >
            {mine === "check" ? "Checking…" : "Check again"}
          </button>
        )}
      </div>
    </li>
  );
}
