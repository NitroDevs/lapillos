import { useContext, useRef, useState } from "react";
import { flushSync } from "react-dom";
import { StoneActionsContext } from "./actions";
import { ConceptError, readPlace, type PlaceMap, type PlaceRead } from "./ai";

interface Props {
  /** The Concept it will be linked with. */
  conceptName: string;
  /** Words from the text to start with. */
  words?: string;
  saving: boolean;
  /** Why it couldn’t be saved, until the reader tries again. */
  refused: string;
  onTry: () => void;
  onSave: (map: PlaceMap, title: string) => void;
  onCancel: () => void;
}

/** A pasted link, even with a name before it as a phone shares one, or the words of a place. The server reads either. */
function given(text: string): { link: string } | { map: PlaceMap } {
  const link =
    /https?:\/\/\S+/i.exec(text)?.[0] ??
    (/^(www\.|maps\.|google\.|goo\.gl\/|share\.google\/)\S+$/i.test(text)
      ? `https://${text}`
      : undefined);
  return link
    ? { link: link.replace(/^http:/i, "https:") }
    : { map: { place: text } };
}

/** Adds a Map Asset: a place, or a link to one, is read first, then shown to be changed before it is saved. */
export function AddPlace({
  conceptName,
  words,
  saving,
  refused,
  onTry,
  onSave,
  onCancel,
}: Props) {
  const { hasPublicLink } = useContext(StoneActionsContext);
  const [read, setRead] = useState<PlaceRead>();
  /** The title the reader gave it. Without one it is called what the server calls it. */
  const [named, setNamed] = useState("");
  /** Whether what was read has been changed since, so that its link is for something else. */
  const [changed, setChanged] = useState(false);
  const [reading, setReading] = useState(false);
  const [error, setError] = useState("");
  const heading = useRef<HTMLHeadingElement>(null);
  const link = useRef<HTMLAnchorElement>(null);
  const form = useRef<HTMLFormElement>(null);

  const said = (name: string) => {
    const value = new FormData(form.current!).get(name);
    return typeof value === "string" ? value.trim() : "";
  };

  /** The place as the reader left it, or nothing, having said which number isn't one. */
  function left(was: PlaceRead): PlaceMap | undefined {
    const map: PlaceMap = {};
    for (const name of ["latitude", "longitude", "zoom"] as const) {
      const text = said(name);
      if (!text) continue;
      const number = Number(text);
      if (!Number.isFinite(number)) {
        setError(`The ${name} is a number, such as ${EXAMPLE[name]}.`);
        return undefined;
      }
      map[name] = number;
    }
    const place = said("place");
    if (place) map.place = place;
    // Google's id is of the place that was read, not of another: the one named, or else the one at those coordinates.
    const same = place
      ? place === was.map.place
      : !was.map.place &&
        map.latitude === was.map.latitude &&
        map.longitude === was.map.longitude;
    if (same && was.map.googlePlaceId)
      map.googlePlaceId = was.map.googlePlaceId;
    return map;
  }

  async function look(what: { link: string } | { map: PlaceMap }) {
    const from = document.activeElement as HTMLElement | null;
    // The title follows the place until the reader gives it one.
    const title = read ? said("title") : "";
    onTry();
    setError("");
    setReading(true);
    try {
      const next = await readPlace(what);
      flushSync(() => {
        setNamed(title === read?.title ? "" : title);
        setRead(next);
        setChanged(false);
        setReading(false);
      });
      // What had the focus is gone, and without it a key would be for the map.
      (read ? link : heading).current?.focus();
    } catch (e) {
      flushSync(() => {
        setError(
          e instanceof ConceptError
            ? e.message
            : "Couldn’t read this place. Please try again.",
        );
        setReading(false);
      });
      from?.focus();
    }
  }

  function checkAgain() {
    onTry();
    setError("");
    const map = left(read!);
    if (map) void look({ map });
  }

  const problem = error || refused;
  return (
    <form
      ref={form}
      className="asset-upload"
      onSubmit={(event) => {
        event.preventDefault();
        if (reading) return;
        if (!read) {
          void look(given(said("what")));
          return;
        }
        onTry();
        setError("");
        const map = left(read);
        // The title as it is shown, as it can't be changed later.
        if (map) onSave(map, said("title"));
      }}
    >
      <h2 ref={heading} tabIndex={-1}>
        Add a place to {conceptName}
      </h2>
      {read ? (
        // Shown again as read, once it has been read again.
        <fieldset
          className="asset-upload"
          disabled={reading}
          key={JSON.stringify(read)}
          onChange={(e) => {
            if ((e.target as HTMLElement).getAttribute("name") !== "title")
              setChanged(true);
          }}
        >
          <label className="field">
            Place
            <input
              name="place"
              maxLength={200}
              defaultValue={read.map.place ?? ""}
            />
          </label>
          <small>Coordinates and zoom are optional beside a place.</small>
          <div className="place-point">
            <label className="field">
              Latitude
              <input
                name="latitude"
                autoComplete="off"
                defaultValue={read.map.latitude ?? ""}
              />
            </label>
            <label className="field">
              Longitude
              <input
                name="longitude"
                autoComplete="off"
                defaultValue={read.map.longitude ?? ""}
              />
            </label>
            <label className="field">
              Zoom
              <input
                name="zoom"
                autoComplete="off"
                inputMode="numeric"
                defaultValue={read.map.zoom ?? ""}
              />
            </label>
          </div>
          <p>
            {changed ? (
              <button
                type="button"
                className="button small"
                onClick={checkAgain}
              >
                {reading ? "Checking…" : "Check the changes"}
              </button>
            ) : (
              <a ref={link} href={read.mapUrl} target="_blank" rel="noreferrer">
                Try it in Google Maps
              </a>
            )}
          </p>
          <small>
            Google Maps searches for the place by its name when it has one. If
            another opens, add its town or country.
          </small>
          <label className="field">
            Title
            <input
              name="title"
              maxLength={120}
              defaultValue={named || read.title}
            />
          </label>
        </fieldset>
      ) : (
        <fieldset className="asset-upload" disabled={reading}>
          <label className="field">
            Place, coordinates or Google Maps link
            <input
              name="what"
              required
              autoComplete="off"
              autoFocus
              defaultValue={words}
            />
          </label>
          <small>
            {words
              ? "From the text. Add its town or country if other places share the name."
              : "Such as “Mount Etna, Sicily”, “37.751, 14.993”, or the address of a Google Maps page."}
          </small>
        </fieldset>
      )}
      {problem && (
        <p className="notice problem" role="alert">
          {problem}
        </p>
      )}
      <small>
        Nothing is sent to Google until someone opens it.
        {hasPublicLink &&
          " This journey is public, so anyone with its link will see exactly where it is."}
      </small>
      <div className="asset-actions">
        <button className="button primary" disabled={reading}>
          {!read
            ? reading
              ? "Reading…"
              : "Continue"
            : saving
              ? "Saving…"
              : "Save"}
        </button>
        <button type="button" className="button" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  );
}

const EXAMPLE = { latitude: "37.751", longitude: "14.993", zoom: "12" };
