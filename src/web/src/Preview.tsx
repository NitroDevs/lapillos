import type { ReactNode } from "react";
import type { JourneyAsset, PlaceMap, PublicPreview } from "./ai";
import { wordsFor } from "./citations";

const count = (n: number, word: string) =>
  n ? `${n} ${word}${n === 1 ? "" : "s"}` : "";
const together = (...parts: string[]) => parts.filter(Boolean).join(", ");

function List({ label, children }: { label: string; children: ReactNode }) {
  return (
    <details>
      <summary>{label}</summary>
      <ul>{children}</ul>
    </details>
  );
}

/** What a visitor reads under a place’s title, which may be an address. */
const whereIs = ({ place, latitude, longitude }: PlaceMap) =>
  place ?? `${latitude}, ${longitude}`;

/** What a file is called in a list. */
const kindOf = ({ kind }: JourneyAsset) =>
  kind === "Map" ? "Place" : kind === "Document" ? "PDF" : kind;

/** Which Source a work is from, as the rest of the app names it, and whether it is the owner’s own. */
const sourceOf = ({ sourceId, personal }: Work) => {
  const { name } = wordsFor(sourceId);
  return personal && !name.startsWith("your ") ? `${name}, your Source` : name;
};

/** How many quotes show, and how many say only where they are from. */
const quotesOf = (quotes: number, withoutWords: number) =>
  quotes === withoutWords
    ? `${count(quotes, "quote")} without ${quotes === 1 ? "its" : "their"} words`
    : together(
        count(quotes - withoutWords, "quote"),
        withoutWords
          ? `and ${withoutWords} more without ${withoutWords === 1 ? "its" : "their"} words`
          : "",
      );

type Work = PublicPreview["works"][number];
function Works({ items, label }: { items: Work[]; label: string }) {
  return (
    <List label={label}>
      {items.map((w, i) => (
        <li key={i}>
          <strong>{w.title}</strong>
          {w.byline && ` — ${w.byline}`}
          <small>
            {together(
              sourceOf(w),
              quotesOf(w.quotes, w.withoutWords),
              count(w.topics, "topic"),
              count(w.characters, "character"),
            )}
          </small>
        </li>
      ))}
    </List>
  );
}

export function Preview({ data }: { data: PublicPreview }) {
  const { goal, topics, events, eras, works, files, pictures, agents } = data;
  const missing = works.filter((w) => w.unattributed);
  const frequent = works.filter((w) => w.quotes >= 10);
  const zotero = works.filter((w) => w.sourceId === "zotero").length;
  const quotes = works.reduce((n, w) => n + w.quotes, 0);
  const withoutWords = works.reduce((n, w) => n + w.withoutWords, 0);
  const gone = files.filter((f) => f.fileMissing);
  const there = files.filter((f) => !f.fileMissing);
  const pdfs = there.filter((f) => f.kind === "Document");
  const other = there.filter((f) => f.kind !== "Document");
  const places = other.filter((f) => f.kind === "Map").length;
  const media = [...other, ...pictures];
  return (
    <section className="preview">
      <h3>They will see</h3>
      <p>The whole journey: the map, its text, every quote and its files.</p>
      {goal && <p>Goal — {goal}</p>}
      <p>
        {together(
          count(topics, "topic"),
          count(events, "event"),
          count(eras, "era"),
        )}
      </p>
      {!!works.length && (
        <Works
          items={works}
          label={`${quotesOf(quotes, withoutWords)}${withoutWords ? "," : ""} from ${count(works.length, "work")}${
            zotero ? `, including ${zotero} from your Zotero library` : ""
          }`}
        />
      )}
      {!!media.length && (
        <List
          label={together(
            ...(
              ["Image", "Diagram", "Audio", "Video", "Document"] as const
            ).map((kind) =>
              count(
                media.filter((m) => (m.kind ?? "Image") === kind).length,
                kind === "Audio" ? "audio recording" : kind.toLowerCase(),
              ),
            ),
            places
              ? `${count(places, "place")}, with exactly where ${places === 1 ? "it is" : "they are"}`
              : "",
          )}
        >
          {other.map((f) => (
            <li key={f.id}>
              {f.title} ({kindOf(f)})
              {f.map && whereIs(f.map) !== f.title && (
                <small>{whereIs(f.map)}</small>
              )}
            </li>
          ))}
          {pictures.map((p) => (
            <li key={p.url}>
              {p.article} ({p.kind ?? "Image"}){p.author && ` — ${p.author}`}
            </li>
          ))}
        </List>
      )}
      {!!pdfs.length && (
        <List
          label={`${count(pdfs.length, "PDF")}, available to download in full`}
        >
          {pdfs.map((f) => (
            <li key={f.id}>{f.title}</li>
          ))}
        </List>
      )}
      {!!gone.length && (
        <List
          label={`The ${gone.length === 1 ? "title" : "titles"} of ${count(gone.length, "Asset")} whose file is missing from the server`}
        >
          {gone.map((f) => (
            <li key={f.id}>
              {f.title} ({kindOf(f)})
            </li>
          ))}
        </List>
      )}
      {!!agents.length && (
        <List
          label={`${together(
            count(
              agents.reduce((n, a) => n + a.sections, 0),
              "part",
            ),
            count(
              agents.reduce((n, a) => n + a.dates, 0),
              "date",
            ),
          )} by agents`}
        >
          {agents.map((a) => (
            <li key={a.name}>
              {a.name} —{" "}
              {together(count(a.sections, "part"), count(a.dates, "date"))}
            </li>
          ))}
        </List>
      )}
      {(missing.length > 0 || frequent.length > 0) && (
        <h3>Worth a look first</h3>
      )}
      {!!missing.length && (
        <Works
          items={missing}
          label={`${count(missing.length, "Zotero paper")} missing an author or year`}
        />
      )}
      {!!frequent.length && (
        <Works
          items={frequent}
          label={`${count(frequent.length, "work")} quoted 10 or more times`}
        />
      )}
      <h3>They won’t see</h3>
      <p>
        Topics nobody has explored yet, but for those a Bridge runs through,
        files that nothing on the map uses, your name, who read what, chats,
        costs or earlier versions.
      </p>
    </section>
  );
}
