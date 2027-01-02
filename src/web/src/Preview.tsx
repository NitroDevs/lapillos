import type { ReactNode } from "react";
import type { PlaceMap, PublicPreview } from "./ai";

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
              w.sourceId,
              w.personal ? "your Source" : "",
              count(w.quotes, "quote"),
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
  const pdfs = files.filter((f) => f.kind === "Document");
  const other = files.filter((f) => f.kind !== "Document");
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
          label={`${count(
            works.reduce((n, w) => n + w.quotes, 0),
            "quote",
          )} from ${count(works.length, "work")}${
            zotero ? `, including ${zotero} from Zotero` : ""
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
              {f.title} ({f.kind === "Map" ? "Place" : f.kind})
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
          label={`${count(pdfs.length, "PDF")}${pdfs.some((f) => f.fileMissing) ? " (missing files marked below)" : ", available to download in full"}`}
        >
          {pdfs.map((f) => (
            <li key={f.id}>
              {f.title}
              {f.fileMissing && " (file missing)"}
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
        Topics nobody has explored yet, files that nothing on the map uses, your
        name, who read what, chats, costs or earlier versions.
      </p>
    </section>
  );
}
