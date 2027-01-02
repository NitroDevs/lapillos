import type { ReactNode } from "react";
import type { AssetUse, JourneyAsset, PlaceMap, PublicPreview } from "./ai";
import { wordsFor } from "./citations";

export interface PreviewNavigation {
  onTopic: (id: string) => void;
  onFile: (id: string) => void;
}
interface Props extends PreviewNavigation {
  data: PublicPreview;
  saving: boolean;
}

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

/** How many quotes show, and how many show without their words. */
const quotesOf = ({ quotes, keptBack }: Work) =>
  keptBack === quotes
    ? `${count(quotes, "quote")} without ${quotes === 1 ? "its" : "their"} words`
    : together(
        count(quotes - keptBack, "quote"),
        keptBack ? `${keptBack} more without their words` : "",
      );

type Work = PublicPreview["works"][number];
function Works({
  items,
  label,
  withheld = false,
}: {
  items: Work[];
  label: string;
  withheld?: boolean;
}) {
  return (
    <List label={label}>
      {items.map((w, i) => (
        <li key={i}>
          <strong>{w.title}</strong>
          {!w.named && " (title visible only to you)"}
          {w.byline && ` — ${w.byline}`}
          <small>
            {together(
              sourceOf(w),
              withheld ? count(w.keptBack, "quote") : quotesOf(w),
              count(w.topics, "topic"),
              withheld ? "" : count(w.characters, "character"),
            )}
          </small>
        </li>
      ))}
    </List>
  );
}

function Hidden({ data: { hidden, works }, onTopic, onFile, saving }: Props) {
  const withheld = works.filter((w) => w.keptBack);
  // The link leaves out a PDF that no topic is linked with, whether or not it is personal.
  const linked = hidden.files.filter((f) => f.concepts.length);
  const onlyCited = hidden.files.filter((f) => !f.concepts.length);
  const file = (f: JourneyAsset) => (
    <li key={f.id}>
      <button className="link" disabled={saving} onClick={() => onFile(f.id)}>
        {f.title}
      </button>
    </li>
  );
  const topic = (c: AssetUse) => (
    <button className="link" disabled={saving} onClick={() => onTopic(c.id)}>
      {c.name}
    </button>
  );
  return (
    <>
      {!!hidden.sections.length && (
        <List
          label={`${count(hidden.sections.length, "part")} marked personal`}
        >
          {hidden.sections.map((s) => (
            <li key={s.id}>
              {topic(s.concept)}{" "}
              <small>
                {together(
                  s.agent ?? "",
                  s.fromDocuments ? "From PDFs" : "",
                  count(s.quotes, "quote"),
                )}
              </small>
            </li>
          ))}
        </List>
      )}
      {!!linked.length && (
        <List label={count(linked.length, "personal Asset")}>
          {linked.map(file)}
        </List>
      )}
      {!!onlyCited.length && (
        <List
          label={`${count(onlyCited.length, "PDF")} cited in the text but not linked with a topic`}
        >
          {onlyCited.map(file)}
        </List>
      )}
      {!!hidden.events.length && (
        <List label={count(hidden.events.length, "event")}>
          {hidden.events.map((e) => (
            <li key={e.id}>
              {topic(e.concept)} — {e.name} ({e.date})
              {e.uncited && " — quoted text is missing"}
            </li>
          ))}
        </List>
      )}
      {!!hidden.hopChecks && (
        <p>
          What {count(hidden.hopChecks, "step")} of a Bridge{" "}
          {hidden.hopChecks === 1 ? "was" : "were"} checked against.
        </p>
      )}
      {!!hidden.startedFrom.length && (
        <List
          label={`Which personal item started ${count(
            hidden.startedFrom.length,
            "topic",
          )}`}
        >
          {hidden.startedFrom.map((c) => (
            <li key={c.id}>{topic(c)}</li>
          ))}
        </List>
      )}
      {!!withheld.length && (
        <Works
          withheld
          items={withheld}
          label={`The words of ${count(
            withheld.reduce((n, w) => n + w.keptBack, 0),
            "quote",
          )} from your own Sources`}
        />
      )}
    </>
  );
}

export function Preview(props: Props) {
  const { goal, topics, events, eras, works, files, pictures, agents } =
    props.data;
  const missing = works.filter((w) => w.unattributed);
  const frequent = works.filter((w) => w.quotes >= 10);
  const zotero = works.filter((w) => w.sourceId === "zotero").length;
  const keptBack = works.reduce((n, w) => n + w.keptBack, 0);
  const shown = works.reduce((n, w) => n + w.quotes, 0) - keptBack;
  const gone = files.filter((f) => f.fileMissing);
  const there = files.filter((f) => !f.fileMissing);
  const pdfs = there.filter((f) => f.kind === "Document");
  const other = there.filter((f) => f.kind !== "Document");
  const places = other.filter((f) => f.kind === "Map").length;
  const media = [...other, ...pictures];
  return (
    <section className="preview">
      <h3>They will see</h3>
      <p>The map and any public text on it.</p>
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
          label={`${
            shown
              ? together(
                  count(shown, "quote"),
                  keptBack ? `and ${keptBack} more without their words` : "",
                )
              : `${count(keptBack, "quote")} without ${keptBack === 1 ? "its" : "their"} words`
          }, from ${count(works.length, "work")}${
            zotero ? `, including ${zotero} from your Zotero library` : ""
          }`}
        />
      )}
      {works.some((w) => w.personal && w.keptBack) && (
        <p>
          Text the AI wrote from your own Sources, which may say what they said.
        </p>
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
          )} by agents who may have used material left out here`}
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
      <Hidden {...props} />
      <p>Your name, who read what, chats, costs or earlier versions.</p>
    </section>
  );
}
