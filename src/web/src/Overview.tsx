import {
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { addressOf, follow, goTo } from "./address";
import { PageFrame } from "./PageFrame";
import { CloseButton } from "./CloseButton";
import {
  ConceptError,
  fetchJourneyOverview,
  type JourneyOverview,
  type OverviewTopic,
} from "./ai";
import { wordsFor, writerLabel } from "./citations";
import { PageHead } from "./PageHead";
import { ago } from "./shelf";
import { KIND_LABELS, money, priced, unpricedNote } from "./spending";

type View = JourneyOverview;
type Concept = View["shape"]["concepts"][number];

/**
 * A journey's own page about itself: what it has become, pictures of its shape and of how the reader has gone through
 * it, how it was set up, and, for its owner, what it cost. Worked out on the server with no AI.
 */
export function JourneyOverviewPage({
  journeyId,
  onHome,
}: {
  journeyId: string;
  onHome: () => void;
}) {
  const [overview, setOverview] = useState<View | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => {
    let gone = false;
    fetchJourneyOverview(journeyId).then(
      (o) => !gone && setOverview(o),
      (e) =>
        !gone &&
        setProblem(
          e instanceof ConceptError ? e.message : "Something went wrong.",
        ),
    );
    return () => {
      gone = true;
    };
  }, [journeyId]);

  const name = overview?.shape.concepts.find((c) => c.parent === null)?.name;
  const topic = (t: OverviewTopic) => (
    <GoLink to={addressOf(journeyId, t.id)}>{t.name}</GoLink>
  );
  return (
    <PageFrame
      title={name ? `Overview of ${name}` : "Journey overview"}
      className="journey-overview-page"
      onHome={onHome}
    >
      <PageHead
        title={name ?? "Journey overview"}
        action={
          overview && (
            <GoLink to={addressOf(journeyId)} className="button primary">
              Open journey
            </GoLink>
          )
        }
      >
        {overview && <Began overview={overview} />}
      </PageHead>
      {problem && <p role="alert">{problem}</p>}
      {!overview && !problem && <p role="status">Loading…</p>}
      {overview && (
        <div className="overview journey-overview">
          <Facts overview={overview} topic={topic} />
          <div className="overview-pictures">
            <Shape overview={overview} topic={topic} />
            <Attention overview={overview} topic={topic} />
            <WhenRead overview={overview} />
            <WrittenFrom overview={overview} />
            <Cost overview={overview} />
          </div>
          <Setup overview={overview} />
        </div>
      )}
    </PageFrame>
  );
}

/** A link to somewhere else in the app. */
function GoLink({
  to,
  className = "link",
  children,
}: {
  to: string;
  className?: string;
  children: ReactNode;
}) {
  return (
    <a
      href={to}
      className={className}
      onClick={(e) => follow(e, () => goTo(to))}
    >
      {children}
    </a>
  );
}

/** One picture on a card. With `large`, a button draws it larger, with more said, in a dialog. */
function Picture({
  title,
  className = "",
  note,
  large,
  children,
}: {
  title: string;
  className?: string;
  note?: ReactNode;
  large?: ReactNode;
  children?: ReactNode;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [open, setOpen] = useState(false);
  const titleId = useId();
  // Before the effects of what is in it, which may need its size.
  useLayoutEffect(() => {
    if (open) dialog.current?.showModal();
  }, [open]);
  return (
    <figure className={`picture ${className}`}>
      <figcaption>
        <h2>{title}</h2>
        {large && (
          <button
            type="button"
            className="icon-button"
            aria-label={`Enlarge “${title}”`}
            data-tip="Enlarge"
            onClick={() => setOpen(true)}
          >
            <svg className="icon" viewBox="0 0 16 16" aria-hidden="true">
              <path d="M9.5 3H13v3.5M13 3L9 7M6.5 13H3V9.5M3 13l4-4" />
            </svg>
          </button>
        )}
      </figcaption>
      {children}
      {note && <div className="overview-key">{note}</div>}
      {large && (
        <dialog
          ref={dialog}
          className="dialog picture-large"
          aria-labelledby={titleId}
          onClose={() => setOpen(false)}
        >
          {open && (
            <>
              <header className="dialog-heading">
                <h2 id={titleId}>{title}</h2>
                <CloseButton onClose={() => dialog.current?.close()} />
              </header>
              {large}
            </>
          )}
        </dialog>
      )}
    </figure>
  );
}

/** What a picture shows, in words, for whoever can't point at its marks. */
function AsTable({
  caption,
  columns,
  rows,
}: {
  caption: string;
  columns: string[];
  rows: { key: string; cells: ReactNode[] }[];
}) {
  return (
    <details className="picture-table">
      <summary>Show as a table</summary>
      <table>
        <caption className="unseen">{caption}</caption>
        <thead>
          <tr>
            {columns.map((c) => (
              <th key={c} scope="col">
                {c}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.key}>
              {r.cells.map((cell, i) =>
                i === 0 ? (
                  <th key={i} scope="row">
                    {cell}
                  </th>
                ) : (
                  <td key={i}>{cell}</td>
                ),
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </details>
  );
}

/** Wider than a phone, so it scrolls there rather than shrinking its words. */
function Scrolling({
  from = "start",
  children,
}: {
  /** Where it opens: a tree starts at its middle, and the latest days are at their end. */
  from?: "start" | "middle" | "end";
  children: ReactNode;
}) {
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const { scrollWidth, clientWidth } = box.current!;
    box.current!.scrollLeft =
      (scrollWidth - clientWidth) * { start: 0, middle: 0.5, end: 1 }[from];
  }, [from]);
  return (
    <div
      ref={box}
      className="picture-scroll"
      tabIndex={0}
      role="region"
      aria-label="Enlarged picture"
    >
      {children}
    </div>
  );
}

const dayOf = (date: string) =>
  new Date(date).toLocaleDateString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
  });

const plural = (n: number, one: string, many = `${one}s`) =>
  `${n.toLocaleString("en")} ${n === 1 ? one : many}`;

/** How the journey began, as one line under its name. */
function Began({ overview }: { overview: View }) {
  const { began, startedAt } = overview.setup;
  const on = dayOf(startedAt);
  const link = began.link;
  const back = link && (
    <>
      {" "}
      <GoLink to={addressOf(link.journey, link.journeyConcept)}>
        {link.name}
      </GoLink>
      {link.journeyName && link.journeyName !== link.name
        ? `, in ${link.journeyName}`
        : ""}
    </>
  );
  let line;
  switch (began.way) {
    case "chat":
      line = link ? (
        <>
          Started from a Chat at{back}, on {on}.
        </>
      ) : (
        `Started from a Chat in another journey, on ${on}.`
      );
      break;
    case "topic":
      line = (
        <>
          {link ? (
            <>Started from the topic{back}</>
          ) : (
            "Started from a topic in another journey"
          )}
          , on {on}
          {began.knowsWhereItCameFrom ? ", knowing where it came from" : ""}.
        </>
      );
      break;
    case "agent":
      line = `Started by ${began.agent ?? "an agent"} on ${on}.`;
      break;
    case "import":
      line = `Imported${began.agent ? ` by ${began.agent}` : ""} on ${dayOf(began.importedAt ?? startedAt)}${began.exportedAt ? `, from a file exported on ${dayOf(began.exportedAt)}` : ""}.`;
      break;
    default:
      line =
        began.from === "picture"
          ? `Started here from a picture, on ${on}.`
          : began.from === "item" && began.item
            ? `Started here from ${began.item.name}, in ${wordsFor(began.item.sourceId).name}, on ${on}.`
            : `Started here on ${on}.`;
  }
  return (
    <>
      {line}
      {overview.setup.listed &&
        " It is on the Public list, where any visitor can read it."}
    </>
  );
}

/** The goal, the Sources, the models and who has written in it. */
function Setup({ overview }: { overview: View }) {
  const { goal, sources, models, writers } = overview.setup;
  const people = writers.people.map(
    (p) => `${p.name.trim() || "You"} (${plural(p.topics, "topic")})`,
  );
  const agents = writers.agents.map(
    (a) => `${a.name}, an agent (${plural(a.topics, "topic")})`,
  );
  return (
    <section className="sheet" aria-labelledby="overview-setup">
      <h2 id="overview-setup">How it was set up</h2>
      <dl className="overview-setup">
        <dt>Goal</dt>
        <dd>{goal ?? "None: it explores wherever its topics lead."}</dd>
        <dt>Written from</dt>
        <dd>
          {sources.length > 0
            ? sources.map((s) => wordsFor(s).name).join(", ")
            : "The model alone"}
        </dd>
        {models.length > 0 && (
          <>
            <dt>{models.length === 1 ? "Model" : "Models"}</dt>
            <dd>
              {models
                .map(
                  (m) =>
                    `${writerLabel(m.model, m.provider ?? undefined)} (${plural(m.topics, "topic")})`,
                )
                .join(", ")}
            </dd>
          </>
        )}
        {(people.length > 0 || agents.length > 0) && (
          <>
            <dt>Topics added by</dt>
            <dd>{[...people, ...agents].join(", ")}</dd>
          </>
        )}
      </dl>
    </section>
  );
}

/** Where each topic sits in a picture of the tree: the Start in the middle, each step out a ring further. */
function layoutTree(concepts: Concept[], size: number) {
  const children = new Map<string | null, string[]>();
  for (const c of concepts) {
    const list = children.get(c.parent) ?? [];
    list.push(c.id);
    children.set(c.parent, list);
  }
  const leaves = new Map<string, number>();
  const count = (id: string): number => {
    const kids = children.get(id) ?? [];
    const n = kids.length === 0 ? 1 : kids.reduce((s, k) => s + count(k), 0);
    leaves.set(id, n);
    return n;
  };
  const roots = children.get(null) ?? [];
  roots.forEach(count);
  const deepest = Math.max(1, ...concepts.map((c) => c.depth));
  const middle = size / 2;
  const step = (middle - 8) / deepest;
  const at = new Map<string, { x: number; y: number }>();
  const place = (id: string, depth: number, from: number, to: number) => {
    const angle = (from + to) / 2;
    const r = depth * step;
    at.set(id, {
      x: middle + r * Math.cos(angle),
      y: middle + r * Math.sin(angle),
    });
    let start = from;
    for (const kid of children.get(id) ?? []) {
      const span =
        ((to - from) * (leaves.get(kid) ?? 1)) / (leaves.get(id) ?? 1);
      place(kid, depth + 1, start, start + span);
      start += span;
    }
  };
  roots.forEach((id) => place(id, 0, -Math.PI / 2, (Math.PI * 3) / 2));
  return at;
}

const SIZE = 180;
/** Enlarged: the tree's own size, and the room at each side for the names of the topics furthest out. */
const LARGE = 760;
const ASIDE = 170;
const LETTER = 6.9;

const shortened = (name: string) =>
  name.length > 26 ? `${name.slice(0, 25).trimEnd()}…` : name;

/**
 * Names beside their dots, the most important first, leaving out any that would cover one already placed. An unexplored
 * topic's is left out if it would cover a dot too.
 */
function placeNames(
  concepts: Concept[],
  at: Map<string, { x: number; y: number }>,
  radius: (c: Concept) => number,
) {
  const taken: { left: number; right: number; y: number }[] = [];
  return concepts.flatMap((c) => {
    const p = at.get(c.id);
    if (!p) return [];
    const text = shortened(c.name);
    const width = text.length * LETTER;
    const leftward = p.x < LARGE / 2 - 1;
    const x = p.x + (leftward ? -1 : 1) * (radius(c) + 5);
    const left = leftward ? x - width : x;
    const box = { left, right: left + width, y: p.y };
    if (
      c.explored === null &&
      [...at.values()].some(
        (o) =>
          o.x > box.left - 6 &&
          o.x < box.right + 6 &&
          Math.abs(o.y - p.y) < 13 &&
          o !== p,
      )
    )
      return [];
    if (
      taken.some(
        (o) =>
          box.left < o.right + 4 &&
          o.left < box.right + 4 &&
          Math.abs(o.y - box.y) < 15,
      )
    )
      return [];
    taken.push(box);
    return [{ id: c.id, text, x, y: p.y, leftward }];
  });
}

/** The map's tree, drawn the same size for every journey, so their shapes can be compared. */
function Tree({
  overview,
  label,
  dot,
  named,
}: {
  overview: View;
  label: string;
  dot: (c: Concept) => { r: number; className: string; title: string };
  /** The topics to name, the most important first. Drawn large with it, small without. */
  named?: Concept[];
}) {
  const { concepts, crossLinks, bridges } = overview.shape;
  const size = named ? LARGE : SIZE;
  const grown = named ? 2 : 1;
  const at = layoutTree(concepts, size);
  const line = (a: string, b: string) => {
    const p = at.get(a);
    const q = at.get(b);
    return p && q ? { x1: p.x, y1: p.y, x2: q.x, y2: q.y } : null;
  };
  return (
    <svg
      viewBox={
        named
          ? `${-ASIDE} -10 ${LARGE + 2 * ASIDE} ${LARGE + 20}`
          : `0 0 ${SIZE} ${SIZE}`
      }
      className="overview-tree"
      role="img"
      aria-label={label}
    >
      {concepts.map((c) => {
        const l = c.parent && line(c.parent, c.id);
        return l && <line key={`t${c.id}`} className="tree-edge" {...l} />;
      })}
      {crossLinks.map((p) => {
        const l = line(p.from, p.to);
        return (
          l && <line key={`x${p.from}${p.to}`} className="tree-cross" {...l} />
        );
      })}
      {bridges.map((p) => {
        const l = line(p.from, p.to);
        return (
          l && <line key={`b${p.from}${p.to}`} className="tree-bridge" {...l} />
        );
      })}
      {concepts.map((c) => {
        const p = at.get(c.id);
        if (!p) return null;
        const d = dot(c);
        return (
          <circle
            key={c.id}
            cx={p.x}
            cy={p.y}
            r={d.r * grown}
            className={d.className}
            data-tip={`${c.name}: ${d.title}`}
          />
        );
      })}
      {named &&
        placeNames(named, at, (c) => dot(c).r * grown).map((n) => (
          <text
            key={n.id}
            x={n.x}
            y={n.y}
            dy="0.35em"
            textAnchor={n.leftward ? "end" : "start"}
          >
            {n.text}
          </text>
        ))}
    </svg>
  );
}

const stateOf = (c: Concept) =>
  c.read ? "read" : c.explored !== null ? "explored" : "unexplored";
const STATES = {
  read: "Read by you",
  explored: "Explored, not read by you yet",
  unexplored: "Not explored yet",
};

interface PictureProps {
  overview: View;
  /** A topic's name, as a link to it. */
  topic: (t: OverviewTopic) => ReactNode;
}

function Shape({ overview, topic }: PictureProps) {
  const { concepts, crossLinks, bridges } = overview.shape;
  if (concepts.length < 2) return null;
  const deepest = Math.max(...concepts.map((c) => c.depth));
  const read = concepts.filter((c) => c.read).length;
  // In the order they were explored, then those that aren't yet, from the Start out.
  const inOrder = concepts.toSorted(
    (a, b) =>
      (a.explored ?? Infinity) - (b.explored ?? Infinity) || a.depth - b.depth,
  );
  const tree = (named?: Concept[]) => (
    <Tree
      overview={overview}
      named={named}
      label={`Its shape: ${plural(concepts.length, "topic")}, ${plural(deepest, "step")} deep at most, ${read} read by you.`}
      dot={(c) => ({
        r: c.depth === 0 ? 5 : 3.2,
        className: `tree-dot ${stateOf(c)}`,
        title: `${STATES[stateOf(c)].toLowerCase()}${c.explored ? `, explored ${ordinal(c.explored)}` : ""}`,
      })}
    />
  );
  const key = (
    <span className="overview-key">
      <span>
        <i className="tree-dot read" /> Read by you
      </span>
      <span>
        <i className="tree-dot explored" /> Explored
      </span>
      <span>
        <i className="tree-dot unexplored" /> Not yet
      </span>
      {crossLinks.length > 0 && (
        <span>
          <i className="key-line tree-cross" /> Cross-link
        </span>
      )}
      {bridges.length > 0 && (
        <span>
          <i className="key-line tree-bridge" /> Bridge
        </span>
      )}
    </span>
  );
  return (
    <Picture
      title="Its shape"
      note={key}
      large={
        <>
          {key}
          <Scrolling from="middle">{tree(inOrder)}</Scrolling>
          <AsTable
            caption="The journey’s topics"
            columns={["Topic", "Steps from the start", "State"]}
            rows={inOrder.map((c) => ({
              key: c.id,
              cells: [
                c.explored === null ? c.name : topic(c),
                c.depth,
                STATES[stateOf(c)],
              ],
            }))}
          />
        </>
      }
    >
      {tree()}
    </Picture>
  );
}

const ordinal = (n: number) => {
  const tens = n % 100;
  const suffix =
    tens >= 11 && tens <= 13
      ? "th"
      : (({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[n % 10] ??
        "th");
  return `${n}${suffix}`;
};

/** The same tree, with the topics the reader came back to, highlighted or asked about most drawn largest. */
function Attention({ overview, topic }: PictureProps) {
  const { concepts } = overview.shape;
  const weight = (c: Concept) => c.visits + 2 * c.highlights + 2 * c.questions;
  const most = Math.max(0, ...concepts.map(weight));
  if (concepts.length < 2 || most < 2) return null;
  const given = concepts
    .filter((c) => weight(c) > 0)
    .toSorted((a, b) => weight(b) - weight(a));
  const tree = (named?: Concept[]) => (
    <Tree
      overview={overview}
      named={named}
      label="Where your attention went: the topics you read, highlighted and asked about most are drawn largest."
      dot={(c) => {
        const w = weight(c);
        return {
          r: w === 0 ? 1.6 : 2.5 + 6.5 * Math.sqrt(w / most),
          className: `tree-dot ${w === 0 ? "unexplored" : "attention"}`,
          title: [
            plural(c.visits, "visit"),
            c.highlights > 0 && plural(c.highlights, "highlight"),
            c.questions > 0 && plural(c.questions, "question"),
          ]
            .filter(Boolean)
            .join(", "),
        };
      }}
    />
  );
  const key = "Larger for more visits, highlights and questions";
  return (
    <Picture
      title="Where your attention went"
      note={key}
      large={
        <>
          <p className="overview-key">{key}</p>
          <Scrolling from="middle">{tree(given)}</Scrolling>
          <AsTable
            caption="The topics you gave attention to"
            columns={["Topic", "Visits", "Highlights", "Questions"]}
            rows={given.map((c) => ({
              key: c.id,
              cells: [topic(c), c.visits, c.highlights, c.questions],
            }))}
          />
        </>
      }
    >
      {tree()}
    </Picture>
  );
}

/** A day as yyyy-MM-dd in the reader's own time zone, as the server counts them. */
const localDay = (d: Date) => d.toLocaleDateString("en-CA");

/** At most this many weeks of reading are drawn on the page, the latest, and this many enlarged. */
const WEEKS = 26;
const WEEKS_LARGE = 52;

/** A strip of weeks, one square a day, darker the more topics were opened that day. */
function WhenRead({ overview }: { overview: View }) {
  const { readDays, facts, setup } = overview;
  if (readDays.length < 2) return null;
  const note = (weeks: number) =>
    `${plural(facts.daysReadOn, "day")}${
      Date.now() - Date.parse(setup.startedAt) > weeks * 7 * 864e5
        ? `, the last ${weeks} weeks shown`
        : ""
    }`;
  const strip = (weeks: number, large: boolean) => (
    <DayStrip
      title="When you read it"
      readDays={readDays}
      daysReadOn={facts.daysReadOn}
      startedAt={setup.startedAt}
      length={weeks * 7}
      large={large}
    />
  );
  return (
    <Picture
      title="When you read it"
      note={note(WEEKS)}
      large={
        <>
          <p className="overview-key">
            {note(WEEKS_LARGE)}. Darker for more topics opened.
          </p>
          <Scrolling from="end">{strip(WEEKS_LARGE, true)}</Scrolling>
          <AsTable
            caption="The days you read it"
            columns={["Day", "Topics opened"]}
            rows={readDays.toReversed().map((d) => ({
              key: d.day,
              cells: [dayOf(`${d.day}T12:00`), d.visits],
            }))}
          />
        </>
      }
    >
      {strip(WEEKS, false)}
    </Picture>
  );
}

/** The days a Person read on, over the last year, for their own overview. */
export function ReadingDays({
  readDays,
  daysReadOn,
}: {
  readDays: View["readDays"];
  daysReadOn: number;
}) {
  const title = "When you read";
  return (
    <figure>
      <DayStrip
        title={title}
        readDays={readDays}
        daysReadOn={daysReadOn}
        length={365}
      />
      <figcaption>
        <strong>{title}</strong>
        <span className="overview-key">
          {plural(daysReadOn, "day")}, the last 365 days shown
        </span>
      </figcaption>
    </figure>
  );
}

function DayStrip({
  title,
  readDays,
  daysReadOn,
  startedAt,
  length,
  large = false,
}: {
  title: string;
  readDays: View["readDays"];
  daysReadOn: number;
  /** When the journey began, before which there is nothing to show. */
  startedAt?: string;
  /** The most days to show, up to today. */
  length: number;
  /** Names the months and days of the week too. */
  large?: boolean;
}) {
  const visits = new Map(readDays.map((d) => [d.day, d.visits]));
  const most = Math.max(...readDays.map((d) => d.visits));
  const today = new Date();
  today.setHours(12, 0, 0, 0);
  const began = new Date(startedAt ?? 0);
  began.setHours(12, 0, 0, 0);
  const earliest = new Date(today);
  earliest.setDate(earliest.getDate() - length + 1);
  const first = new Date(began > earliest ? began : earliest);
  // Columns start on Monday.
  first.setDate(first.getDate() - ((first.getDay() + 6) % 7));
  const days: { date: Date; day: string; visits: number; hidden: boolean }[] =
    [];
  // Whole weeks, from that Monday to the end of this week.
  const count =
    Math.ceil(
      (Math.round((today.getTime() - first.getTime()) / 864e5) + 1) / 7,
    ) * 7;
  for (let i = 0; i < count; i++) {
    const date = new Date(first);
    date.setDate(first.getDate() + i);
    const day = localDay(date);
    days.push({
      date,
      day,
      visits: visits.get(day) ?? 0,
      hidden: date > today || (!startedAt && date < earliest),
    });
  }
  const cell = 11;
  const gap = 2;
  const weeks = days.length / 7;
  const left = large ? 26 : 0;
  const top = large ? 14 : 0;
  const width = left + weeks * (cell + gap);
  /** Each month over its first week. One with too little room before the next is left out. */
  const months = large
    ? Array.from({ length: weeks }, (_, week) => ({
        week,
        date: days[week * 7].date,
      }))
        .filter(
          ({ week, date }) =>
            week === 0 ||
            date.getMonth() !== days[week * 7 - 7].date.getMonth(),
        )
        .filter(({ week }, i, all) => !all[i + 1] || all[i + 1].week - week > 1)
    : [];
  return (
    <svg
      viewBox={`0 0 ${width} ${top + 7 * (cell + gap)}`}
      className="overview-days"
      role="img"
      aria-label={`${title}: on ${plural(daysReadOn, "day")}, at most ${plural(most, "topic")} opened in a day.`}
      // Enlarged, a long one scrolls on a phone, so that its words can still be read.
      style={{ maxWidth: width * 2, minWidth: large ? width * 1.4 : undefined }}
    >
      {months.map(({ week, date }) => (
        <text key={week} x={left + week * (cell + gap)} y={9}>
          {date.toLocaleDateString("en", { month: "short" })}
        </text>
      ))}
      {large &&
        ["Mon", "Wed", "Fri"].map((d, i) => (
          <text key={d} x={0} y={top + i * 2 * (cell + gap) + 9}>
            {d}
          </text>
        ))}
      {days.map((d, i) =>
        d.hidden ? null : (
          <rect
            key={d.day}
            x={left + Math.floor(i / 7) * (cell + gap)}
            y={top + (i % 7) * (cell + gap)}
            width={cell}
            height={cell}
            rx={2.5}
            className={d.visits ? "day read" : "day"}
            style={
              d.visits
                ? { opacity: 0.3 + 0.7 * Math.sqrt(d.visits / most) }
                : undefined
            }
            data-tip={`${d.date.toLocaleDateString("en", {
              weekday: "short",
              month: "short",
              day: "numeric",
            })}: ${d.visits ? `${plural(d.visits, "topic")} opened` : "not read"}`}
          />
        ),
      )}
    </svg>
  );
}

/** The categorical order for Sources, as the dataviz palette sets it, never cycled. */
const SOURCE_SLOTS = 8;

const capital = (name: string) =>
  name.slice(0, 1).toUpperCase() + name.slice(1);

/** One bar split by the passages each Source gave, the most first, with a label and count for each. */
function WrittenFrom({ overview }: { overview: View }) {
  const { sources, modelAlone, sections } = overview.writtenFrom;
  const total = sources.reduce((s, x) => s + x.passages, 0);
  const title = "What it was written from";
  if (total === 0) {
    return sections > 0 ? (
      <Picture
        title={title}
        note={`The model alone: none of its ${plural(sections, "section")} cites a Source.`}
      />
    ) : null;
  }
  const all = sources.map((s, i) => ({
    key: s.sourceId,
    name: capital(wordsFor(s.sourceId).name),
    passages: s.passages,
    // Those told of together keep one colour, on the page and enlarged.
    slot: Math.min(i + 1, SOURCE_SLOTS),
  }));
  const rest = all.slice(SOURCE_SLOTS - 1);
  const parts =
    rest.length > 1
      ? [
          ...all.slice(0, SOURCE_SLOTS - 1),
          {
            key: "other",
            name: "Others",
            passages: rest.reduce((s, x) => s + x.passages, 0),
            slot: SOURCE_SLOTS,
          },
        ]
      : all;
  const note =
    modelAlone > 0 &&
    `${modelAlone} of its ${plural(sections, "section")} ${modelAlone === 1 ? "cites" : "cite"} nothing, written from the model alone.`;
  return (
    <Picture
      title={title}
      note={note}
      // One Source is all said already.
      large={
        all.length > 1 ? (
          <>
            <table className="source-bars">
              <caption className="unseen">Passages from each Source</caption>
              <thead>
                <tr>
                  <th scope="col">Source</th>
                  <th scope="col">Passages</th>
                  <th scope="col">Share</th>
                </tr>
              </thead>
              <tbody>
                {all.map((s) => (
                  <tr key={s.key}>
                    <th scope="row">
                      {s.name}
                      <span
                        data-slot={s.slot}
                        style={{
                          width: `${(100 * s.passages) / all[0].passages}%`,
                        }}
                      />
                    </th>
                    <td>{s.passages.toLocaleString("en")}</td>
                    <td>
                      {(s.passages / total).toLocaleString("en", {
                        style: "percent",
                        maximumFractionDigits: 1,
                      })}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {note && <p className="overview-key">{note}</p>}
          </>
        ) : undefined
      }
    >
      <div
        className="overview-bar"
        role="img"
        aria-label={`${title}: ${parts.map((p) => `${p.name}, ${plural(p.passages, "passage")}`).join("; ")}.`}
      >
        {parts.map((p) => (
          <span
            key={p.key}
            data-slot={p.slot}
            style={{ flexGrow: p.passages }}
            data-tip={`${p.name}: ${plural(p.passages, "passage")}`}
          />
        ))}
      </div>
      <ul className="overview-legend">
        {parts.map((p) => (
          <li key={p.key}>
            <i data-slot={p.slot} /> {p.name}{" "}
            <span>{plural(p.passages, "passage")}</span>
          </li>
        ))}
      </ul>
    </Picture>
  );
}

type Costs = NonNullable<View["costs"]>;

/** For the owner: what it has cost, how that grew, and by kind of request. */
function Cost({ overview }: { overview: View }) {
  const costs = overview.costs;
  if (!costs || costs.total.calls === 0) return null;
  const kinds = costs.kinds.filter((k) => k.cost.cost > 0);
  const legend = (shown: Costs["kinds"]) =>
    shown.length > 0 && (
      <ul className="overview-legend">
        {shown.map((k) => (
          <li key={k.kind ?? "other"}>
            {k.kind ? (KIND_LABELS[k.kind] ?? k.kind) : "Other"}{" "}
            <span>{money(k.cost.cost)}</span>
          </li>
        ))}
      </ul>
    );
  const unpriced = unpricedNote(costs.total);
  const note = `${unpriced ? `${unpriced}. ` : ""}Only you, its owner, see this.`;
  const total = (
    <p className="overview-total">
      {costs.total.cost === 0 && costs.total.unpriced > 0
        ? "Not priced"
        : money(costs.total.cost)}
    </p>
  );
  let sum = 0;
  const days = costs.days.map((d) => ({
    ...d,
    sum: (sum += d.cost.cost),
  }));
  const grew = days.length > 1 && sum > 0;
  return (
    <Picture
      title="What it has cost"
      note={note}
      large={
        grew ? (
          <>
            {total}
            <Scrolling>
              <Growth days={days} large />
            </Scrolling>
            {legend(kinds)}
            <p className="overview-key">{note}</p>
            <AsTable
              caption="What it cost each day"
              columns={["Day", "Cost", "In all"]}
              rows={days.toReversed().map((d) => ({
                key: d.day,
                cells: [dayOf(`${d.day}T12:00`), priced(d.cost), money(d.sum)],
              }))}
            />
          </>
        ) : undefined
      }
    >
      {total}
      {grew && <Growth days={days} />}
      {legend(kinds.slice(0, 4))}
    </Picture>
  );
}

/** A round amount to draw lines at, so that there are two to five of them. */
function stepFor(top: number) {
  const ten = 10 ** Math.floor(Math.log10(top));
  return [0.2, 0.5, 1].map((n) => n * ten).find((n) => top / n < 6) ?? ten;
}

/** The cost so far, a step up each day anything was asked. Enlarged, it has amounts, dates and each day's own. */
function Growth({
  days,
  large = false,
}: {
  days: (Costs["days"][number] & { sum: number })[];
  large?: boolean;
}) {
  const noon = (day: string) => new Date(`${day}T12:00`);
  const first = noon(days[0].day);
  const last = noon(localDay(new Date()));
  const span = Math.max(1, (last.getTime() - first.getTime()) / 864e5);
  const width = large ? 900 : 400;
  const height = large ? 360 : 90;
  const left = large ? 64 : 1;
  const right = width - (large ? 12 : 1);
  const bottom = height - (large ? 28 : 2);
  const above = large ? 14 : 4;
  const top = days[days.length - 1].sum;
  const x = (day: string) =>
    left +
    ((noon(day).getTime() - first.getTime()) / 864e5 / span) * (right - left);
  const y = (v: number) => bottom - (v / top) * (bottom - above);
  let path = `M${left} ${y(0)}`;
  for (const d of days)
    path += ` H${x(d.day).toFixed(1)} V${y(d.sum).toFixed(1)}`;
  path += ` H${right}`;
  const step = stepFor(top);
  const amounts = large
    ? Array.from({ length: Math.floor(top / step) }, (_, i) => (i + 1) * step)
    : [];
  const short = (d: Date) =>
    d.toLocaleDateString("en", { month: "short", day: "numeric" });
  return (
    <svg
      viewBox={`0 0 ${width} ${height}`}
      className="overview-growth"
      role="img"
      aria-label={`How its cost grew, from ${first.toLocaleDateString("en", { month: "long", day: "numeric" })} to today.`}
    >
      {[0, ...amounts].map((v) => (
        <line
          key={v}
          x1={left}
          x2={right}
          y1={y(v)}
          y2={y(v)}
          className="baseline"
        />
      ))}
      <path d={path} className="growth" />
      {large && (
        <>
          {[0, ...amounts].map((v) => (
            <text key={v} x={left - 8} y={y(v)} dy="0.35em" textAnchor="end">
              {money(v)}
            </text>
          ))}
          <text x={left} y={height - 6}>
            {short(first)}
          </text>
          <text x={right} y={height - 6} textAnchor="end">
            {span > 1 ? "Today" : short(last)}
          </text>
          {days.map((d) => (
            <g
              key={d.day}
              data-tip={`${short(noon(d.day))}: ${priced(d.cost)}, ${money(d.sum)} in all`}
            >
              <circle
                cx={x(d.day)}
                cy={y(d.sum)}
                r={13}
                className="growth-reach"
              />
              <circle
                cx={x(d.day)}
                cy={y(d.sum)}
                r={5}
                className="growth-day"
              />
            </g>
          ))}
        </>
      )}
    </svg>
  );
}

/** What the journey has become: counts, then sentences, each only when it says something. */
function Facts({ overview, topic }: PictureProps) {
  const f = overview.facts;
  const counts: [label: string, value: number, of?: number][] = [
    ["Topics explored", f.explored, f.onMap],
    ["Words", f.words],
    ["Passages cited", f.passages],
    ["Cross-links", f.crossLinks],
    ["Bridges", f.bridges],
    ["Journeys started from it", f.journeysStarted],
    ["Days you read it", f.daysReadOn],
    ["Your Highlights", f.highlights],
    ["Your questions", f.questions],
    ["Your Chats", f.chats],
  ];
  const lines: { key: string; line: ReactNode }[] = [];
  if (f.deepest)
    lines.push({
      key: "deepest",
      line: (
        <>
          Its deepest branch goes {plural(f.deepest.depth, "step")} out, to{" "}
          {topic(f.deepest.topic)}.
        </>
      ),
    });
  if (f.mostRelated && f.mostRelated.count > 1)
    lines.push({
      key: "related",
      line: (
        <>
          {topic(f.mostRelated.topic)} leads to the most topics:{" "}
          {f.mostRelated.count}.
        </>
      ),
    });
  if (f.lastReadAt)
    lines.push({ key: "last", line: `You last read it ${ago(f.lastReadAt)}.` });
  if (f.mostRead && f.mostRead.count > 1)
    lines.push({
      key: "most",
      line: (
        <>
          You’ve opened {topic(f.mostRead.topic)} most: {f.mostRead.count}{" "}
          times.
        </>
      ),
    });
  if (
    f.readLongestAgo &&
    f.readLongestAgo.topic.id !== f.mostRead?.topic.id &&
    Date.now() - Date.parse(f.readLongestAgo.at) > 864e5
  )
    lines.push({
      key: "longest",
      line: (
        <>
          You last opened {topic(f.readLongestAgo.topic)}{" "}
          {ago(f.readLongestAgo.at)}, longer ago than any other.
        </>
      ),
    });
  return (
    <section className="sheet" aria-labelledby="overview-facts">
      <h2 id="overview-facts">What it has become</h2>
      <dl className="overview-counts">
        {counts
          .filter(([, value]) => value > 0)
          .map(([label, value, of]) => (
            <div key={label}>
              <dt>{label}</dt>
              <dd>
                {value.toLocaleString("en")}
                {of !== undefined && (
                  <small> of {of.toLocaleString("en")}</small>
                )}
              </dd>
            </div>
          ))}
      </dl>
      {lines.length > 0 && (
        <ul className="overview-facts">
          {lines.map(({ key, line }) => (
            <li key={key}>{line}</li>
          ))}
        </ul>
      )}
    </section>
  );
}
