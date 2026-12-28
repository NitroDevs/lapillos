import { useEffect, useState } from "react";
import {
  ConceptError,
  fetchPersonOverview,
  type PersonOverviewView as View,
} from "./ai";
import { addressOf, follow, goTo } from "./address";
import { PageHead } from "./PageHead";
import { ByKind, ByModel, Total } from "./Costs";
import { ReadingDays } from "./Overview";
import { wordsFor } from "./citations";
import { SUBJECTS } from "./shelf";
import { priced, unpricedNote, type CostView } from "./spending";

type Journey = View["journeys"][number];

/** The page of every journey the reader has, and how they have read them. */
export function PersonOverview() {
  const [view, setView] = useState<View | null>(null);
  const [problem, setProblem] = useState("");
  useEffect(() => {
    let gone = false;
    fetchPersonOverview().then(
      (v) => !gone && setView(v),
      (e) =>
        !gone &&
        setProblem(
          e instanceof ConceptError ? e.message : "Something went wrong.",
        ),
    );
    return () => {
      gone = true;
    };
  }, []);
  return (
    <>
      <PageHead title="Overview">
        All your journeys together, and how you have read them.
      </PageHead>
      <div className="sheet costs overview person-overview">
        {problem ? (
          <p role="alert">{problem}</p>
        ) : view ? (
          <Report view={view} />
        ) : (
          <p role="status">Loading…</p>
        )}
      </div>
    </>
  );
}

const beginnings = {
  home: "Start page",
  chat: "Chat",
  topic: "Another topic",
  agent: "Agent",
  import: "Import",
};
const nameOf = (j: Journey) => j.name + (j.archivedAt ? " (archived)" : "");
const dateOf = (at: string) =>
  new Date(at).toLocaleDateString("en", { dateStyle: "medium" });
const monthName = (month: string) =>
  new Date(`${month}-01T12:00`).toLocaleDateString("en", {
    month: "short",
    year: "numeric",
  });

function Report({ view }: { view: View }) {
  const { journeys, shared, totals, readDays, spending } = view;
  // Group local starts in the same calendar as the server's spending series.
  const calendar = new Intl.DateTimeFormat("sv-SE", {
    year: "numeric",
    month: "2-digit",
    timeZone: view.timeZone,
  });
  const months = spending.months.map(({ month, cost }) => {
    const started = journeys.filter(
      (j) => calendar.format(new Date(j.startedAt)) === month,
    );
    const imports = started.filter((j) => j.began === "import").length;
    return { month, cost, imports, count: started.length };
  });
  const busiest = months.toSorted((a, b) => b.count - a.count)[0];
  const biggest = journeys.toSorted((a, b) => b.explored - a.explored)[0];
  const read = journeys
    .filter((j) => j.lastReadAt)
    .toSorted((a, b) => Date.parse(b.lastReadAt!) - Date.parse(a.lastReadAt!));
  const listed = journeys.filter((j) => j.listed);
  const latest = read[0],
    oldest = read.at(-1);
  return (
    <>
      <dl className="person-totals">
        {[
          ["Journeys", totals.journeys],
          ["Archived", totals.archived],
          ["Topics explored", totals.explored],
          ["Days read", totals.daysReadOn],
          ["Shared with you", totals.sharedWithYou],
        ].map(([label, value]) => (
          <div key={label}>
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {!journeys.length && <p>You haven’t started a journey yet.</p>}
      <ul className="overview-facts">
        {biggest && journeys.length > 1 && biggest.explored > 0 && (
          <li>
            Most topics explored: <strong>{nameOf(biggest)}</strong> (
            {biggest.explored}).
          </li>
        )}
        {latest?.lastReadAt && (
          <li>
            Last read: <strong>{nameOf(latest)}</strong> on{" "}
            {dateOf(latest.lastReadAt)}.
          </li>
        )}
        {oldest?.lastReadAt && oldest.lastReadAt !== latest?.lastReadAt && (
          <li>
            Longest since you read it: <strong>{nameOf(oldest)}</strong> on{" "}
            {dateOf(oldest.lastReadAt)}.
          </li>
        )}
        {busiest && busiest.count > 1 && (
          <li>
            Busiest month for starts in the past year:{" "}
            <strong>{monthName(busiest.month)}</strong> ({busiest.count}).
          </li>
        )}
      </ul>
      <div className="overview-pictures">
        {journeys.length > 0 && (
          <Months
            title="When journeys began"
            note="Blue for new journeys, orange for imports"
            bars={months.map((m) => ({
              month: m.month,
              value: m.count,
              imports: m.imports,
              label: `${m.count} total, ${m.imports} imported`,
            }))}
          />
        )}
        <Months
          title="Your spending"
          note="Past 12 months in your time zone"
          bars={months.map(({ month, cost }) => ({
            month,
            value: cost.cost,
            label: priced(cost),
          }))}
        />
        {readDays.length > 0 && (
          <ReadingDays readDays={readDays} daysReadOn={totals.daysReadOn} />
        )}
      </div>
      {journeys.length > 0 && (
        <section>
          <h2>What you explore</h2>
          <div className="overview-pictures">
            <Groups
              title="By subject"
              journeys={journeys}
              labels={(j) => [
                j.subject ? SUBJECTS[j.subject] : "No subject yet",
              ]}
              topics
            />
            <Groups
              title="Sources used"
              journeys={journeys}
              labels={(j) =>
                j.sources.length
                  ? j.sources.map((s) => wordsFor(s).name)
                  : ["Model alone"]
              }
            />
            <Groups
              title="How journeys began"
              journeys={journeys}
              labels={(j) => [beginnings[j.began]]}
            />
          </div>
        </section>
      )}
      {listed.length > 0 && (
        <section>
          <h2>On the Public list</h2>
          <p>Any visitor can read these of yours, without signing in.</p>
          <ul>
            {listed.map((j) => (
              <li key={j.id}>
                <a
                  className="link"
                  href={addressOf(j.id)}
                  onClick={(e) => follow(e, () => goTo(addressOf(j.id)))}
                >
                  {j.name}
                </a>
              </li>
            ))}
          </ul>
        </section>
      )}
      <JourneyCosts journeys={journeys} />
      {shared.length > 0 && (
        <section>
          <h2>Shared with you</h2>
          <table>
            <tbody>
              {shared.map((j) => (
                <tr key={j.id}>
                  <th scope="row">
                    {j.name} · {j.owner.name}
                    <br />
                    <small>
                      {j.lastReadAt
                        ? `Last read ${dateOf(j.lastReadAt)}`
                        : "Not read yet"}
                      {j.listed && ". On the Public list"}
                    </small>
                  </th>
                  <td>You: {priced(j.yourCost)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
      <section>
        <h2>Your requests</h2>
        <p>
          Estimated costs across all journeys. Interrupted calls may be missing.
        </p>
        <Total label="All time" cost={spending.total} />
        <Total label="This month (UTC)" cost={spending.thisMonth} />
        <ByKind kinds={spending.kinds} />
        <ByModel models={spending.models} />
        {spending.deletedJourneys.calls > 0 && (
          <Total
            label="Included from deleted or inaccessible journeys"
            cost={spending.deletedJourneys}
          />
        )}
        {spending.noJourney.calls > 0 && (
          <Total label="Included without a journey" cost={spending.noJourney} />
        )}
      </section>
    </>
  );
}

function Months({
  title,
  note,
  bars,
}: {
  title: string;
  note: string;
  bars: { month: string; value: number; imports?: number; label: string }[];
}) {
  const max = Math.max(...bars.map((b) => b.value)) || 1;
  return (
    <figure>
      <figcaption>
        <strong>{title}</strong>
        <span className="overview-key">{note}</span>
      </figcaption>
      <svg
        viewBox="0 0 300 112"
        role="img"
        aria-label={`${title}: ${bars
          .map((b) => `${monthName(b.month)} ${b.label}`)
          .join(", ")}`}
      >
        {bars.map(({ month, value, imports = 0, label }, i) => {
          const height = (86 * value) / max;
          return (
            <g key={month} transform={`translate(${i * 25} 0)`}>
              <title>
                {monthName(month)}: {label}
              </title>
              <rect width="25" height="112" fill="transparent" />
              <rect
                x="4"
                y={90 - height}
                width="17"
                height={height || 1}
                fill={height ? "var(--series-1)" : "#ddd"}
              />
              <rect
                x="4"
                y={90 - height}
                width="17"
                height={(86 * imports) / max}
                fill="var(--series-2)"
              />
              <text x="12" y="106" fontSize="11" textAnchor="middle">
                {monthName(month)[0]}
              </text>
            </g>
          );
        })}
      </svg>
      <details>
        <summary>Monthly figures</summary>
        <table aria-label={title}>
          <tbody>
            {bars.map(({ month, label }) => (
              <tr key={month}>
                <th scope="row">{monthName(month)}</th>
                <td>{label}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </figure>
  );
}

function Groups({
  title,
  journeys,
  labels,
  topics,
}: {
  title: string;
  journeys: Journey[];
  labels: (j: Journey) => string[];
  topics?: boolean;
}) {
  const groups = new Map<string, { count: number; explored: number }>();
  for (const j of journeys) {
    for (const label of labels(j)) {
      const group = groups.get(label) ?? { count: 0, explored: 0 };
      group.count++;
      group.explored += j.explored;
      groups.set(label, group);
    }
  }
  const rows = [...groups].toSorted((a, b) => b[1].count - a[1].count);
  return (
    <figure>
      <figcaption>
        <strong>{title}</strong>
        <span className="overview-key">
          {topics ? "Journeys / topics explored" : "Journeys"}
        </span>
      </figcaption>
      {rows.map(([label, { count, explored }]) => (
        <div key={label} className="person-group">
          <span>{label}</span>
          <strong>
            {count}
            {topics && ` / ${explored}`}
          </strong>
          <svg width="100%" height="5" aria-hidden="true">
            <rect
              width={`${(100 * count) / journeys.length}%`}
              height="5"
              rx="2"
              fill="var(--series-1)"
            />
          </svg>
        </div>
      ))}
    </figure>
  );
}

function sum(costs: CostView[]) {
  return costs.reduce((a, b) => ({
    cost: a.cost + b.cost,
    calls: a.calls + b.calls,
    unpriced: a.unpriced + b.unpriced,
    inputTokens: a.inputTokens + b.inputTokens,
    outputTokens: a.outputTokens + b.outputTokens,
  }));
}

function JourneyCosts({ journeys }: { journeys: Journey[] }) {
  const ranked = journeys
    .filter((j) => j.cost.calls)
    .toSorted((a, b) => b.cost.cost - a.cost.cost);
  if (!ranked.length) return null;
  const rows = ranked.slice(0, 5).map((j) => ({
    label: nameOf(j),
    cost: j.cost,
    yourCost: j.yourCost,
    id: j.id,
  }));
  const rest = ranked.slice(5);
  if (rest.length)
    rows.push({
      label: `Other journeys (${rest.length})`,
      cost: sum(rest.map((j) => j.cost)),
      yourCost: sum(rest.map((j) => j.yourCost)),
      id: "rest",
    });
  return (
    <section>
      <h2>Most expensive journeys</h2>
      <table>
        <caption>Everyone’s requests, all time</caption>
        <tbody>
          {rows.map(({ id, label, cost, yourCost }) => (
            <tr key={id}>
              <th scope="row">{label}</th>
              <td>
                {priced(cost)}
                {(cost.calls !== yourCost.calls ||
                  cost.cost !== yourCost.cost) && (
                  <small> · You: {priced(yourCost)}</small>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <small>{unpricedNote(sum(ranked.map((j) => j.cost)))}</small>
    </section>
  );
}
