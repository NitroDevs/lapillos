import type { ReactNode } from "react";
import { addressOf, follow, goTo, overviewAddressOf } from "./address";
import {
  ownerName,
  type JourneySort,
  type JourneySummary,
  type Subject,
} from "./ai";
import { TryExample } from "./TryExample";
import {
  ago,
  byPeriod,
  conceptCount,
  SORTS,
  SUBJECTS,
  type LibraryLayout,
  type LibraryView,
} from "./shelf";

interface Doing {
  onOpen: (journeyId: string) => void;
  onDelete: (journey: JourneySummary) => void;

  /** Puts an archived journey in the main list again. */
  onBringBack: (journey: JourneySummary) => void;
}

interface ShelvesProps extends Doing {
  view: LibraryView;
  layout: LibraryLayout;
  journeys: JourneySummary[];
  onSort: (sort: JourneySort) => void;
}

/** Journeys in order, as cards or as a list. */
export function Shelves({ view, layout, journeys, ...rest }: ShelvesProps) {
  if (journeys.length === 0) {
    const none =
      !view.subject && !view.age && !view.archived && view.whose === "mine";
    if (none)
      return (
        <>
          <p>No journeys yet. Start one, and it is kept here.</p>
          <TryExample onOpen={rest.onOpen} />
        </>
      );
    return (
      <p>
        {view.subject || view.age
          ? "No journeys here."
          : view.archived
            ? "No archived journeys."
            : "Nobody has shared a journey yet. Shared ones are listed here."}
      </p>
    );
  }
  return layout === "list" ? (
    <List sort={view.sort} journeys={journeys} {...rest} />
  ) : (
    <Cards sort={view.sort} journeys={journeys} {...rest} />
  );
}

/** Under the stretch of time they belong to when the order is by date. */
function Cards({
  sort,
  journeys,
  onOpen,
  ...doing
}: Doing & { sort: JourneySort; journeys: JourneySummary[] }) {
  const dated = sort === "Latest" || sort === "Oldest";
  const groups = dated
    ? byPeriod(journeys, new Date())
    : [{ period: null, journeys }];
  return groups.map((group) => (
    <section key={group.period} aria-label={group.period ?? SORTS[sort]}>
      {group.period && <h2>{group.period}</h2>}
      <ul>
        {group.journeys.map((j) => (
          <li key={j.id}>
            <a
              href={addressOf(j.id)}
              onClick={(e) => follow(e, () => onOpen(j.id))}
            >
              <Pebble subject={j.subject} explored={j.explored} />
              <strong>{j.name}</strong>
              {j.goal && <Goal goal={j.goal} />}
              {j.summary && <p>{j.summary}</p>}
              {j.includes.length > 0 && (
                <p className="includes">{includes(j)}</p>
              )}
              <span className="facts">
                {j.subject && <SubjectName subject={j.subject} />}
                <span>
                  {j.explored === 0
                    ? "Not written yet"
                    : conceptCount(j.explored)}
                </span>
                <span>{ago(j.updatedAt)}</span>
              </span>
              <SharedPill journey={j} />
              {j.listed && <ListedPill />}
              <Linked journey={j} />
            </a>
            <Actions journey={j} {...doing} />
          </li>
        ))}
      </ul>
    </section>
  ));
}

/** One row for each journey, ordered from its headings too. */
function List({
  sort,
  journeys,
  onOpen,
  onSort,
  ...doing
}: Doing & {
  sort: JourneySort;
  journeys: JourneySummary[];
  onSort: (sort: JourneySort) => void;
}) {
  const heading = (
    label: string,
    next: JourneySort,
    sorted?: "ascending" | "descending",
  ) => (
    <th scope="col" aria-sort={sorted}>
      <button onClick={() => onSort(next)}>
        {label}
        <svg viewBox="0 0 10 12" aria-hidden="true">
          {sorted && (
            <path
              d={
                sorted === "ascending"
                  ? "M5 11V1.5M1.5 5L5 1.5 8.5 5"
                  : "M5 1v9.5M1.5 7L5 10.5 8.5 7"
              }
            />
          )}
        </svg>
      </button>
    </th>
  );
  return (
    <table className="journey-list" aria-label="Journeys">
      <thead>
        <tr>
          {heading("Name", "Name", sort === "Name" ? "ascending" : undefined)}
          <th scope="col">Subject</th>
          {heading(
            "Concepts",
            "Largest",
            sort === "Largest" ? "descending" : undefined,
          )}
          {heading(
            "Last added to",
            sort === "Latest" ? "Oldest" : "Latest",
            sort === "Latest"
              ? "descending"
              : sort === "Oldest"
                ? "ascending"
                : undefined,
          )}
          <th scope="col">Sharing and links</th>
          <th scope="col">
            <span className="unseen">Actions</span>
          </th>
        </tr>
      </thead>
      <tbody>
        {journeys.map((j) => (
          <tr key={j.id}>
            <th scope="row">
              <a
                href={addressOf(j.id)}
                onClick={(e) => follow(e, () => onOpen(j.id))}
              >
                {j.name}
              </a>
              {j.goal && <Goal goal={j.goal} />}
            </th>
            <td>
              {j.subject && (
                <>
                  <span className="folded-heading">Subject: </span>
                  <SubjectName subject={j.subject} />
                </>
              )}
            </td>
            <td className="count">
              {j.explored}
              {/* Its heading says so, where there is room for headings. */}
              <span className="folded">
                {j.explored === 1 ? " concept" : " concepts"}
              </span>
            </td>
            <td>
              <span className="folded-heading">Last added to: </span>
              {ago(j.updatedAt)}
            </td>
            <td className="ties">
              <SharedPill journey={j} />
              {j.listed && <ListedPill />}
              <Linked journey={j} />
            </td>
            <td className="actions">
              <Actions journey={j} {...doing} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

const Icon = ({ children }: { children: ReactNode }) => (
  <svg className="mark" viewBox="0 0 16 16" aria-hidden="true">
    {children}
  </svg>
);

export function Goal({ goal }: { goal: string }) {
  return (
    <p className="goal">
      <Icon>
        <path d="M4 14V2.5M4 3h8l-2 2.8L12 8.6H4" />
      </Icon>
      <span>
        <span className="unseen">Goal: </span>
        {goal}
      </span>
    </p>
  );
}

export function SubjectName({ subject }: { subject: Subject }) {
  return (
    <span className="subject-name">
      <i data-subject={subject} />
      {SUBJECTS[subject]}
    </span>
  );
}

/** Said to everyone who may open it, as what they add to it is then read by any visitor. */
function ListedPill() {
  return (
    <span className="shared-pill">
      <Icon>
        <circle cx="8" cy="8" r="5.8" />
        <path d="M2.2 8h11.6M8 2.2c3.4 3.4 3.4 8.2 0 11.6M8 2.2c-3.4 3.4-3.4 8.2 0 11.6" />
      </Icon>
      <span>On the Public list</span>
    </span>
  );
}

/** Whose it is when it is someone else's, and who else may read it when it is the reader's own and shared. */
function SharedPill({ journey: j }: { journey: JourneySummary }) {
  const theirs = j.access === "read" || j.access === "edit";
  if (!theirs && (!j.sharing || j.sharing === "private")) return null;
  return (
    <span className="shared-pill">
      <Icon>
        <circle cx="6" cy="5.4" r="2.4" />
        <path d="M1.6 13c.3-2.6 2-4 4.4-4s4.1 1.4 4.4 4M10.4 3.2a2.4 2.4 0 010 4.4M12 9.4c1.4.6 2.2 1.8 2.4 3.6" />
      </Icon>
      <span>
        {theirs
          ? `${ownerName(j.owner ?? undefined)}’s, ${j.access === "read" ? "to read" : "to read and add to"}`
          : j.sharing === "read"
            ? "Everyone can read"
            : "Everyone can add"}
      </span>
    </span>
  );
}

/** The journeys this one was started from, or that were started from it. Only those the reader may open are given. */
function Linked({ journey }: { journey: JourneySummary }) {
  const ledTo = journey.ledTo ?? [];
  const lines = [
    journey.startedFrom && `Started from ${journey.startedFrom.name}`,
    ledTo.length === 1 && `Led to ${ledTo[0].name}`,
    ledTo.length > 1 && `Led to ${ledTo.length} journeys`,
  ].filter((line) => typeof line === "string");
  return lines.map((line) => (
    <span
      key={line}
      className="linked"
      data-tip={
        ledTo.length > 1 && line.startsWith("Led")
          ? ledTo.map((l) => l.name).join(", ")
          : undefined
      }
    >
      <Icon>
        <path d="M6.7 9.3a2.6 2.6 0 010-3.7l2-2a2.6 2.6 0 013.7 3.7l-1 1M9.3 6.7a2.6 2.6 0 010 3.7l-2 2a2.6 2.6 0 01-3.7-3.7l1-1" />
      </Icon>
      <span>
        {line}
        {ledTo.length > 1 && line.startsWith("Led") && (
          <span className="unseen">
            : {ledTo.map((l) => l.name).join(", ")}
          </span>
        )}
      </span>
    </span>
  ));
}

function Actions({
  journey: j,
  onBringBack,
  onDelete,
}: Omit<Doing, "onOpen"> & { journey: JourneySummary }) {
  return (
    <>
      {j.archivedAt && (
        <button
          className="bring-back"
          onClick={() => onBringBack(j)}
          aria-label={`Bring back ${j.name}`}
          data-tip="Put it in the main list again"
        >
          Bring back
        </button>
      )}
      <a
        className="overview-open"
        href={overviewAddressOf(j.id)}
        onClick={(e) => follow(e, () => goTo(overviewAddressOf(j.id)))}
        aria-label={`Overview of ${j.name}`}
        data-tip="Overview"
      >
        <svg viewBox="0 0 16 16" aria-hidden="true">
          <circle cx="8" cy="8" r="5.6" />
          <path d="M8 7.4v3.4M8 5.2v.1" />
        </svg>
      </a>
      {(j.access ?? "owner") === "owner" && (
        <button
          className="delete"
          onClick={() => onDelete(j)}
          aria-label={`Delete ${j.name}`}
          data-tip="Delete"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5M6.8 7v3.8M9.2 7v3.8" />
          </svg>
        </button>
      )}
    </>
  );
}

/** Coloured by Subject, and larger the more has been explored. */
export function Pebble({
  subject,
  explored,
}: {
  subject: Subject | null;
  explored: number;
}) {
  const size = Math.min(44, 12 + 6 * Math.log2(explored + 1));
  return (
    <span className="pebble" aria-hidden="true">
      <i
        data-subject={subject ?? undefined}
        style={{ width: size, height: size * 0.86 }}
      />
    </span>
  );
}

function includes({ includes: names, explored }: JourneySummary) {
  const others = explored - 1 - names.length;
  return `With ${names.join(", ")}${others > 0 ? ` and ${others} more` : ""}`;
}
