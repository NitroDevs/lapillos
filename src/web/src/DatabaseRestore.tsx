import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  checkBackup,
  checkReplacedDatabase,
  fetchDatabase,
  fetchReplacedDatabases,
  restoreBackup,
  type ReplacedDatabase,
  type RestorePreview,
} from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

const counted = (n: number, one: string, many: string) =>
  `${n.toLocaleString()} ${n === 1 ? one : many}`;

const at = (time: string) =>
  new Date(time).toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });

const pause = (ms: number) =>
  new Promise((resolve) => {
    setTimeout(resolve, ms);
  });

/** How long the server may take to start again before the reader is told to look at it: writing underway may hold it. */
const PATIENCE = 120_000;

type Step =
  | { name: "choose" }
  | { name: "checking" }
  | { name: "confirm"; preview: RestorePreview }
  | { name: "restoring" }
  | { name: "done" };

/**
 * Puts a backup back in the place of the whole database: chosen, checked by the server, and only then confirmed. The
 * database it replaces is kept, and is put back the same way.
 */
export function DatabaseRestore({
  onBusy,
}: {
  /** While the server starts again, the dialog has to stay. */
  onBusy: (busy: boolean) => void;
}) {
  const [step, setStep] = useState<Step>({ name: "choose" });
  const [error, setError] = useState<string | null>(null);
  const [replaced, setReplaced] = useState<ReplacedDatabase[]>([]);
  const stop = useRef<AbortController | null>(null);
  const file = useRef<HTMLInputElement>(null);

  useEffect(() => {
    // Without the list, a backup can still be put back.
    fetchReplacedDatabases().then(setReplaced, console.warn);
    return () => stop.current?.abort();
  }, []);

  const check = async (
    ask: (signal: AbortSignal) => Promise<RestorePreview>,
  ) => {
    const controller = new AbortController();
    stop.current = controller;
    setError(null);
    setStep({ name: "checking" });
    try {
      const preview = await ask(controller.signal);
      if (!controller.signal.aborted) setStep({ name: "confirm", preview });
    } catch (e) {
      if (controller.signal.aborted) return;
      setError(messageOf(e));
      setStep({ name: "choose" });
    }
  };

  const restore = async (preview: RestorePreview) => {
    setError(null);
    setStep({ name: "restoring" });
    onBusy(true);
    try {
      await restoreBackup(preview.id);
      const until = Date.now() + PATIENCE;
      for (;;) {
        await pause(1000);
        // It answers nothing while it starts again.
        const restored = (await fetchDatabase().catch(() => null))?.restored;
        if (restored?.id === preview.id) {
          if (!restored.done)
            throw new ConceptError(
              "The backup couldn't be put in place, so the database is as it was. The server's log says why.",
            );
          setStep({ name: "done" });
          return;
        }
        if (Date.now() > until)
          throw new ConceptError(
            "Lapillos hasn't started again yet. Look at the server's log, then load this page again.",
          );
      }
    } catch (e) {
      setError(messageOf(e));
      setStep({ name: "choose" });
      onBusy(false);
    }
  };

  return (
    <section className="database-restore" aria-labelledby="restore-title">
      <h3 id="restore-title">Put a backup back</h3>
      {error && <p role="alert">{error}</p>}
      {step.name === "choose" && (
        <>
          <p className="models-note">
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
          <div className="models-actions">
            <button className="quiet" onClick={() => file.current?.click()}>
              Choose a backup…
            </button>
          </div>
          {replaced.length > 0 && (
            <>
              <p className="models-note">
                Kept from before a backup was put back, to undo it:
              </p>
              <ul>
                {replaced.map((r) => (
                  <li key={r.name}>
                    <span>The database replaced {at(r.at)}</span>
                    <button
                      className="quiet"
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
        <p className="models-note" role="status">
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
            <p className="models-warning">
              {step.preview.filesMissing} of its{" "}
              {counted(step.preview.files, "image or PDF", "images and PDFs")}{" "}
              {step.preview.filesMissing === 1 ? "is" : "are"} neither in the
              backup nor here, and won't show.
            </p>
          )}
          {!step.preview.staysAdmin && (
            <p className="models-warning">
              You aren't an admin in this backup. Afterwards only an admin it
              names can undo this.
            </p>
          )}
          <p className="models-note">
            Lapillos starts again, which takes a few seconds. Text being written
            is lost, and everyone else has to sign in again.
          </p>
          <div className="models-actions">
            <button
              className="quiet"
              onClick={() => setStep({ name: "choose" })}
            >
              Cancel
            </button>
            <button
              className="primary"
              onClick={() => void restore(step.preview)}
            >
              Put this backup back
            </button>
          </div>
        </>
      )}
      {step.name === "restoring" && (
        <p className="models-note" role="status">
          Putting the backup back. Lapillos is starting again…
        </p>
      )}
      {step.name === "done" && (
        <>
          <p role="status">The backup is in place.</p>
          <div className="models-actions">
            {/* Loaded afresh, as nothing on the page is from this database. */}
            <button
              className="primary"
              onClick={() => window.location.assign("/")}
            >
              Open Lapillos
            </button>
          </div>
        </>
      )}
    </section>
  );
}
