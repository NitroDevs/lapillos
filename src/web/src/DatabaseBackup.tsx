import { useEffect, useRef, useState } from "react";
import { CloseButton } from "./CloseButton";
import { ConceptError, downloadDatabaseBackup } from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/**
 * A backup of the whole database for an admin to keep, such as before an upgrade, with no access to the computer
 * Lapillos runs on. The copies kept in storage elsewhere, when they are set up, go on as they were.
 */
export function DatabaseBackup({ onClose }: { onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [making, setMaking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const download = async () => {
    setMaking(true);
    setError(null);
    setSaved(null);
    try {
      const { file, name } = await downloadDatabaseBackup();
      const url = URL.createObjectURL(file);
      const link = document.createElement("a");
      link.href = url;
      link.download = name;
      link.click();
      // Once the browser has taken the file.
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
      setSaved(name);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setMaking(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="models database-backup"
      aria-labelledby="database-backup-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="database-backup-title">Database backup</h2>
        <CloseButton onClose={onClose} />
      </header>
      <p>
        Download a copy of the whole database as it is now, such as before an
        upgrade. Lapillos checks the copy before it is downloaded.
      </p>
      <p className="models-note">
        It holds every Person and every journey, private ones too, with names
        and email addresses. Keep it somewhere only you can open.
      </p>
      <p className="models-note">
        To put it back, leave it beside the database as{" "}
        <code>restore.db.gz</code> and restart Lapillos.
      </p>
      {error && <p role="alert">{error}</p>}
      {saved && (
        <p className="models-note" role="status">
          Downloaded {saved}.
        </p>
      )}
      <div className="models-actions">
        <button
          className="primary"
          disabled={making}
          onClick={() => void download()}
        >
          {making ? "Making a backup…" : "Download database backup"}
        </button>
      </div>
    </dialog>
  );
}
