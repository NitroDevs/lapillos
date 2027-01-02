import { AddPlace } from "./AddPlace";
import { Diagram } from "./Diagram";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { flushSync } from "react-dom";
import { StoneActionsContext } from "./actions";
import {
  AssetInUse,
  ConceptError,
  journeyAssets,
  type AssetUse,
  type JourneyAsset,
} from "./ai";
import { assetImage } from "./picture";
import { PinIcon } from "./PinIcon";

interface Props {
  concept: AssetUse;
  /** Whether the tab is showing. It is kept while another does, with what was chosen in it. */
  showing: boolean;
  /** The Asset just saved, to open on. */
  savedId?: string;
  /** Opens on the whole journey’s. */
  whole?: boolean;
  /** Words from the text to open on adding a place of. */
  place?: string;
  onBackToText: () => void;
}

const IMAGE_TYPES = ["image/jpeg", "image/png", "image/gif", "image/webp"];
// "Map" is the map of Concepts to a reader, so a Map Asset is a place.
const KIND = {
  Image: "Image",
  Document: "PDF",
  Diagram: "Diagram",
  Map: "Place",
};

const isPdf = (file: File) =>
  file.type === "application/pdf" || (!file.type && /\.pdf$/i.test(file.name));

/** Why a file can’t be kept, as far as can be told before sending it. */
const whyNot = (file: File) =>
  isPdf(file)
    ? file.size > 5 * 1024 * 1024
      ? "Choose a PDF no larger than 5 MB."
      : ""
    : IMAGE_TYPES.includes(file.type)
      ? ""
      : "Choose a PDF or a JPEG, PNG, GIF or WebP image.";

/** How a paper’s title reads well in the quotes from it. */
const CITATION_EXAMPLE = "“Smith et al., 2024, Trust in the news”";

/** The Assets tab of a Concept’s card: those linked with it, and all of the journey’s. */
export function JourneyAssets({
  concept,
  showing,
  savedId,
  whole,
  place,
  onBackToText,
}: Props) {
  const {
    open,
    journeyId,
    publicToken,
    allConcepts,
    assets,
    assetsChanged,
    quotesRenamed,
    canEdit,
    hasPublicLink,
    lockedBy,
  } = useContext(StoneActionsContext);
  const api = useMemo(
    () => journeyAssets(journeyId, publicToken),
    [journeyId, publicToken],
  );
  const root = useRef<HTMLDivElement>(null);
  const [items, setItems] = useState<JourneyAsset[]>();
  const picker = useRef<HTMLInputElement>(null);
  const [all, setAll] = useState(!!whole);
  const [selected, setSelected] = useState(savedId);
  /** The Asset saved just now, which says so. */
  const [saved, setSaved] = useState(savedId);
  /** The file chosen to be added, once it has been. */
  const [file, setFile] = useState<File>();
  const [addingPlace, setAddingPlace] = useState(!!place);
  /** The words from the text it is filled in with, the first time only. */
  const [words, setWords] = useState(place);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [deleting, setDeleting] = useState<AssetUse[]>();
  const [renaming, setRenaming] = useState(false);
  const [missing, setMissing] = useState(false);
  const item = items?.find((a) => a.id === selected);
  const linked = items?.filter((a) =>
    a.concepts.some((c) => c.id === concept.id),
  );
  const shown = all ? items : linked;
  const available = allConcepts().filter(
    (c) => !item?.concepts.some((use) => use.id === c.id),
  );
  /** The Asset to go to once it has loaded. */
  const goTo = useRef(savedId);
  // Again when the card's count changes, as writing may have kept a Diagram.
  useEffect(() => {
    if (!showing) return;
    const controller = new AbortController();
    void api
      .list(controller.signal)
      .then(setItems)
      .catch((e: unknown) => {
        if (!controller.signal.aborted) setError(message(e));
      });
    return () => controller.abort();
  }, [api, assets, showing]);
  useEffect(() => {
    if (!showing || !item || item.id !== goTo.current) return;
    goTo.current = undefined;
    root.current?.querySelector("h2")?.focus({ preventScroll: true });
  }, [showing, item]);

  function show(id?: string) {
    const left = selected;
    flushSync(() => {
      setError("");
      setDeleting(undefined);
      setRenaming(false);
      setMissing(false);
      setSelected(id);
      setFile(undefined);
      setAddingPlace(false);
      setWords(undefined);
    });
    // What was chosen is gone from the page, and the focus with it. It goes to the heading, and back to the tile.
    const panel = root.current?.closest<HTMLElement>(".text");
    if (!panel) return;
    const next = panel.querySelector<HTMLElement>(
      id ? "h2" : `[data-asset="${left}"]`,
    );
    if (id) panel.scrollTo(0, 0);
    (next ?? panel).focus({ preventScroll: !!id || !next });
  }
  /** Leaves what is showing for the list, or for the text when a place was being added from it. */
  function leave() {
    show();
    if (addingPlace && words) onBackToText();
  }
  function choose(chosen: File | undefined) {
    // Closing the picker with nothing chosen changes nothing.
    if (!chosen) return;
    const problem = whyNot(chosen);
    setError(problem);
    setFile(problem ? undefined : chosen);
  }
  function askToDelete(uses: AssetUse[]) {
    flushSync(() => {
      setRenaming(false);
      setDeleting(uses);
    });
    root.current?.querySelector<HTMLElement>("[data-keep]")?.focus();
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
              // Only a list says whether the file is there and who may rename it: a change leaves both as they were.
              a.id === updated.id
                ? {
                    fileMissing: a.fileMissing,
                    mayRename: a.mayRename,
                    ...updated,
                  }
                : a,
            )
          : // Whoever adds one may rename it.
            [...list, { mayRename: true, ...updated }];
      });
      show(updated?.id);
      assetsChanged();
    } catch (e) {
      if (e instanceof AssetInUse) {
        setDeleting(e.concepts);
        setError("The links changed. Check the Concepts before deleting.");
      } else setError(message(e));
    } finally {
      setBusy(false);
    }
  }
  function rename(asset: JourneyAsset, title: string) {
    if (title === asset.title) {
      show(asset.id);
      return;
    }
    void change(async () => {
      const renamed = await api.rename(asset.id, title);
      if (asset.kind === "Document") quotesRenamed();
      return renamed;
    });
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
  const addButtons = canEdit && (
    <div className="asset-actions">
      <button className="button small" onClick={() => picker.current!.click()}>
        Add an image or PDF
      </button>
      <button
        className="button small"
        onClick={() => {
          setError("");
          setAddingPlace(true);
        }}
      >
        Add a place
      </button>
    </div>
  );
  return (
    <div
      ref={root}
      className="journey-assets"
      onKeyDown={(e) => {
        // From an Asset, back to the list of them. From a field, or an enlarged Diagram, it does what it does there.
        if (e.key !== "Escape" || !(item || file || addingPlace) || busy)
          return;
        if ((e.target as HTMLElement).closest("select, input, dialog")) return;
        e.nativeEvent.stopPropagation();
        e.stopPropagation();
        leave();
      }}
    >
      {canEdit && (
        <input
          ref={picker}
          type="file"
          hidden
          aria-label="Image or PDF"
          accept={`${IMAGE_TYPES.join()},application/pdf,.pdf`}
          onChange={(e) => {
            choose(e.currentTarget.files?.[0]);
            // So that the same file can be chosen again, once it has been put right.
            e.currentTarget.value = "";
          }}
        />
      )}
      {lockedBy && (
        <p className="notice">
          {lockedBy} has locked this journey for editing.
        </p>
      )}
      <fieldset disabled={busy}>
        {file && canEdit ? (
          <form
            className="asset-upload"
            onSubmit={(event) => {
              event.preventDefault();
              const title = new FormData(event.currentTarget).get("title");
              void change(async () => {
                const added = await api.add(
                  isPdf(file) ? file : await assetImage(file),
                  typeof title === "string" ? title : "",
                  concept.id,
                );
                setSaved(added.id);
                return added;
              });
            }}
          >
            <h2>Add to {concept.name}</h2>
            <p className="asset-file">
              {file.name}
              <button
                type="button"
                className="button small"
                onClick={() => picker.current!.click()}
              >
                Choose another…
              </button>
            </p>
            <label className="field">
              Title
              <input
                key={file.name}
                name="title"
                maxLength={120}
                defaultValue={file.name.replace(/\.[^.]+$/, "").slice(0, 120)}
                aria-describedby={isPdf(file) ? "asset-title-note" : undefined}
                autoFocus
              />
            </label>
            {isPdf(file) && (
              <small id="asset-title-note">
                Every quote from it shows this title. For a paper, try a
                citation: {CITATION_EXAMPLE}.
              </small>
            )}
            <small>
              {isPdf(file)
                ? "The original file is kept, including metadata. It isn’t sent to the AI unless you ask a question of it."
                : "It is kept as a still, without the photo’s metadata."}
              {hasPublicLink &&
                (isPdf(file)
                  ? " This journey is public, so anyone with its link can download the whole file."
                  : " This journey is public, so anyone with its link will see it.")}
            </small>
            <div className="asset-actions">
              <button className="button primary">
                {busy ? "Saving…" : "Save"}
              </button>
              <button type="button" className="button" onClick={() => show()}>
                Cancel
              </button>
            </div>
          </form>
        ) : addingPlace && canEdit ? (
          <AddPlace
            conceptName={concept.name}
            saving={busy}
            words={words}
            refused={error}
            onTry={() => setError("")}
            onCancel={leave}
            onSave={(map, title) =>
              void change(async () => {
                const added = await api.addPlace(map, title, concept.id);
                setSaved(added.id);
                return added;
              })
            }
          />
        ) : item ? (
          <>
            <button
              className="button plain small asset-back"
              onClick={() => show()}
            >
              <svg className="icon" viewBox="0 0 16 16" aria-hidden="true">
                <path d="M9.5 3.5L5 8l4.5 4.5" />
              </svg>
              All Assets
            </button>
            {item.id === saved && (
              <p className="notice good" role="status">
                Saved as an Asset.
              </p>
            )}
            {renaming && canEdit ? (
              <form
                className="asset-upload asset-rename"
                onSubmit={(event) => {
                  event.preventDefault();
                  const title = new FormData(event.currentTarget).get("title");
                  if (typeof title === "string") rename(item, title.trim());
                }}
              >
                <label className="field">
                  Title
                  <input
                    name="title"
                    required
                    maxLength={120}
                    defaultValue={item.title}
                    aria-describedby={
                      item.kind === "Document" ? "asset-title-note" : undefined
                    }
                    autoFocus
                  />
                </label>
                {item.kind === "Document" && (
                  <small id="asset-title-note">
                    Every quote from it takes this title too, in earlier
                    versions as well. For a paper, try a citation:{" "}
                    {CITATION_EXAMPLE}.
                  </small>
                )}
                <div className="asset-actions">
                  <button className="button primary small">
                    {busy ? "Saving…" : "Save"}
                  </button>
                  <button
                    type="button"
                    className="button small"
                    onClick={() => {
                      flushSync(() => {
                        setRenaming(false);
                        setError("");
                      });
                      root.current
                        ?.querySelector<HTMLElement>("[data-rename]")
                        ?.focus();
                    }}
                  >
                    Cancel
                  </button>
                </div>
              </form>
            ) : (
              <h2 tabIndex={-1}>{item.title}</h2>
            )}
            {item.kind === "Diagram" && item.text ? (
              <SavedDiagram
                item={item}
                text={item.text}
                isPublic={!!publicToken}
              />
            ) : item.kind === "Map" ? (
              <SavedPlace item={item} />
            ) : item.fileMissing ? (
              <p className="notice" role="status">
                This {item.kind === "Document" ? "PDF" : "image"}’s file is
                missing from the server.
              </p>
            ) : item.kind === "Document" ? (
              <p>
                <a href={item.url} target="_blank" rel="noreferrer">
                  Open the PDF
                </a>
              </p>
            ) : missing ? (
              <p className="notice problem" role="alert">
                This image is unavailable.
              </p>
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
            {!publicToken && (item.reader || item.agent) && (
              <p className="asset-credit">
                {[
                  "Saved",
                  item.reader && `by ${item.reader}`,
                  item.agent && `via ${item.agent}`,
                ]
                  .filter(Boolean)
                  .join(" ")}
              </p>
            )}
            {deleting && canEdit ? (
              <div className="confirm-here" role="alert">
                <p>
                  <strong>Delete “{item.title}” for good?</strong>{" "}
                  {deleting.length > 0 &&
                    `It is used by ${deleting.map((c) => c.name).join(", ")}. `}
                  This can’t be undone.
                </p>
                <div className="asset-actions">
                  <button
                    className="button destroy small"
                    onClick={() => remove(item.id, deleting)}
                  >
                    Delete {KIND[item.kind]}
                  </button>
                  <button
                    className="button small"
                    data-keep
                    onClick={() => {
                      flushSync(() => {
                        setDeleting(undefined);
                        setError("");
                      });
                      root.current
                        ?.querySelector<HTMLElement>("[data-delete]")
                        ?.focus();
                    }}
                  >
                    Keep it
                  </button>
                </div>
              </div>
            ) : (
              <>
                <h3>Linked Concepts</h3>
                {!item.concepts.length && (
                  <p>No links yet. This Asset stays in the journey.</p>
                )}
                <ul className="rows">
                  {item.concepts.map((c) => (
                    <li key={c.id}>
                      <span className="what">
                        {c.id === concept.id ? (
                          c.name
                        ) : (
                          <button className="link" onClick={() => open(c.id)}>
                            {c.name}
                          </button>
                        )}
                      </span>
                      {canEdit && (
                        <button
                          className="button plain small"
                          aria-label={`Unlink ${c.name}`}
                          onClick={() =>
                            void change(() =>
                              api.associate(item.id, c.id, false),
                            )
                          }
                        >
                          Unlink
                        </button>
                      )}
                    </li>
                  ))}
                </ul>
                {canEdit && available.length > 0 && (
                  <form
                    className="asset-link field"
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
                    <button className="button">Link</button>
                  </form>
                )}
                {canEdit && hasPublicLink && available.length > 0 && (
                  <small>
                    This journey is public, so anyone with its link will see
                    this beside a topic it shows.
                  </small>
                )}
                {canEdit && (
                  <div className="asset-actions">
                    {item.mayRename && !renaming && (
                      <button
                        className="button plain"
                        data-rename
                        onClick={() => {
                          setError("");
                          setRenaming(true);
                        }}
                      >
                        Rename…
                      </button>
                    )}
                    <button
                      className="button plain danger"
                      data-delete
                      onClick={() => askToDelete(item.concepts)}
                    >
                      Delete…
                    </button>
                  </div>
                )}
              </>
            )}
          </>
        ) : items && shown ? (
          <>
            {items.length > 0 && (
              <div className="assets-head">
                <div
                  className="segments"
                  role="group"
                  aria-label="Which Assets"
                >
                  <button aria-pressed={!all} onClick={() => setAll(false)}>
                    This Concept ({linked?.length})
                  </button>
                  <button aria-pressed={all} onClick={() => setAll(true)}>
                    Whole journey ({items.length})
                  </button>
                </div>
                {addButtons}
              </div>
            )}
            {items.length === 0 ? (
              <div className="asset-none">
                <p>
                  No Assets here yet.
                  {canEdit &&
                    " Keep an image, a PDF, a place, or a Diagram from the text or the Chat."}
                </p>
                {addButtons}
              </div>
            ) : shown.length === 0 ? (
              <div className="asset-none">
                <p>
                  Nothing is linked here yet. This journey keeps {items.length}.
                </p>
                <button className="button small" onClick={() => setAll(true)}>
                  Show the whole journey
                </button>
              </div>
            ) : (
              <div className="asset-grid">
                {shown.map((a) => (
                  <button
                    key={a.id}
                    data-asset={a.id}
                    onClick={() => show(a.id)}
                  >
                    {a.kind === "Image" && !a.fileMissing ? (
                      <img loading="lazy" alt="" src={a.url} />
                    ) : (
                      <span className="asset-tile" aria-hidden="true">
                        {a.kind === "Map" && <PinIcon />}
                        {KIND[a.kind]}
                      </span>
                    )}
                    <span>{a.title}</span>
                    <small>
                      {[KIND[a.kind], a.fileMissing && "File missing"]
                        .filter(Boolean)
                        .join(" · ")}
                    </small>
                  </button>
                ))}
              </div>
            )}
          </>
        ) : (
          !error && <p role="status">Loading Assets…</p>
        )}
      </fieldset>
      {busy && (
        // A button that was pressed to save says so itself.
        <p
          className={
            file || addingPlace || renaming ? "unseen" : "asset-credit"
          }
          role="status"
        >
          Saving…
        </p>
      )}
      {error && !(addingPlace && canEdit) && (
        <p className="notice problem" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}

function message(e: unknown) {
  return e instanceof ConceptError
    ? e.message
    : "Couldn’t update Assets. Please try again.";
}

function SavedPlace({ item }: { item: JourneyAsset }) {
  const { place, latitude, longitude } = item.map ?? {};
  const where = place ?? `${latitude}, ${longitude}`;
  return (
    <>
      {where !== item.title && <p>{where}</p>}
      <p>
        <a href={item.mapUrl} target="_blank" rel="noreferrer">
          Open in Google Maps
        </a>
      </p>
    </>
  );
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
        </p>
      )}
    </>
  );
}
