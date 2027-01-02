import { CloseButton } from "./CloseButton";
import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  fetchPublicPreview,
  type PublicPreview,
  putOnPublicList,
  shareJourney,
  takeOffPublicList,
  turnPublicLinkOff,
  turnPublicLinkOn,
  type PublicLink,
  type Sharing,
} from "./ai";
import { PUBLIC_LIST } from "./PublicList";

import { Preview, type PreviewNavigation } from "./Preview";
interface Props extends Omit<PreviewNavigation, "onTopic"> {
  /** Opens the topic, or says that the page doesn't have it: it may be new, or gone. */
  onTopic: (id: string) => boolean;
  journeyId: string;
  name: string;
  sharing: Sharing;
  onShared: (sharing: Sharing) => void;
  publicLink: PublicLink | null;
  onPublicLink: (link: PublicLink | null) => void;
  /** It is on the Public list, which only a journey with a public link can be. */
  listed: boolean;
  onListed: (listed: boolean) => void;
  /** Archived, it can't be put on the Public list. */
  archived: boolean;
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
  listed,
  onListed,
  archived,
  hasGoal = false,
  onTopic,
  onFile,
  onClose,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [asking, setAsking] = useState<"read" | "edit" | "linkOff" | null>(
    null,
  );
  const [preview, setPreview] = useState<PublicPreview | null>(null);
  /** Which button asked for the preview being read. */
  const [reading, setReading] = useState<"link" | "list" | null>(null);
  const dismiss = () => {
    setPreview(null);
    setError(null);
  };
  const [copied, setCopied] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  useEffect(() => {
    if (preview) {
      dialog.current?.querySelector("h2")?.focus();
      dialog.current?.scrollTo(0, 0);
    }
  }, [preview]);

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
  const review = async (from: "link" | "list") => {
    if (saving) return;
    setReading(from);
    await act(async () => {
      setPreview(await fetchPublicPreview(journeyId));
    });
    setReading(null);
  };
  /** A button that opens the preview. While it is read, disabling the one pressed would drop the focus. */
  const reviewButton = (from: "link" | "list", label: string) => (
    <button
      className="button"
      onClick={() => void review(from)}
      aria-disabled={reading === from}
      disabled={saving && reading !== from}
    >
      {reading === from ? "Reading what it shows…" : label}
    </button>
  );
  const linkOn = () =>
    act(async () => {
      onPublicLink(await turnPublicLinkOn(journeyId));
      setCopied(false);
      dismiss();
    });
  const list = (on: boolean) =>
    act(async () => {
      await (on ? putOnPublicList : takeOffPublicList)(journeyId);
      onListed(on);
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
        onListed(false);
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
        if (preview) dismiss();
        else if (asking) setAsking(null);
        else onClose();
      }}
    >
      {preview ? (
        <>
          <h2 tabIndex={-1} id="share-title">
            {publicLink
              ? `What the public link shows for “${preview.name}”`
              : `Make “${preview.name}” public?`}
          </h2>
          <p>
            {listed
              ? "It is on the Public list, so anyone who visits can read it without signing in."
              : "Anyone with the link can read it without signing in."}
          </p>
          <Preview
            data={preview}
            onTopic={(id) => {
              if (!onTopic(id))
                setError(
                  "The journey has changed, and that topic isn’t on this page’s map. Close this and look again.",
                );
            }}
            onFile={onFile}
            saving={saving}
          />
          {error && <p role="alert">{error}</p>}
          <div>
            {!publicLink && (
              <button className="button" disabled={saving} onClick={linkOn}>
                {saving ? "Turning on…" : "Make it public"}
              </button>
            )}
            <button className="button" disabled={saving} onClick={dismiss}>
              {publicLink ? "Done" : "Not now"}
            </button>
          </div>
        </>
      ) : asking === "linkOff" ? (
        <>
          <h2 tabIndex={-1} id="share-title">
            Turn off the public link?
          </h2>
          <p>
            Its address stops working for good, for anyone who has it. Turning
            the link on again makes a new address.
          </p>
          {listed && (
            <p>
              It also takes the journey off the Public list. Turning the link on
              again doesn’t put it back.
            </p>
          )}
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
          <h2 tabIndex={-1} id="share-title">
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
            <h2 tabIndex={-1} id="share-title">
              Share “{name}”
            </h2>
            <CloseButton onClose={onClose} autoFocus />
          </header>
          <p>
            Who can see it now: <strong>{SAYS[sharing]}</strong>
            {listed
              ? ", and any visitor, on the Public list"
              : publicLink && ", and anyone with the public link"}
            .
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
            {hasGoal && (
              <p className="hint">The journey’s goal shows there too.</p>
            )}
            <div>
              {publicLink ? (
                <>
                  <button className="button" onClick={copy} disabled={saving}>
                    {copied ? "Copied" : "Copy link"}
                  </button>
                  {reviewButton("link", "What it shows")}
                  <button
                    className="button plain danger"
                    onClick={() => setAsking("linkOff")}
                    disabled={saving}
                  >
                    Turn off…
                  </button>
                </>
              ) : (
                reviewButton("link", "Turn on the public link")
              )}
            </div>
          </section>
          {publicLink && (
            <section className="public-link" aria-labelledby="listing">
              <h3 id="listing">Public list</h3>
              <p>
                <span role="status">{listed ? "On it." : "Not on it."}</span>{" "}
                {listed ? "Anyone" : "On the list, anyone"} who visits this
                Lapillos sees the journey’s name, summary, goal, Subject and
                dates, and how many topics, connections and cross-links it has,
                and can open it without signing in.{" "}
                <a
                  className="link"
                  href={PUBLIC_LIST}
                  target="_blank"
                  rel="noopener"
                >
                  See the list
                </a>
              </p>
              {publicLink.personalText && (
                <p className="hint">
                  What the AI wrote from your own Sources is then open to any
                  visitor, not only to those you send the link to.
                </p>
              )}
              {listed ? (
                <p className="hint">
                  Taken off, its address on the list stops working. The public
                  link above goes on.
                </p>
              ) : (
                archived && (
                  <p className="hint">
                    It is archived. Bring it back before listing it.
                  </p>
                )
              )}
              <div>
                {reviewButton("list", "See what visitors can read")}
                <button
                  className="button"
                  onClick={() => {
                    if (!saving) void list(!listed);
                  }}
                  // While it saves, disabling it would drop the focus.
                  aria-disabled={saving}
                  disabled={archived && !listed}
                >
                  {listed ? "Take it off the list" : "Put it on the list"}
                </button>
              </div>
            </section>
          )}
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
