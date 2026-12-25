import { CloseButton } from "./CloseButton";
import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  shareJourney,
  turnPublicLinkOff,
  turnPublicLinkOn,
  type PublicLink,
  type Sharing,
} from "./ai";

interface Props {
  journeyId: string;
  name: string;
  sharing: Sharing;
  onShared: (sharing: Sharing) => void;
  publicLink: PublicLink | null;
  onPublicLink: (link: PublicLink | null) => void;
  /** The journey has a goal, which its public link shows too. */
  hasGoal?: boolean;
  onClose: () => void;
}

/** With no sign-in, the server gives only the path, to put after this page's own address. */
const wholeAddress = (link: string) =>
  link.startsWith("/") ? `${location.origin}${link}` : link;

const SAYS: Record<Sharing, string> = {
  private: "Only you",
  read: "Everyone can read it",
  edit: "Everyone can read it and add to it",
};

/** What each wider choice lets others do, said before they're asked to confirm it. */
const LETS: Record<"read" | "edit", string> = {
  read: "Everyone with a sign-in can open it, read every Concept, play its Replay and export it. They can't add to it.",
  edit: "Everyone with a sign-in can open it and add to it as you can: explore, ask, highlight and write afresh, at their own cost. Only you can delete it.",
};

const WIDER: Record<Sharing, ("read" | "edit")[]> = {
  private: ["read", "edit"],
  read: ["edit"],
  edit: [],
};

/**
 * Shares a journey with every Person, those invited later too. Sharing only widens, so each step is asked about first,
 * and the choices narrower than what it has are not offered.
 */
export function ShareJourney({
  journeyId,
  name,
  sharing,
  onShared,
  publicLink,
  onPublicLink,
  hasGoal = false,
  onClose,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [asking, setAsking] = useState<"read" | "edit" | "linkOff" | null>(
    null,
  );
  const [copied, setCopied] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const act = async (doing: () => Promise<void>) => {
    setSaving(true);
    setError(null);
    try {
      await doing();
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    } finally {
      setSaving(false);
    }
  };
  const linkOn = () =>
    act(async () => {
      onPublicLink(await turnPublicLinkOn(journeyId));
      setCopied(false);
    });
  const copy = () =>
    act(async () => {
      await navigator.clipboard.writeText(wholeAddress(publicLink!.link));
      setCopied(true);
    });

  const confirm = async () => {
    if (!asking) return;
    setSaving(true);
    setError(null);
    try {
      if (asking === "linkOff") {
        await turnPublicLinkOff(journeyId);
        onPublicLink(null);
      } else {
        await shareJourney(journeyId, asking);
        onShared(asking);
      }
      setAsking(null);
    } catch (e) {
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm share"
      aria-labelledby="share-title"
      onCancel={(e) => {
        e.preventDefault();
        if (saving) return;
        if (asking) setAsking(null);
        else onClose();
      }}
    >
      {asking === "linkOff" ? (
        <>
          <h2 id="share-title">Turn off the public link?</h2>
          <p>
            Its address stops working for good, for anyone who has it. Turning
            the link on again makes a new address.
          </p>
          {error && <p role="alert">{error}</p>}
          <div>
            <button
              className="button destroy"
              onClick={confirm}
              disabled={saving}
            >
              {saving ? "Turning off…" : "Turn off"}
            </button>
            <button
              className="button"
              onClick={() => setAsking(null)}
              disabled={saving}
              autoFocus
            >
              Keep it on
            </button>
          </div>
        </>
      ) : asking ? (
        <>
          <h2 id="share-title">
            {asking === "read"
              ? `Let everyone read “${name}”?`
              : `Let everyone add to “${name}”?`}
          </h2>
          <p>{LETS[asking]}</p>
          <p>
            This shares it with every Person here, including those invited
            later. It can be widened later, but never narrowed or undone.
          </p>
          {error && <p role="alert">{error}</p>}
          <div>
            <button
              className="button destroy"
              onClick={confirm}
              disabled={saving}
            >
              {saving
                ? "Sharing…"
                : asking === "read"
                  ? "Share to read"
                  : "Share to add to"}
            </button>
            <button
              className="button"
              onClick={() => setAsking(null)}
              disabled={saving}
              autoFocus
            >
              Not now
            </button>
          </div>
        </>
      ) : (
        <>
          <header className="dialog-heading">
            <h2 id="share-title">Share “{name}”</h2>
            <CloseButton onClose={onClose} autoFocus />
          </header>
          <p>
            Who can see it now: <strong>{SAYS[sharing]}</strong>.
          </p>
          {WIDER[sharing].length === 0 ? (
            <p>It is shared as widely as it can be.</p>
          ) : (
            <p>
              Sharing is with everyone or nobody, and once shared it stays
              shared.
            </p>
          )}
          <section className="public-link" aria-labelledby="public-link">
            <h3 id="public-link">Public link</h3>
            {publicLink ? (
              <>
                <p>
                  Anyone with this address can read it, without signing in. They
                  see the map and the text, and nothing of who read it.
                </p>
                <input
                  readOnly
                  value={wholeAddress(publicLink.link)}
                  aria-label="The public link"
                  onFocus={(e) => e.target.select()}
                />
              </>
            ) : (
              <p>
                Off. Turned on, it gives an address anyone can read this at,
                without signing in.
              </p>
            )}
            {publicLink?.personalText && (
              <p className="hint">
                It leaves out the text it cites from your own Sources, but the
                AI’s own words may still say what they said.
              </p>
            )}
            {hasGoal && (
              <p className="hint">The journey’s goal shows there too.</p>
            )}
            <div>
              {publicLink ? (
                <>
                  <button className="button" onClick={copy} disabled={saving}>
                    {copied ? "Copied" : "Copy link"}
                  </button>
                  <button
                    className="button plain danger"
                    onClick={() => setAsking("linkOff")}
                    disabled={saving}
                  >
                    Turn off…
                  </button>
                </>
              ) : (
                <button className="button" onClick={linkOn} disabled={saving}>
                  Turn on the public link
                </button>
              )}
            </div>
          </section>
          {error && <p role="alert">{error}</p>}
          <div>
            {WIDER[sharing].map((wider) => (
              <button
                key={wider}
                className="button danger"
                onClick={() => setAsking(wider)}
              >
                {SAYS[wider]}…
              </button>
            ))}
          </div>
        </>
      )}
    </dialog>
  );
}
