import type { ReactNode } from "react";
import type { PublicPreview, AssetUse } from "./ai";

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
              w.sourceId,
              w.personal ? "your Source" : "",
              count(withheld ? w.keptBack : w.quotes, "quote"),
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
      {!!hidden.files.length && (
        <List label={count(hidden.files.length, "private asset")}>
          {hidden.files.map((f) => (
            <li key={f.id}>
              <button
                className="link"
                disabled={saving}
                onClick={() => onFile(f.id)}
              >
                {f.title}
              </button>
            </li>
          ))}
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
      {!!hidden.hopChecks && <p>{count(hidden.hopChecks, "Hop check")}</p>}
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
        <p>AI text may still describe what your Sources said.</p>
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
  const pdfs = files.filter((f) => f.kind === "Document");
  const other = files.filter((f) => f.kind !== "Document");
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
          label={`${count(
            works.reduce((n, w) => n + w.quotes, 0),
            "quote",
          )} from ${count(works.length, "work")}${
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
            places ? `${count(places, "place")} with exact coordinates` : "",
          )}
        >
          {other.map((f) => (
            <li key={f.id}>
              {f.title} ({f.kind})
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
