import { Diagram } from "./Diagram";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { StoneActionsContext } from "./actions";
import {
  AssetInUse,
  ConceptError,
  journeyAssets,
  type AssetUse,
  type JourneyAsset,
} from "./ai";
import { CloseButton } from "./CloseButton";
import { assetImage } from "./picture";

interface Props {
  savedId?: string;
  journeyId: string;
  publicToken?: string;
  concept: AssetUse;
  concepts: AssetUse[];
  onClose: () => void;
}

export function JourneyAssets({
  savedId,
  journeyId,
  publicToken,
  concept,
  concepts,
  onClose,
}: Props) {
  const { canEdit, isOwner, lockedBy } = useContext(StoneActionsContext);
  const api = useMemo(
    () => journeyAssets(journeyId, publicToken),
    [journeyId, publicToken],
  );
  const dialog = useRef<HTMLDialogElement>(null);
  const [items, setItems] = useState<JourneyAsset[]>();
  const [all, setAll] = useState(false);
  const [selected, setSelected] = useState(savedId);
  const [adding, setAdding] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [deleting, setDeleting] = useState<AssetUse[]>();
  const [missing, setMissing] = useState(false);
  const item = items?.find((a) => a.id === selected);
  const linked = items?.filter((a) =>
    a.concepts.some((c) => c.id === concept.id),
  );
  const shown = all ? items : linked;
  const available = concepts.filter(
    (c) => !item?.concepts.some((use) => use.id === c.id),
  );
  useEffect(() => {
    const view = dialog.current!;
    view.showModal();
    const controller = new AbortController();
    void api
      .list(controller.signal)
      .then(setItems)
      .catch((e: unknown) => {
        if (!controller.signal.aborted) setError(message(e));
      });
    return () => {
      controller.abort();
      view.close();
    };
  }, [api]);

  function show(id?: string) {
    setError("");
    setDeleting(undefined);
    setMissing(false);
    setSelected(id);
    setAdding(false);
    dialog.current?.scrollTo(0, 0);
  }
  async function change(operation: () => Promise<JourneyAsset | undefined>) {
    setBusy(true);
    setError("");
    try {
      const updated = await operation();
      setItems((current) => {
        const list = current ?? [];
        if (!updated) return list.filter((a) => a.id !== selected);
        return list.some((a) => a.id === updated.id)
          ? list.map((a) =>
              // Only a list or a look says whether the file is there: a change to the Asset leaves that as it was.
              a.id === updated.id
                ? { fileMissing: a.fileMissing, ...updated }
                : a,
            )
          : [...list, updated];
      });
      show(updated?.id);
    } catch (e) {
      if (e instanceof AssetInUse) {
        setDeleting(e.concepts);
        setError("The links changed. Check the Concepts before deleting.");
      } else setError(message(e));
    } finally {
      setBusy(false);
    }
  }
  function remove(id: string, confirmed: AssetUse[]) {
    void change(async () => {
      // Only confirm the links the reader just saw. A changed list gets its own prompt.
      try {
        await api.remove(id);
      } catch (e) {
        if (
          !(e instanceof AssetInUse) ||
          e.concepts.length !== confirmed.length ||
          !e.concepts.every((use) => confirmed.some((c) => c.id === use.id))
        )
          throw e;
        await api.remove(id, confirmed.length);
      }
      return undefined;
    });
  }
  return (
    <dialog
      ref={dialog}
      className="models journey-assets"
      aria-labelledby="asset-heading"
      onCancel={(e) => {
        // Closing the file picker with nothing chosen sends a cancel event up here from its field.
        if (e.target !== e.currentTarget) return;
        e.preventDefault();
        if (!busy) onClose();
      }}
      onClose={(e) => {
        // An enlarged Diagram is a dialog inside this one, and React hands its close up here.
        if (e.target !== e.currentTarget) return;
        // Escape pressed again closes it in some browsers, whatever onCancel says.
        if (busy) dialog.current?.showModal();
        else onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="asset-heading">
          {item?.title ?? (adding ? "Add an image or PDF" : "Assets")}
        </h2>
        <CloseButton
          onClose={() => {
            if (!busy) onClose();
          }}
        />
      </header>
      {savedId && item?.id === savedId && (
        <p role="status">Saved as an Asset</p>
      )}
      {lockedBy && <p>{lockedBy} has locked this journey for editing.</p>}
      <fieldset disabled={busy}>
        {(item || adding) && (
          <button className="quiet" onClick={() => show()}>
            ← Back to Assets
          </button>
        )}
        {adding && canEdit ? (
          <form
            className="asset-upload"
            onSubmit={(event) => {
              event.preventDefault();
              const form = new FormData(event.currentTarget);
              const file = form.get("file");
              const title = form.get("title");
              if (!(file instanceof File)) return;
              void change(async () => {
                const pdf =
                  file.type === "application/pdf" ||
                  (!file.type && /\.pdf$/i.test(file.name));
                if (pdf && file.size > 5 * 1024 * 1024)
                  throw new ConceptError("Choose a PDF no larger than 5 MB.");
                if (
                  !pdf &&
                  ![
                    "image/jpeg",
                    "image/png",
                    "image/gif",
                    "image/webp",
                  ].includes(file.type)
                )
                  throw new ConceptError(
                    "Choose a PDF or a JPEG, PNG, GIF or WebP image.",
                  );
                return api.add(
                  pdf ? file : await assetImage(file),
                  typeof title === "string" ? title : "",
                  concept.id,
                );
              });
            }}
          >
            <p>
              Link an image or PDF to <strong>{concept.name}</strong>. Both
              start personal and stay off public links.
            </p>
            <label>
              Image or PDF
              <input
                name="file"
                type="file"
                accept="image/jpeg,image/png,image/gif,image/webp,application/pdf,.pdf"
                required
              />
            </label>
            <small>
              Images are saved as stills without photo metadata and resized if
              large. PDFs up to 5 MB keep the original file, including metadata.
              Uploading a PDF won’t send it to AI.
            </small>
            <label>
              Title (optional)
              <input
                name="title"
                maxLength={120}
                placeholder="Use the file name"
              />
            </label>
            <button>Save as Asset</button>
          </form>
        ) : item ? (
          <>
            {item.kind === "Diagram" && item.text ? (
              <SavedDiagram
                item={item}
                text={item.text}
                isPublic={!!publicToken}
              />
            ) : item.fileMissing ? (
              <p role="status">
                This {item.kind === "Document" ? "PDF" : "image"}’s file is
                missing from the server.
              </p>
            ) : item.kind === "Document" ? (
              <p>
                <a href={item.url} target="_blank" rel="noreferrer">
                  Open PDF in a new tab
                </a>
                {isOwner && canEdit && item.visibility === "personal" && (
                  <small>
                    {" "}
                    Making this PDF public shares the entire original file,
                    including metadata.
                  </small>
                )}
              </p>
            ) : missing ? (
              <p role="alert">This image is unavailable.</p>
            ) : (
              <a href={item.url} target="_blank" rel="noreferrer">
                <img
                  className="asset-preview"
                  src={item.url}
                  alt={item.title}
                  onError={() => setMissing(true)}
                />
              </a>
            )}
            {!publicToken && (
              <p className="asset-credit">
                {item.visibility === "personal" ? "Personal" : "Public"}
                {item.reader && ` · Saved by ${item.reader}`}
                {item.agent && ` via ${item.agent}`}
              </p>
            )}
            {deleting && canEdit ? (
              <div role="alert">
                <p>
                  Delete “{item.title}” from this journey? This can’t be undone.
                </p>
                {deleting.length > 0 && (
                  <p>Used by {deleting.map((c) => c.name).join(", ")}.</p>
                )}
                <button
                  className="danger"
                  onClick={() => remove(item.id, deleting)}
                >
                  Delete permanently
                </button>
                <button
                  className="quiet"
                  onClick={() => {
                    setDeleting(undefined);
                    setError("");
                  }}
                >
                  Cancel
                </button>
              </div>
            ) : (
              <>
                <h3>Linked Concepts</h3>
                {!item.concepts.length && (
                  <p>No links yet. This Asset stays in the journey.</p>
                )}
                {item.concepts.map((c) => (
                  <div className="asset-row" key={c.id}>
                    <span>{c.name}</span>
                    {canEdit && (
                      <button
                        className="quiet"
                        aria-label={`Unlink ${c.name}`}
                        onClick={() =>
                          void change(() => api.associate(item.id, c.id, false))
                        }
                      >
                        Unlink
                      </button>
                    )}
                  </div>
                ))}
                {canEdit && available.length > 0 && (
                  <form
                    className="asset-row"
                    onSubmit={(event) => {
                      event.preventDefault();
                      const id = new FormData(event.currentTarget).get(
                        "concept",
                      );
                      if (typeof id !== "string") return;
                      void change(() => api.associate(item.id, id, true));
                    }}
                  >
                    <select
                      name="concept"
                      aria-label="Link to another Concept"
                      required
                      defaultValue=""
                      key={available.length}
                    >
                      <option disabled value="">
                        Choose a Concept
                      </option>
                      {available.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name}
                        </option>
                      ))}
                    </select>
                    <button>Link</button>
                  </form>
                )}
                {canEdit && (
                  <div className="asset-actions">
                    {isOwner && (
                      <button
                        onClick={() =>
                          void change(() =>
                            api.visibility(
                              item.id,
                              item.visibility === "personal"
                                ? "public"
                                : "personal",
                            ),
                          )
                        }
                      >
                        {item.visibility === "personal"
                          ? "Make public"
                          : "Make personal"}
                      </button>
                    )}
                    <button
                      className="quiet danger"
                      onClick={() => setDeleting(item.concepts)}
                    >
                      {item.kind === "Diagram"
                        ? "Delete diagram…"
                        : item.kind === "Document"
                          ? "Delete PDF…"
                          : "Delete image…"}
                    </button>
                  </div>
                )}
              </>
            )}
          </>
        ) : items && shown ? (
          <>
            <div className="asset-tabs">
              <button aria-pressed={!all} onClick={() => setAll(false)}>
                {concept.name} ({linked?.length})
              </button>
              <button aria-pressed={all} onClick={() => setAll(true)}>
                Whole journey ({items.length})
              </button>
            </div>
            {shown.length === 0 ? (
              <p>
                {all
                  ? "No Assets in this journey yet."
                  : "No Assets linked to this Concept yet."}
              </p>
            ) : (
              <div className="asset-grid">
                {shown.map((a) => (
                  <button key={a.id} onClick={() => show(a.id)}>
                    {a.fileMissing ? (
                      <span className="asset-tile">
                        {a.kind === "Document"
                          ? "PDF missing"
                          : "Image missing"}
                      </span>
                    ) : a.kind !== "Image" ? (
                      <span className="asset-tile">
                        {a.kind === "Document" ? "PDF" : "Diagram"}
                      </span>
                    ) : (
                      <img loading="lazy" alt="" src={a.url} />
                    )}
                    <span>{a.title}</span>
                  </button>
                ))}
              </div>
            )}
            {canEdit && (
              <button
                onClick={() => {
                  setError("");
                  setAdding(true);
                }}
              >
                Add an image or PDF
              </button>
            )}
          </>
        ) : (
          !error && <p role="status">Loading Assets…</p>
        )}
      </fieldset>
      {busy && <p role="status">Saving…</p>}
      {error && <p role="alert">{error}</p>}
    </dialog>
  );
}

function message(e: unknown) {
  return e instanceof ConceptError
    ? e.message
    : "Couldn’t update Assets. Please try again.";
}

function SavedDiagram({
  item,
  text,
  isPublic,
}: {
  item: JourneyAsset;
  text: string;
  isPublic: boolean;
}) {
  const from = item.derivation;
  const source = (
    <pre className="asset-mermaid">
      <code>{text}</code>
    </pre>
  );
  return (
    <>
      {isPublic ? (
        source
      ) : (
        <Diagram key={text} text={text}>
          {source}
        </Diagram>
      )}
      {from && !isPublic && (
        <p className="asset-credit">
          {item.origin === "Chat" ? (
            <>
              From a Chat about <strong>{from.conceptName}</strong>
            </>
          ) : (
            <>
              From <strong>{from.conceptName}</strong> · Version {from.version}
            </>
          )}{" "}
          · {new Date(from.writtenAt).toLocaleDateString()}
          <br />
          Written by{" "}
          {[from.agent, from.provider, from.model].filter(Boolean).join(" · ")}
          {item.visibility === "personal" &&
            from.personal &&
            !from.sectionId && (
              <>
                <br />
                The personal Section is gone, so this Diagram must stay
                personal.
              </>
            )}
        </p>
      )}
    </>
  );
}
