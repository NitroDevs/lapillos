import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  checkBackup,
  checkReplacedDatabase,
  discardBackup,
  fetchDatabase,
  fetchReplacedDatabases,
  RefusedError,
  restoreBackup,
  SignInExpiredError,
  type ReplacedDatabase,
  type RestorePreview,
} from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

const counted = (n: number, one: string, many: string) =>
  `${n.toLocaleString()} ${n === 1 ? one : many}`;

const at = (time: string, timeStyle: "short" | "medium" = "short") =>
  new Date(time).toLocaleString(undefined, { dateStyle: "medium", timeStyle });

const pause = (ms: number) =>
  new Promise((resolve) => {
    setTimeout(resolve, ms);
  });

/** How long the server may take to start again before the reader is told to look at it: writing underway may hold it. */
const PATIENCE = 120_000;

/** How long one question to it may go unanswered. */
const ANSWER_WITHIN = 10_000;

/** How long the answer to confirming may take, before asking how it went instead. */
const CONFIRM_WITHIN = 30_000;

type Step =
  | { name: "choose" }
  | { name: "checking" }
  | { name: "confirm"; preview: RestorePreview }
  | { name: "restoring" }
  /** The server hasn't said how it went, so the page may no longer show the database in use. */
  | { name: "unsure" }
  | { name: "done" };

/**
 * Puts a backup back in the place of the whole database: chosen, checked by the server, and only then confirmed. The
 * database it replaces is kept, and is put back the same way. From then on a dialog with no way out covers the page, as
 * nothing on it is of use until the server has started again.
 */
export function DatabaseRestore() {
  const [step, setStep] = useState<Step>({ name: "choose" });
  const [error, setError] = useState<string | null>(null);
  const [replaced, setReplaced] = useState<ReplacedDatabase[]>([]);
  const stop = useRef<AbortController | null>(null);
  const file = useRef<HTMLInputElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  /** The backup checked and not confirmed, which takes room on the server until it is dropped. */
  const waiting = useRef<string | null>(null);
  const discard = () => {
    // One that stays is dropped with the next check, or when the server starts.
    if (waiting.current) discardBackup(waiting.current).catch(console.warn);
    waiting.current = null;
  };

  useEffect(() => {
    // Without the list, a backup can still be put back.
    fetchReplacedDatabases().then(setReplaced, console.warn);
    return () => {
      stop.current?.abort();
      discard();
    };
  }, []);

  const left =
    step.name === "restoring" || step.name === "unsure" || step.name === "done";
  useEffect(() => {
    if (!left) return;
    dialog.current?.showModal();
    // Back would show a page from the database being replaced, and take this dialog with it.
    const address = window.location.href;
    const stay = (e: PopStateEvent) => {
      e.stopImmediatePropagation();
      history.pushState(null, "", address);
    };
    window.addEventListener("popstate", stay, { capture: true });
    return () =>
      window.removeEventListener("popstate", stay, { capture: true });
  }, [left]);

  const check = async (
    ask: (signal: AbortSignal) => Promise<RestorePreview>,
  ) => {
    const controller = new AbortController();
    stop.current = controller;
    setError(null);
    setStep({ name: "checking" });
    try {
      const preview = await ask(controller.signal);
      waiting.current = preview.id;
      if (controller.signal.aborted) discard();
      else setStep({ name: "confirm", preview });
    } catch (e) {
      if (controller.signal.aborted) return;
      setError(messageOf(e));
      setStep({ name: "choose" });
    }
  };

  const restore = async (preview: RestorePreview) => {
    setError(null);
    setStep({ name: "restoring" });
    waiting.current = null;
    // Only when nothing has changed for certain is the rest of the page of use again.
    const unchanged = (why: string) => {
      setError(why);
      setStep({ name: "choose" });
    };
    try {
      await restoreBackup(preview.id, AbortSignal.timeout(CONFIRM_WITHIN));
    } catch (e) {
      if (e instanceof RefusedError || e instanceof SignInExpiredError) {
        unchanged(e.message);
        return;
      }
      // The answer was lost, not the question: the server may be putting it back all the same.
    }
    const until = Date.now() + PATIENCE;
    while (Date.now() < until) {
      await pause(1000);
      // It answers nothing while it starts again.
      const status = await fetchDatabase(
        AbortSignal.timeout(ANSWER_WITHIN),
      ).catch(() => null);
      if (status?.restored?.id !== preview.id) continue;
      if (status.restored.done) setStep({ name: "done" });
      else
        unchanged(
          "The backup couldn't be put in place, so the database is as it was. The server's log says why.",
        );
      return;
    }
    setStep({ name: "unsure" });
  };

  return (
    <section className="sheet" aria-labelledby="restore-title">
      <h2 id="restore-title">Put a backup back</h2>
      {error && <p role="alert">{error}</p>}
      {step.name === "choose" && (
        <>
          <p className="hint">
            Choose a backup downloaded here, or a copy of the database. Lapillos
            checks it and shows what is in it before anything changes.
          </p>
          <input
            ref={file}
            type="file"
            aria-label="Backup to put back"
            accept=".tar,.gz,.db"
            hidden
            onChange={(e) => {
              const chosen = e.target.files?.[0];
              e.target.value = "";
              if (chosen) void check((signal) => checkBackup(chosen, signal));
            }}
          />
          <button className="button" onClick={() => file.current?.click()}>
            Choose a backup…
          </button>
          {replaced.length > 0 && (
            <>
              <p className="hint">
                Kept from before a backup was put back, to undo it:
              </p>
              <ul className="rows">
                {replaced.map((r) => (
                  <li key={r.name}>
                    <span>The database replaced {at(r.at)}</span>
                    <button
                      className="button small"
                      aria-label={`Put it back… The database replaced ${at(r.at, "medium")}`}
                      onClick={() =>
                        void check((signal) =>
                          checkReplacedDatabase(r.name, signal),
                        )
                      }
                    >
                      Put it back…
                    </button>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
      {step.name === "checking" && (
        <p className="hint" role="status">
          Sending and checking the backup…
        </p>
      )}
      {step.name === "confirm" && (
        <>
          <p role="status">
            It holds {counted(step.preview.journeys, "journey", "journeys")} and{" "}
            {counted(step.preview.people, "Person", "People")}
            {step.preview.lastChanged &&
              `, last changed ${at(step.preview.lastChanged)}`}
            .
          </p>
          <p>
            Everything in Lapillos goes back to how it was then, for everyone:
            journeys, People and what they may do, public links, passkeys and
            agent tokens, ones removed since too. Anything newer is no longer
            there. The database in use now is kept, so you can undo this here.
          </p>
          {step.preview.filesMissing > 0 && (
            <p className="hint warning">
              {step.preview.filesMissing} of its{" "}
              {counted(step.preview.files, "image or PDF", "images and PDFs")}{" "}
              {step.preview.filesMissing === 1 ? "is" : "are"} neither in the
              backup nor here, and won't show.
            </p>
          )}
          {!step.preview.staysAdmin && (
            <p className="hint warning">
              You aren't an admin in this backup. Afterwards only an admin it
              names can undo this.
            </p>
          )}
          <p className="hint">
            Lapillos starts again, which takes a few seconds. Text being written
            is lost
            {step.preview.signsOut &&
              ", and everyone else has to sign in again"}
            .
          </p>
          <div className="models-actions">
            <button
              className="button destroy"
              onClick={() => void restore(step.preview)}
            >
              Put this backup back
            </button>
            <button
              className="button"
              onClick={() => {
                discard();
                setStep({ name: "choose" });
              }}
            >
              Cancel
            </button>
          </div>
        </>
      )}
      {left && (
        <dialog
          ref={dialog}
          className="dialog"
          aria-labelledby="restoring-title"
          onCancel={(e) => e.preventDefault()}
          // Escape pressed again closes it in some browsers, whatever onCancel says.
          onClose={() => dialog.current?.showModal()}
        >
          <h2 id="restoring-title">Putting the backup back</h2>
          {step.name === "restoring" && (
            <p role="status">Lapillos is starting again…</p>
          )}
          {step.name === "unsure" && (
            <>
              <p role="alert">
                Lapillos hasn’t said whether the backup is in place, and it may
                still be starting. Look at the server’s log, then load the page
                again to see what is there.
              </p>
              <button
                className="button primary"
                onClick={() => window.location.assign("/")}
              >
                Load the page again
              </button>
            </>
          )}
          {step.name === "done" && (
            <>
              <p role="status">The backup is in place.</p>
              {/* Loaded afresh, as nothing on the page is from this database. */}
              <button
                className="button primary"
                onClick={() => window.location.assign("/")}
              >
                Open Lapillos
              </button>
            </>
          )}
        </dialog>
      )}
    </section>
  );
}
