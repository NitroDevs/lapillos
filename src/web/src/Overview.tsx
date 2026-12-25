import { CloseButton } from "./CloseButton";
import { useEffect, useRef, useState, type ReactNode } from "react";
import {
  ConceptError,
  fetchJourneyOverview,
  type JourneyOverview,
  type OverviewTopic,
} from "./ai";
import { wordsFor, writerLabel } from "./citations";
import { ago } from "./shelf";
import { KIND_LABELS, money, unpricedNote } from "./spending";

interface Props {
  journeyId: string;
  /** The journey's name, its Start's, for the title while the overview loads. */
  name: string;
  onClose: () => void;
  /** Opens one of the journey's topics, from inside it. Topics are plain names without it, as in the Library. */
  onOpenTopic?: (conceptId: string) => void;
  /** Opens the journey this one was started from. */
  onOpenJourney?: (journeyId: string, conceptId: string) => void;
}

type View = JourneyOverview;

/**
 * One page about a journey: how it began and was set up, facts about what it has become, small pictures of its shape
 * and of how the reader has gone through it, and, for its owner, what it cost. Worked out on the server with no AI.
 */
export function Overview({
  journeyId,
  name,
  onClose,
  onOpenTopic,
  onOpenJourney,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [overview, setOverview] = useState<View | null>(null);
  const [problem, setProblem] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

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

  const topic = (t: OverviewTopic) =>
    onOpenTopic ? (
      <button className="link" onClick={() => onOpenTopic(t.id)}>
        {t.name}
      </button>
    ) : (
      <strong>{t.name}</strong>
    );

  return (
    <dialog
      ref={dialog}
      className="models overview"
      aria-labelledby="overview-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="overview-title">{name}</h2>
        <CloseButton onClose={onClose} />
      </header>
      {overview && <Began overview={overview} onOpenJourney={onOpenJourney} />}
      {problem && <p role="alert">{problem}</p>}
      {!overview && !problem && <p className="costs-loading">Looking…</p>}

      {overview && (
        <>
          <Setup overview={overview} />
          <div className="overview-pictures">
            <Shape overview={overview} />
            <Attention overview={overview} />
            <WhenRead overview={overview} />
            <WrittenFrom overview={overview} />
            <Cost overview={overview} />
          </div>
          <Facts overview={overview} topic={topic} />
        </>
      )}
    </dialog>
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
function Began({
  overview,
  onOpenJourney,
}: {
  overview: View;
  onOpenJourney?: Props["onOpenJourney"];
}) {
  const { began, startedAt } = overview.setup;
  const on = dayOf(startedAt);
  const link = began.link;
  const back = link && (
    <>
      {" "}
      {onOpenJourney ? (
        <button
          className="link"
          onClick={() => onOpenJourney(link.journey, link.journeyConcept)}
        >
          {link.name}
        </button>
      ) : (
        <strong>{link.name}</strong>
      )}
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
  return <p className="overview-began">{line}</p>;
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
    <section aria-labelledby="overview-setup">
      <h3 id="overview-setup">How it was set up</h3>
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
function layoutTree(concepts: View["shape"]["concepts"], size: number) {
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

/** The map's tree, drawn the same size for every journey, so their shapes can be compared. */
function Tree({
  overview,
  label,
  dot,
}: {
  overview: View;
  label: string;
  dot: (c: View["shape"]["concepts"][number]) => {
    r: number;
    className: string;
    title: string;
  };
}) {
  const { concepts, crossLinks, bridges } = overview.shape;
  const at = layoutTree(concepts, SIZE);
  const line = (a: string, b: string) => {
    const p = at.get(a);
    const q = at.get(b);
    return p && q ? { x1: p.x, y1: p.y, x2: q.x, y2: q.y } : null;
  };
  return (
    <svg
      viewBox={`0 0 ${SIZE} ${SIZE}`}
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
          <circle key={c.id} cx={p.x} cy={p.y} r={d.r} className={d.className}>
            <title>{d.title}</title>
          </circle>
        );
      })}
    </svg>
  );
}

const stateOf = (c: View["shape"]["concepts"][number]) =>
  c.read ? "read" : c.explored !== null ? "explored" : "unexplored";

function Shape({ overview }: { overview: View }) {
  const { concepts, crossLinks, bridges } = overview.shape;
  if (concepts.length < 2) return null;
  const deepest = Math.max(...concepts.map((c) => c.depth));
  const read = concepts.filter((c) => c.read).length;
  return (
    <figure>
      <Tree
        overview={overview}
        label={`Its shape: ${plural(concepts.length, "topic")}, ${plural(deepest, "step")} deep at most, ${read} read by you.`}
        dot={(c) => ({
          r: c.depth === 0 ? 5 : 3.2,
          className: `tree-dot ${stateOf(c)}`,
          title: `${
            stateOf(c) === "read"
              ? "Read by you"
              : stateOf(c) === "explored"
                ? "Explored, not read by you yet"
                : "Not explored yet"
          }${c.explored ? `, explored ${ordinal(c.explored)}` : ""}`,
        })}
      />
      <figcaption>
        <strong>Its shape</strong>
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
      </figcaption>
    </figure>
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
function Attention({ overview }: { overview: View }) {
  const { concepts } = overview.shape;
  const weight = (c: (typeof concepts)[number]) =>
    c.visits + 2 * c.highlights + 2 * c.questions;
  const most = Math.max(0, ...concepts.map(weight));
  if (concepts.length < 2 || most < 2) return null;
  return (
    <figure>
      <Tree
        overview={overview}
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
      <figcaption>
        <strong>Where your attention went</strong>
        <span className="overview-key">
          Larger for more visits, highlights and questions
        </span>
      </figcaption>
    </figure>
  );
}

/** A day as yyyy-MM-dd in the reader's own time zone, as the server counts them. */
const localDay = (d: Date) => d.toLocaleDateString("en-CA");

/** At most this many weeks of reading are drawn: the latest. */
const WEEKS = 26;

/** A strip of weeks, one square a day, darker the more topics were opened that day. */
function WhenRead({ overview }: { overview: View }) {
  const { readDays, facts, setup } = overview;
  if (readDays.length < 2) return null;
  return (
    <ReadingDays
      readDays={readDays}
      daysReadOn={facts.daysReadOn}
      startedAt={setup.startedAt}
    />
  );
}

export function ReadingDays({
  readDays,
  daysReadOn,
  startedAt,
}: {
  readDays: View["readDays"];
  daysReadOn: number;
  startedAt?: string;
}) {
  const title = startedAt ? "When you read it" : "When you read";
  const visits = new Map(readDays.map((d) => [d.day, d.visits]));
  const most = Math.max(...readDays.map((d) => d.visits));
  const today = new Date();
  today.setHours(12, 0, 0, 0);
  const began = new Date(startedAt ?? 0);
  began.setHours(12, 0, 0, 0);
  const earliest = new Date(today);
  earliest.setDate(earliest.getDate() - (startedAt ? WEEKS * 7 : 365) + 1);
  const first = new Date(began > earliest ? began : earliest);
  // Columns start on Monday.
  first.setDate(first.getDate() - ((first.getDay() + 6) % 7));
  const days: { day: string; visits: number; future: boolean }[] = [];
  // Whole weeks, from that Monday to the end of this week.
  const count =
    Math.ceil(
      (Math.round((today.getTime() - first.getTime()) / 864e5) + 1) / 7,
    ) * 7;
  for (let i = 0; i < count; i++) {
    const d = new Date(first);
    d.setDate(first.getDate() + i);
    const day = localDay(d);
    days.push({
      day,
      visits: visits.get(day) ?? 0,
      future: d > today || (!startedAt && d < earliest),
    });
  }
  const cell = 11;
  const gap = 2;
  const weeks = days.length / 7;
  return (
    <figure>
      <svg
        viewBox={`0 0 ${weeks * (cell + gap)} ${7 * (cell + gap)}`}
        className="overview-days"
        role="img"
        aria-label={`${title}: on ${plural(daysReadOn, "day")}, at most ${plural(most, "topic")} opened in a day.`}
        style={{ maxWidth: weeks * (cell + gap) * 1.4 }}
      >
        {days.map((d, i) =>
          d.future ? null : (
            <rect
              key={d.day}
              x={Math.floor(i / 7) * (cell + gap)}
              y={(i % 7) * (cell + gap)}
              width={cell}
              height={cell}
              rx={2.5}
              className={d.visits ? "day read" : "day"}
              style={
                d.visits
                  ? { opacity: 0.3 + 0.7 * Math.sqrt(d.visits / most) }
                  : undefined
              }
            >
              <title>
                {new Date(`${d.day}T12:00`).toLocaleDateString("en", {
                  weekday: "short",
                  month: "short",
                  day: "numeric",
                })}
                :{" "}
                {d.visits ? `${plural(d.visits, "topic")} opened` : "not read"}
              </title>
            </rect>
          ),
        )}
      </svg>
      <figcaption>
        <strong>{title}</strong>
        <span className="overview-key">
          {plural(daysReadOn, "day")}
          {!startedAt
            ? ", the last 365 days shown"
            : began < earliest
              ? `, the last ${WEEKS} weeks shown`
              : ""}
        </span>
      </figcaption>
    </figure>
  );
}

/** The categorical order for Sources, as the dataviz palette sets it, never cycled. */
const SOURCE_SLOTS = 8;

/** One bar split by the passages each Source gave, the dearest first, with a label and count for each. */
function WrittenFrom({ overview }: { overview: View }) {
  const { sources, modelAlone, sections } = overview.writtenFrom;
  const total = sources.reduce((s, x) => s + x.passages, 0);
  if (total === 0) {
    return sections > 0 ? (
      <figure className="overview-written">
        <figcaption>
          <strong>What it was written from</strong>
          <span className="overview-key">
            The model alone: none of its {plural(sections, "section")} cites a
            Source.
          </span>
        </figcaption>
      </figure>
    ) : null;
  }
  const shown = sources.slice(0, SOURCE_SLOTS - 1);
  const rest = sources.slice(SOURCE_SLOTS - 1);
  const parts = [
    ...shown.map((s, i) => ({
      key: s.sourceId,
      name: wordsFor(s.sourceId).name,
      passages: s.passages,
      slot: i + 1,
    })),
    ...(rest.length > 0
      ? [
          {
            key: "other",
            name: "Others",
            passages: rest.reduce((s, x) => s + x.passages, 0),
            slot: SOURCE_SLOTS,
          },
        ]
      : []),
  ];
  return (
    <figure className="overview-written">
      <div
        className="overview-bar"
        role="img"
        aria-label={`What it was written from: ${parts.map((p) => `${p.name}, ${plural(p.passages, "passage")}`).join("; ")}.`}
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
      <figcaption>
        <strong>What it was written from</strong>
        <ul className="overview-legend">
          {parts.map((p) => (
            <li key={p.key}>
              <i data-slot={p.slot} /> {p.name}{" "}
              <span>{plural(p.passages, "passage")}</span>
            </li>
          ))}
        </ul>
        {modelAlone > 0 && (
          <span className="overview-key">
            {modelAlone} of its {plural(sections, "section")} cite nothing,
            written from the model alone.
          </span>
        )}
      </figcaption>
    </figure>
  );
}

/** For the owner: what it has cost, how that grew, and by kind of request. */
function Cost({ overview }: { overview: View }) {
  const costs = overview.costs;
  if (!costs || costs.total.calls === 0) return null;
  const width = 220;
  const height = 64;
  const first = new Date(`${costs.days[0]?.day ?? localDay(new Date())}T12:00`);
  const last = new Date();
  const span = Math.max(1, (last.getTime() - first.getTime()) / 864e5);
  let sum = 0;
  const points = costs.days.map((d) => {
    sum += d.cost.cost;
    const x =
      ((new Date(`${d.day}T12:00`).getTime() - first.getTime()) /
        864e5 /
        span) *
      width;
    return { x, sum };
  });
  const top = Math.max(sum, 0.0001);
  const y = (v: number) => height - 2 - (v / top) * (height - 6);
  let path = `M0 ${y(0)}`;
  for (const p of points) path += ` H${p.x.toFixed(1)} V${y(p.sum).toFixed(1)}`;
  path += ` H${width}`;
  const kinds = costs.kinds.filter((k) => k.cost.cost > 0).slice(0, 4);
  return (
    <figure className="overview-cost">
      <p className="overview-total">
        {costs.total.cost === 0 && costs.total.unpriced > 0
          ? "Not priced"
          : money(costs.total.cost)}
      </p>
      {costs.days.length > 1 && (
        <svg
          viewBox={`0 0 ${width} ${height}`}
          className="overview-growth"
          role="img"
          aria-label={`How its cost grew, from ${first.toLocaleDateString("en", { month: "long", day: "numeric" })} to today.`}
        >
          <line x1={0} x2={width} y1={y(0)} y2={y(0)} className="baseline" />
          <path d={path} className="growth" />
        </svg>
      )}
      <figcaption>
        <strong>What it has cost</strong>
        {kinds.length > 0 && (
          <ul className="overview-legend">
            {kinds.map((k) => (
              <li key={k.kind ?? "other"}>
                {k.kind ? (KIND_LABELS[k.kind] ?? k.kind) : "Other"}{" "}
                <span>{money(k.cost.cost)}</span>
              </li>
            ))}
          </ul>
        )}
        <span className="overview-key">
          {unpricedNote(costs.total) && `${unpricedNote(costs.total)}. `}
          Only you, its owner, see this.
        </span>
      </figcaption>
    </figure>
  );
}

/** Facts worked out from the journey, each only when it says something. */
function Facts({
  overview,
  topic,
}: {
  overview: View;
  topic: (t: OverviewTopic) => ReactNode;
}) {
  const f = overview.facts;
  const lines: ReactNode[] = [];
  if (f.onMap > 1)
    lines.push(
      `${f.explored} of its ${f.onMap} topics are explored${f.explored === f.onMap ? ": all of them" : ""}.`,
    );
  if (f.deepest)
    lines.push(
      <>
        Its deepest branch goes {plural(f.deepest.depth, "step")} out, to{" "}
        {topic(f.deepest.topic)}.
      </>,
    );
  if (f.mostRelated && f.mostRelated.count > 1)
    lines.push(
      <>
        {topic(f.mostRelated.topic)} leads to the most topics:{" "}
        {f.mostRelated.count}.
      </>,
    );
  const across = [
    f.crossLinks > 0 && plural(f.crossLinks, "cross-link"),
    f.bridges > 0 && plural(f.bridges, "Bridge"),
    f.journeysStarted > 0 &&
      `${plural(f.journeysStarted, "journey")} started from its topics`,
  ].filter(Boolean);
  if (across.length > 0) lines.push(`${across.join(", ")}.`);
  if (f.words > 0)
    lines.push(
      `${plural(f.words, "word")}${f.passages > 0 ? `, citing ${plural(f.passages, "passage")}` : ""}.`,
    );
  if (f.lastReadAt)
    lines.push(
      `You last read it ${ago(f.lastReadAt)}${f.daysReadOn > 1 ? `, on ${plural(f.daysReadOn, "day")} in all` : ""}.`,
    );
  if (f.mostRead && f.mostRead.count > 1)
    lines.push(
      <>
        You’ve opened {topic(f.mostRead.topic)} most: {f.mostRead.count} times.
      </>,
    );
  if (
    f.readLongestAgo &&
    f.readLongestAgo.topic.id !== f.mostRead?.topic.id &&
    Date.now() - Date.parse(f.readLongestAgo.at) > 864e5
  )
    lines.push(
      <>
        You last opened {topic(f.readLongestAgo.topic)}{" "}
        {ago(f.readLongestAgo.at)}, longer ago than any other.
      </>,
    );
  const yours = [
    f.highlights > 0 && plural(f.highlights, "highlight"),
    f.questions > 0 && plural(f.questions, "question"),
    f.chats > 0 && plural(f.chats, "chat"),
  ].filter(Boolean);
  if (yours.length > 0) lines.push(`Yours: ${yours.join(", ")}.`);
  if (lines.length === 0) return null;
  return (
    <section aria-labelledby="overview-facts">
      <h3 id="overview-facts">What it has become</h3>
      <ul className="overview-facts">
        {lines.map((l, i) => (
          <li key={i}>{l}</li>
        ))}
      </ul>
    </section>
  );
}
