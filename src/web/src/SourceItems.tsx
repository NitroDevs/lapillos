import { CloseButton } from "./CloseButton";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  ConceptError,
  getPlexLibraries,
  getSourceItems,
  searchSourceItems,
  readPlexAgain,
  type PlexLibraries,
  type SourceItem,
} from "./ai";
import { openLabel, safeLink, wordsFor } from "./citations";
import { ago } from "./shelf";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/** How often the read is looked at again while Plex is being read. */
const READING_EVERY = 2000;

interface StartFromItemProps {
  sourceId: string;
  searchable: boolean;
  opening: boolean;
  startError: string | null;
  /** Starts a journey tied to the item. */
  onExplore: (item: SourceItem) => void;
  onClose: () => void;
}

/**
 * An explorable Source's items, to start a journey from one: a repository's files, or a Plex library's films, a show's
 * seasons and an artist's albums. Each level is opened in place, with the way back above it.
 */
export function StartFromItem({
  sourceId,
  searchable,
  opening,
  startError,
  onExplore,
  onClose,
}: StartFromItemProps) {
  const dialog = useRef<HTMLDialogElement>(null);
  const words = wordsFor(sourceId);
  // Only somebody who may write from it gets here.
  const name = words.yours ?? words.name;
  const title = words.yours
    ? words.yours[0].toUpperCase() + words.yours.slice(1)
    : words.subject;
  /** The items opened, from the top: each level's items are under the last. */
  const [trail, setTrail] = useState<SourceItem[]>([]);
  const [items, setItems] = useState<SourceItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  /** For Plex, which libraries were cut short. */
  const [capped, setCapped] = useState<ReadonlySet<string>>(new Set());
  const [query, setQuery] = useState("");
  const [searching, setSearching] = useState(false);
  const [attempted, setAttempted] = useState(false);

  async function search() {
    if (searching || opening || !query.trim()) return;
    setSearching(true);
    setAttempted(false);
    setItems(null);
    setError(null);
    try {
      setItems(await searchSourceItems(sourceId, query.trim()));
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setSearching(false);
    }
  }

  const at = trail.at(-1);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  useEffect(() => {
    if (sourceId !== "plex") return;
    getPlexLibraries().then(
      (l) =>
        setCapped(
          new Set(l.libraries.filter((x) => x.capped).map((x) => x.key)),
        ),
      () => {},
    );
  }, [sourceId]);

  useEffect(() => {
    if (searchable) return;
    let current = true;
    setItems(null);
    setError(null);
    getSourceItems(sourceId, at?.key).then(
      (found) => current && setItems(found),
      (e) => current && setError(messageOf(e)),
    );
    return () => {
      current = false;
    };
  }, [sourceId, at?.key, searchable]);

  const cut =
    at?.kind === "library" && capped.has(at.key.replace(/^section\//, ""));

  return (
    <dialog
      ref={dialog}
      className="models start-from"
      aria-labelledby="start-from-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="start-from-title">Start from {name}</h2>
        <CloseButton onClose={onClose} />
      </header>
      {searchable ? (
        <form
          className="start-from-search"
          onSubmit={(e) => {
            e.preventDefault();
            void search();
          }}
        >
          <label htmlFor="source-search">
            Find a film, show, person, genre or studio
          </label>
          <input
            id="source-search"
            type="search"
            maxLength={200}
            value={query}
            disabled={searching || opening}
            onChange={(e) => setQuery(e.target.value)}
          />
          <button
            className="button inline"
            disabled={searching || opening || !query.trim()}
          >
            {searching ? "Searching…" : "Search"}
          </button>
        </form>
      ) : (
        <>
          <p>
            Explore one to start a journey from it, written from it first, with
            topics tied to what is near it.
          </p>
          <nav aria-label="Where you are" className="start-from-trail">
            <button
              type="button"
              className="link"
              aria-current={trail.length === 0 ? "location" : undefined}
              onClick={() => setTrail([])}
            >
              {title}
            </button>
            {trail.map((item, i) => (
              <span key={item.key}>
                {" / "}
                <button
                  type="button"
                  className="link"
                  aria-current={i === trail.length - 1 ? "location" : undefined}
                  onClick={() => setTrail(trail.slice(0, i + 1))}
                >
                  {item.name}
                </button>
              </span>
            ))}
          </nav>
        </>
      )}
      {cut && <p className="hint">Only the first 20,000 items were read.</p>}
      {!searchable && items === null && !error && (
        <p className="hint">Loading…</p>
      )}
      {items && items.length === 0 && (
        <p className="hint">
          {searchable
            ? "Nothing found. You can type the name on the New Journey form instead."
            : "There is nothing here."}
        </p>
      )}
      {items && items.length > 0 && (
        <ul aria-label={at ? `In ${at.name}` : title}>
          {items.map((item) => {
            const link = safeLink(item.link);
            return (
              <li key={item.key}>
                <span className="start-from-name">
                  {item.hasChildren ? (
                    <button
                      type="button"
                      className="link"
                      onClick={() => setTrail([...trail, item])}
                      aria-label={`Open ${item.name}`}
                    >
                      {item.name}
                    </button>
                  ) : (
                    <strong>{item.name}</strong>
                  )}
                  {item.detail && <small>{item.detail}</small>}
                </span>
                <span className="model-buttons">
                  {link && (
                    <a href={link} target="_blank" rel="noopener noreferrer">
                      {openLabel(sourceId)}
                    </a>
                  )}
                  <button
                    type="button"
                    disabled={opening}
                    onClick={() => {
                      setAttempted(true);
                      onExplore(item);
                    }}
                    aria-label={`Explore ${item.name}`}
                  >
                    Explore
                  </button>
                </span>
              </li>
            );
          })}
        </ul>
      )}
      {attempted && startError && <p role="alert">{startError}</p>}
      {error && <p role="alert">{error}</p>}
    </dialog>
  );
}

const counted = (n: number, one: string, many: string) =>
  `${n.toLocaleString("en")} ${n === 1 ? one : many}`;

/** For an admin: how the Plex libraries were read, and a way to read them again now. */
export function PlexStatus() {
  const [read, setRead] = useState<PlexLibraries | null>(null);
  const [asking, setAsking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    () => getPlexLibraries().then(setRead, (e) => setError(messageOf(e))),
    [],
  );
  useEffect(() => {
    void load();
  }, [load]);

  const reading = read?.status === "Reading" || read?.status === "Waiting";
  useEffect(() => {
    if (!reading) return;
    const timer = setTimeout(() => void load(), READING_EVERY);
    return () => clearTimeout(timer);
  }, [reading, read, load]);

  const again = async () => {
    setAsking(true);
    setError(null);
    try {
      await readPlexAgain();
      await load();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setAsking(false);
    }
  };

  if (!read) return error ? <small role="alert">{error}</small> : null;
  const items = read.libraries.reduce((n, l) => n + l.items, 0);
  return (
    <small className="source-note plex-status" role="status">
      {reading
        ? "Plex: Reading…"
        : read.status === "Failed"
          ? `Plex: ${read.problem ?? "It couldn't be read."}`
          : `Plex: read ${counted(read.libraries.length, "library", "libraries")}, ${counted(items, "item", "items")}${read.readAt ? `, ${ago(read.readAt)}` : ""}`}{" "}
      {!reading && (
        <button
          type="button"
          className="button inline"
          disabled={asking}
          onClick={() => void again()}
        >
          Read again
        </button>
      )}
      {error && <span className="plex-problem"> {error}</span>}
    </small>
  );
}
