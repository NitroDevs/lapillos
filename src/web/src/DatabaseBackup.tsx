import { useEffect, useRef, useState } from "react";
import { PageHead } from "./PageHead";
import { DatabaseRestore } from "./DatabaseRestore";
import { ConceptError, downloadDatabaseBackup } from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/**
 * The page of a backup of the whole database, and its journeys' images and PDFs, for an admin to keep, such as before an upgrade, with
 * no access to the computer Lapillos runs on, and putting one back. The copies kept in storage elsewhere, when they are set up, go on as they were.
 */
export function DatabaseBackup() {
  const [making, setMaking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [saved, setSaved] = useState<string | null>(null);
  // Leaving the page stops a backup still being made, so that nothing is downloaded after it has gone.
  const stop = useRef<AbortController | null>(null);

  useEffect(() => () => stop.current?.abort(), []);

  const download = async () => {
    stop.current?.abort();
    const controller = new AbortController();
    stop.current = controller;
    setMaking(true);
    setError(null);
    setSaved(null);
    try {
      const { file, name } = await downloadDatabaseBackup(controller.signal);
      if (controller.signal.aborted) return;
      const url = URL.createObjectURL(file);
      const link = document.createElement("a");
      link.href = url;
      link.download = name;
      link.click();
      // Once the browser has taken the file.
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
      setSaved(name);
    } catch (e) {
      if (controller.signal.aborted) return;
      setError(messageOf(e));
    } finally {
      if (!controller.signal.aborted) setMaking(false);
    }
  };

  return (
    <>
      <PageHead title="Database backup">
        A copy of everything in this Lapillos, to keep, and to put back.
      </PageHead>
      <section className="sheet" aria-labelledby="backup-download">
        <h2 id="backup-download">Download a backup</h2>
        <p>
          The whole database as it is now, with the images and PDFs in its
          journeys, such as before an upgrade. Lapillos checks the copy before
          it is downloaded.
        </p>
        <p className="hint">
          It holds every Person and every journey, private ones too, with names
          and email addresses. Keep it somewhere only you can open.
        </p>
        {error && <p role="alert">{error}</p>}
        {saved && (
          <p className="notice good" role="status">
            Your browser is saving {saved}. Check that it finished before you
            rely on it.
          </p>
        )}
        <button
          className="button primary"
          disabled={making}
          onClick={() => void download()}
        >
          {making ? "Making a backup…" : "Download database backup"}
        </button>
      </section>
      <DatabaseRestore />
    </>
  );
}
