import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  databaseCopyUrl,
  fetchDatabase,
  onDatabaseHeld,
  RefusedError,
  replaceDatabase,
  type DatabaseStatus,
} from "./ai";
import { Logo } from "./Logo";

const WHY: Record<NonNullable<DatabaseStatus["problem"]>, string> = {
  unstamped:
    "It was made by an earlier build of Lapillos, from before databases had a version.",
  older:
    "It was made by an earlier build of Lapillos, and this one has no way to bring it up to date.",
  newer: "It was made by a newer build of Lapillos than this one.",
  unreadable: "It isn't a database Lapillos can read.",
  otherMigrations:
    "This build can't verify the database's migration history. A different branch of Lapillos may have made or upgraded it. Try opening it with that build to keep working with your journeys.",
  upgradeFailed:
    "This build of Lapillos tried to bring it up to date, and a step of the upgrade failed. The database is as it was: a build with that step fixed will upgrade it, and starting Lapillos again tries once more.",
};

const sizeOf = (bytes: number) =>
  bytes < 1_000_000
    ? `${Math.max(1, Math.round(bytes / 1000))} KB`
    : `${(bytes / 1_000_000).toFixed(1)} MB`;

const dayOf = (date: string) =>
  new Date(date).toLocaleString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
    hour: "numeric",
    minute: "2-digit",
  });

/**
 * Shows the app, unless the server can't use its database: then, what is wrong, and how to get going again without
 * leaving the app. The server answers nothing else until a choice is made.
 */
export function DatabaseGate({ children }: { children: React.ReactNode }) {
  const [held, setHeld] = useState<DatabaseStatus | null>(null);
  const [checked, setChecked] = useState(false);

  useEffect(() => {
    // An older server has no such request, and goes on as before.
    fetchDatabase()
      .then(
        (status) => setHeld(status.state === "held" ? status : null),
        () => setHeld(null),
      )
      .finally(() => setChecked(true));
    return onDatabaseHeld(setHeld);
  }, []);

  if (held) return <DatabaseHeld status={held} />;
  return checked ? children : null;
}

function DatabaseHeld({ status }: { status: DatabaseStatus }) {
  /** Deleting asks twice. */
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  const [working, setWorking] = useState<"rename" | "delete" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<DatabaseStatus | null>(null);
  /** With sign-in on, the choices need the code from the server's log, as nobody can be looked up meanwhile. */
  const [askingCode, setAskingCode] = useState(!!status.codeRequired);
  const [code, setCode] = useState("");
  const codeInput = useRef<HTMLInputElement>(null);

  const failure =
    status.problem === "upgradeFailed" ? status.upgradeFailure : null;

  useEffect(() => {
    document.title = "Database · Lapillos";
  }, []);

  const replace = async (how: "rename" | "delete") => {
    setWorking(how);
    setError(null);
    try {
      setDone(await replaceDatabase(how, status.file, code));
    } catch (e) {
      // A server that doesn't say in its status that it needs the code says so now.
      if (e instanceof RefusedError && e.code === "codeRequired") {
        setAskingCode(true);
        requestAnimationFrame(() => codeInput.current?.focus());
      }
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    } finally {
      setWorking(null);
    }
  };

  if (done) {
    const renamedTo = done.replaced?.renamedTo;
    return (
      <main className="gate-page">
        <div className="gate-card">
          <Logo />
          <h1>Lapillos has a new database</h1>
          <p role="status">
            {renamedTo ? (
              <>
                The old one is kept beside it as <code>{renamedTo}</code>.
              </>
            ) : (
              "The old one is deleted."
            )}
          </p>
          <div className="database-choices">
            <button className="primary" onClick={() => location.assign("/")}>
              Start exploring
            </button>
          </div>
        </div>
      </main>
    );
  }

  return (
    <main className="gate-page">
      <div className="gate-card">
        <Logo />
        <h1>Lapillos can't use its database</h1>
        <p>
          {(status.problem && WHY[status.problem]) ?? status.message} This build
          reads version {status.supportedVersion}
          {status.version ? `; the database is version ${status.version}` : ""}.
          Lapillos hasn't changed it, and won't until you choose what to do.
        </p>
        <dl>
          <dt>File</dt>
          <dd>
            <code>{status.file}</code>
          </dd>
          {status.size !== null && (
            <>
              <dt>Size</dt>
              <dd>{sizeOf(status.size)}</dd>
            </>
          )}
          {status.modifiedAt && (
            <>
              <dt>Last changed</dt>
              <dd>{dayOf(status.modifiedAt)}</dd>
            </>
          )}
          {failure && (
            <>
              <dt>Failed step</dt>
              <dd>
                Version {failure.step} to {failure.step + 1}, on{" "}
                {dayOf(failure.at)}
              </dd>
              <dt>Why</dt>
              <dd>{failure.reason}</dd>
            </>
          )}
        </dl>

        {status.problem === "otherMigrations" && status.message && (
          <details>
            <summary>Migration details</summary>
            <p>{status.message}</p>
          </details>
        )}
        <h2>To get going again</h2>
        <p>
          {failure
            ? "Waiting for a fixed build keeps everything. Downloading a copy is safe. Either other choice starts a new, empty database: its journeys and People aren't carried over."
            : "Either choice starts a new, empty database. Its journeys aren't carried over."}
        </p>
        {askingCode && (
          <label className="database-code">
            <span>
              <strong>Code from the server's log</strong>
              <span>
                Lapillos signs people in, but can't tell who is an admin while
                it can't use its database.
              </span>
            </span>
            <input
              ref={codeInput}
              value={code}
              onChange={(e) => setCode(e.target.value)}
              autoComplete="off"
              spellCheck={false}
              placeholder="12 letters and digits"
            />
          </label>
        )}
        <ul className="database-options">
          <li>
            <div>
              <strong>Download a copy</strong>
              <span>
                The database as it is, zipped, to keep wherever you like.
              </span>
            </div>
            <a className="button" href={databaseCopyUrl(code)} download>
              Download
            </a>
          </li>
          <li>
            <div>
              <strong>Keep it, and start a new one</strong>
              <span>
                It's renamed, with its version and today's date, and kept beside
                the new one. A build of Lapillos that reads it can export its
                journeys, to import here.
              </span>
            </div>
            <button
              className="primary"
              disabled={!!working}
              onClick={() => void replace("rename")}
            >
              {working === "rename" ? "Starting…" : "Keep it"}
            </button>
          </li>
          <li>
            <div>
              <strong>Delete it, and start a new one</strong>
              <span>
                Its journeys, and the record of what the AI cost, are gone for
                good.
              </span>
            </div>
            {confirmingDelete ? (
              <span className="database-confirm">
                <button
                  className="danger"
                  disabled={!!working}
                  onClick={() => void replace("delete")}
                >
                  {working === "delete" ? "Deleting…" : `Delete ${status.file}`}
                </button>
                <button
                  disabled={!!working}
                  onClick={() => setConfirmingDelete(false)}
                >
                  Cancel
                </button>
              </span>
            ) : (
              <button
                disabled={!!working}
                onClick={() => setConfirmingDelete(true)}
              >
                Delete it
              </button>
            )}
          </li>
        </ul>
        {error && <p role="alert">{error}</p>}
        <p className="database-more">
          {failure
            ? "The full error is in the server's log."
            : "Or stop Lapillos and start the build that made it."}{" "}
          docs/database-versions.md says more.
        </p>
      </div>
    </main>
  );
}
