import { useEffect, useRef, useState } from "react";
import { CloseButton } from "./CloseButton";
import { DatabaseRestore } from "./DatabaseRestore";
import { ConceptError, downloadDatabaseBackup } from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/**
 * A backup of the whole database, and its journeys' images and PDFs, for an admin to keep, such as before an upgrade, with
 * no access to the computer Lapillos runs on, and putting one back. The copies kept in storage elsewhere, when they are set up, go on as they were.
 */
export function DatabaseBackup({ onClose }: { onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [making, setMaking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [restoring, setRestoring] = useState(false);
  const [saved, setSaved] = useState<string | null>(null);
  // Closing the dialog stops a backup still being made, so that nothing is downloaded after it has gone.
  const stop = useRef<AbortController | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
    return () => stop.current?.abort();
  }, []);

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
    <dialog
      ref={dialog}
      className="models database-backup"
      aria-labelledby="database-backup-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!restoring) onClose();
      }}
      onClose={() => {
        // Escape pressed again closes it in some browsers, whatever onCancel says.
        if (restoring) dialog.current?.showModal();
        else onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="database-backup-title">Database backup</h2>
        {!restoring && <CloseButton onClose={onClose} />}
      </header>
      <p>
        Download a copy of the whole database as it is now, with the images and
        PDFs in its journeys, such as before an upgrade. Lapillos checks the
        copy before it is downloaded.
      </p>
      <p className="models-note">
        It holds every Person and every journey, private ones too, with names
        and email addresses. Keep it somewhere only you can open.
      </p>
      {error && <p role="alert">{error}</p>}
      {saved && (
        <p className="models-note" role="status">
          Your browser is saving {saved}. Check that it finished before you rely
          on it.
        </p>
      )}
      <div className="models-actions">
        <button
          className="primary"
          disabled={making || restoring}
          onClick={() => void download()}
        >
          {making ? "Making a backup…" : "Download database backup"}
        </button>
      </div>
      <DatabaseRestore onBusy={setRestoring} />
    </dialog>
  );
}
