import { PersonOverview } from "./PersonOverview";
import { useEffect, useRef, useState } from "react";
import { addressOf } from "./address";
import {
  archiveJourney,
  ConceptError,
  findJourneys,
  importJourney,
  searchConcepts,
  type JourneySummary,
  type LibraryPage,
  type SearchResult,
  ownerName,
  type Subject,
  type Whose,
} from "./ai";
import { DeleteJourney } from "./DeleteJourney";
import { Masthead } from "./Masthead";
import { Costs } from "./Costs";
import { Overview } from "./Overview";
import { Models } from "./Models";
import {
  AGES,
  ago,
  byPeriod,
  conceptCount,
  SORTS,
  SUBJECTS,
  WHOLE_LIBRARY,
  type LibraryView,
} from "./shelf";
import { excerptParts } from "./search";

/** The server gives no more results than this for one search. */
const MOST_FOUND = 30;

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

interface Props {
  view: LibraryView;
  onView: (view: LibraryView) => void;
  onOpen: (journeyId: string, conceptId?: string) => void;
  onNew: () => void;
  /** Goes to All journeys, as it was last left. */
  onHome: () => void;
  leaving: boolean;
  /** Why a journey could not be opened. */
  error: string | null;
}

/** Every Knowledge Journey: to browse by Subject and age, to search, and to clear out. */
export function Library({
  view,
  onView,
  onOpen,
  onNew,
  onHome,
  leaving,
  error,
}: Props) {
  const searching = view.search.trim() !== "";
  const { page, pageError, loadingMore, more, remove } = useJourneys(view);
  const { found, searchError } = useSearch(view);
  const [deleting, setDeleting] = useState<JourneySummary | null>(null);
  /** The journey whose overview is open. */
  const [overviewOf, setOverviewOf] = useState<JourneySummary | null>(null);
  const [bringBackError, setBringBackError] = useState<string | null>(null);
  const bringBack = async (journey: JourneySummary) => {
    setBringBackError(null);
    try {
      await archiveJourney(journey.id, false);
      remove(journey);
    } catch (error) {
      setBringBackError(messageOf(error));
    }
  };
  const [importing, setImporting] = useState(false);
  const [choosingModel, setChoosingModel] = useState(false);
  const [personOverview, setPersonOverview] = useState(false);
  const [showingCosts, setShowingCosts] = useState(false);
  const [importError, setImportError] = useState<string | null>(null);
  const importFile = async (file: File | undefined) => {
    if (!file) return;
    setImporting(true);
    setImportError(null);
    try {
      onOpen((await importJourney(file)).id);
    } catch (error) {
      setImportError(messageOf(error));
    } finally {
      setImporting(false);
    }
  };
  const change = (part: Partial<LibraryView>) => onView({ ...view, ...part });
  const all = page?.subjects.reduce((sum, s) => sum + s.count, 0) ?? 0;
  const narrowed = view.subject !== null || view.age !== null;
  const counts = (Object.keys(SUBJECTS) as Subject[])
    .map((subject) => ({
      subject,
      count: page?.subjects.find((s) => s.subject === subject)?.count ?? 0,
    }))
    .filter(({ subject, count }) => count > 0 || view.subject === subject);
  const withCount = (name: string, count: number) =>
    searching || !page ? name : `${name} (${count})`;
  const problem =
    importError ?? error ?? pageError ?? searchError ?? bringBackError;

  return (
    <main
      className="library"
      data-leaving={leaving || undefined}
      inert={leaving}
    >
      {/* Leaving, the map's own is already in its place. */}
      {!leaving && (
        <Masthead
          onHome={onHome}
          items={[
            { label: "New journey", onSelect: onNew },
            {
              label: "AI models",
              onSelect: () => setChoosingModel(true),
              adminOnly: true,
            },
            {
              label: "Costs",
              onSelect: () => setShowingCosts(true),
            },
          ]}
        />
      )}
      <header>
        <h1>
          {view.whose === "shared"
            ? "Shared with you"
            : view.archived
              ? "Archived journeys"
              : "Your journeys"}
        </h1>
        <input
          type="search"
          value={view.search}
          onChange={(e) => change({ search: e.target.value })}
          onKeyDown={(e) =>
            e.key === "Enter" &&
            found?.[0] &&
            onOpen(found[0].journeyId, found[0].conceptId)
          }
          placeholder="Search everything you can read"
          aria-label="Search your journeys and those shared with you"
          autoComplete="off"
        />
        <button
          className="open-overview"
          onClick={() => setPersonOverview(true)}
        >
          Overview
        </button>
        <label className="import" aria-disabled={importing || undefined}>
          {importing ? "Importing…" : "Import journey"}
          <input
            type="file"
            accept=".json,application/json"
            disabled={importing}
            onChange={(e) => {
              void importFile(e.target.files?.[0]);
              e.target.value = "";
            }}
          />
        </label>
        <button className="new" onClick={onNew}>
          New journey
        </button>
      </header>

      {/* One column beside the shelves: whose journeys, and their Subjects. */}
      <div className="library-side">
        {!searching && (
          <nav className="whose" aria-label="Whose journeys">
            {(
              [
                ["mine", "Mine"],
                ["shared", "Shared with me"],
              ] as [Whose, string][]
            ).map(([whose, label]) => (
              <button
                key={whose}
                aria-pressed={view.whose === whose && !view.archived}
                onClick={() => change({ whose, archived: false })}
              >
                {label}
              </button>
            ))}
            {/* Only the reader's own journeys are archived, and only when some are. */}
            {(view.archived ||
              (view.whose === "mine" && (page?.archived ?? 0) > 0)) && (
              <button
                aria-pressed={view.archived}
                onClick={() => change({ whose: "mine", archived: true })}
              >
                Archived{page?.archived !== undefined && ` (${page.archived})`}
              </button>
            )}
          </nav>
        )}

        <nav aria-label="Subjects">
          <button
            aria-pressed={view.subject === null}
            onClick={() => change({ subject: null })}
          >
            <i />
            All subjects
            {!searching && page && <span>{all}</span>}
          </button>
          {counts.map(({ subject, count }) => (
            <button
              key={subject}
              aria-pressed={view.subject === subject}
              onClick={() => change({ subject })}
            >
              <i data-subject={subject} />
              {SUBJECTS[subject]}
              {!searching && page && <span>{count}</span>}
            </button>
          ))}
        </nav>
      </div>

      <div className="shelves">
        <div className="sorting">
          <p role="status">
            {searching
              ? found &&
                (found.length >= MOST_FOUND
                  ? `The ${MOST_FOUND} best matches`
                  : `${conceptCount(found.length)} found`)
              : page &&
                `${page.total} ${page.total === 1 ? "journey" : "journeys"}`}
          </p>
          {/* Stands in for the list of Subjects where there is no room for it. */}
          <Choice<Subject>
            className="subject"
            label="Subject"
            none={withCount("All subjects", all)}
            options={Object.fromEntries(
              counts.map((c) => [
                c.subject,
                withCount(SUBJECTS[c.subject], c.count),
              ]),
            )}
            value={view.subject}
            onChange={(subject) => change({ subject })}
          />
          <Choice
            label="Last added to"
            none="Any time"
            options={AGES}
            value={view.age}
            onChange={(age) => change({ age })}
          />
          {!searching && (
            <Choice
              label="Order"
              options={SORTS}
              value={view.sort}
              onChange={(sort) => change({ sort: sort ?? "Latest" })}
            />
          )}
        </div>
        {problem && <p role="alert">{problem}</p>}

        {searching
          ? found && (
              <Found
                text={view.search}
                narrowed={narrowed}
                results={found}
                onOpen={onOpen}
              />
            )
          : page && (
              <Shelves
                view={view}
                journeys={page.journeys}
                onOpen={onOpen}
                onDelete={setDeleting}
                onOverview={setOverviewOf}
                onBringBack={(j) => void bringBack(j)}
              />
            )}

        {narrowed && (searching ? found?.length === 0 : page?.total === 0) && (
          <button
            className="widen"
            onClick={() =>
              onView({
                ...WHOLE_LIBRARY,
                search: view.search,
                sort: view.sort,
                whose: view.whose,
                archived: view.archived,
              })
            }
          >
            Look in all subjects and times
          </button>
        )}
        {!searching && page && page.journeys.length < page.total && (
          <More
            onMore={more}
            loading={loadingMore}
            failed={pageError !== null}
          />
        )}
      </div>

      {deleting && (
        <DeleteJourney
          journeyId={deleting.id}
          name={deleting.name}
          explored={deleting.explored}
          onDeleted={() => {
            remove(deleting);
            setDeleting(null);
          }}
          onCancel={() => setDeleting(null)}
        />
      )}
      {choosingModel && <Models onClose={() => setChoosingModel(false)} />}
      {personOverview && (
        <PersonOverview onClose={() => setPersonOverview(false)} />
      )}
      {showingCosts && <Costs onClose={() => setShowingCosts(false)} />}
      {overviewOf && (
        <Overview
          journeyId={overviewOf.id}
          name={overviewOf.name}
          onClose={() => setOverviewOf(null)}
          onOpenJourney={(id) => {
            setOverviewOf(null);
            onOpen(id);
          }}
        />
      )}
    </main>
  );
}

interface ChoiceProps<K extends string> {
  className?: string;
  label: string;
  /** What choosing nothing is called, where that is possible. */
  none?: string;
  options: Partial<Record<K, string>>;
  value: K | null;
  onChange: (value: K | null) => void;
}

function Choice<K extends string>({
  className,
  label,
  none,
  options,
  value,
  onChange,
}: ChoiceProps<K>) {
  return (
    <label className={className}>
      {label}
      <select
        value={value ?? ""}
        onChange={(e) => onChange((e.target.value || null) as K | null)}
      >
        {none && <option value="">{none}</option>}
        {(Object.keys(options) as K[]).map((key) => (
          <option key={key} value={key}>
            {options[key]}
          </option>
        ))}
      </select>
    </label>
  );
}

interface ShelvesProps {
  view: LibraryView;
  journeys: JourneySummary[];
  onOpen: (journeyId: string) => void;
  onDelete: (journey: JourneySummary) => void;
  onOverview: (journey: JourneySummary) => void;
  /** Puts an archived journey in the main list again. */
  onBringBack: (journey: JourneySummary) => void;
}

/** Journeys in order, under the stretch of time they belong to when the order is by date. */
function Shelves({
  view,
  journeys,
  onOpen,
  onDelete,
  onOverview,
  onBringBack,
}: ShelvesProps) {
  if (journeys.length === 0) {
    return (
      <p>
        {view.subject || view.age
          ? "No journeys here."
          : view.archived
            ? "No archived journeys."
            : view.whose === "shared"
              ? "Nobody has shared a journey yet. Shared ones are listed here."
              : "No journeys yet. Start one, and it is kept here."}
      </p>
    );
  }
  const dated = view.sort === "Latest" || view.sort === "Oldest";
  const groups = dated
    ? byPeriod(journeys, new Date())
    : [{ period: null, journeys }];
  return groups.map((group) => (
    <section key={group.period} aria-label={group.period ?? SORTS[view.sort]}>
      {group.period && <h2>{group.period}</h2>}
      <ul>
        {group.journeys.map((j) => (
          <li key={j.id}>
            <a
              href={addressOf(j.id)}
              onClick={(e) => follow(e, () => onOpen(j.id))}
            >
              <Pebble journey={j} />
              <strong>{j.name}</strong>
              {j.summary && <p>{j.summary}</p>}
              {j.goal && <p className="goal">Goal: {j.goal}</p>}
              {j.includes.length > 0 && (
                <p className="includes">{includes(j)}</p>
              )}
              <small>
                {j.explored === 0
                  ? "Not written yet"
                  : conceptCount(j.explored)}
                , {ago(j.updatedAt)}
                {j.subject && !view.subject && `, ${SUBJECTS[j.subject]}`}
              </small>
              {(j.access === "read" || j.access === "edit") && (
                <small className="whose">
                  {ownerName(j.owner ?? undefined)}’s,{" "}
                  {j.access === "read" ? "to read" : "to read and add to"}
                </small>
              )}
              {j.access === "owner" && j.sharing && j.sharing !== "private" && (
                <small className="whose">
                  Shared with everyone
                  {j.sharing === "read" ? " to read" : " to add to"}
                </small>
              )}
            </a>
            {j.archivedAt && (
              <button
                className="bring-back"
                onClick={() => onBringBack(j)}
                aria-label={`Bring back ${j.name}`}
                title="Put it in the main list again"
              >
                Bring back
              </button>
            )}
            <button
              className="overview-open"
              onClick={() => onOverview(j)}
              aria-label={`Overview of ${j.name}`}
              title="Overview"
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <circle cx="8" cy="8" r="5.6" />
                <path d="M8 7.4v3.4M8 5.2v.1" />
              </svg>
            </button>
            {(j.access ?? "owner") === "owner" && (
              <button
                className="delete"
                onClick={() => onDelete(j)}
                aria-label={`Delete ${j.name}`}
                title="Delete"
              >
                <svg viewBox="0 0 16 16" aria-hidden="true">
                  <path d="M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5M6.8 7v3.8M9.2 7v3.8" />
                </svg>
              </button>
            )}
          </li>
        ))}
      </ul>
    </section>
  ));
}

/** Coloured by Subject, and larger the more has been explored. */
function Pebble({ journey }: { journey: JourneySummary }) {
  const size = Math.min(44, 12 + 6 * Math.log2(journey.explored + 1));
  return (
    <span className="pebble" aria-hidden="true">
      <i
        data-subject={journey.subject ?? undefined}
        style={{ width: size, height: size * 0.86 }}
      />
    </span>
  );
}

function includes({ includes: names, explored }: JourneySummary) {
  const others = explored - 1 - names.length;
  return `With ${names.join(", ")}${others > 0 ? ` and ${others} more` : ""}`;
}

/** Fetches the next page as it comes into view. After a failure it waits to be pressed. */
function More({
  onMore,
  loading,
  failed,
}: {
  onMore: () => void;
  loading: boolean;
  failed: boolean;
}) {
  const button = useRef<HTMLButtonElement>(null);
  const latest = useRef(onMore);
  latest.current = onMore;
  useEffect(() => {
    if (loading || failed) return;
    const watcher = new IntersectionObserver(
      ([entry]) => entry.isIntersecting && latest.current(),
      { rootMargin: "600px" },
    );
    watcher.observe(button.current!);
    return () => watcher.disconnect();
  }, [loading, failed]);
  return (
    <button ref={button} className="widen" onClick={onMore} disabled={loading}>
      {loading ? "Loading…" : "Show more"}
    </button>
  );
}

/** The journeys that fit the view so far. What was there stays until a new answer arrives. */
function useJourneys({ subject, age, sort, whose, archived }: LibraryView) {
  const [page, setPage] = useState<LibraryPage | null>(null);
  const [pageError, setPageError] = useState<string | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const asked = useRef<AbortController>(null);

  const load = (skip: number) => {
    asked.current?.abort();
    const abort = (asked.current = new AbortController());
    setPageError(null);
    setLoadingMore(skip > 0);
    findJourneys(
      { subject, age, sort, whose, archived, skip },
      abort.signal,
    ).then(
      (next) => {
        if (abort.signal.aborted) return;
        setLoadingMore(false);
        setPage((shown) => {
          if (skip === 0 || !shown) return next;
          // One that changed meanwhile may have moved onto this page.
          const known = new Set(shown.journeys.map((j) => j.id));
          return {
            ...next,
            journeys: [
              ...shown.journeys,
              ...next.journeys.filter((j) => !known.has(j.id)),
            ],
          };
        });
      },
      (e) => {
        if (abort.signal.aborted) return;
        setLoadingMore(false);
        setPageError(messageOf(e));
      },
    );
  };
  useEffect(() => {
    load(0);
    return () => asked.current?.abort();
    // Loads again when the view changes; load itself is new each render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [subject, age, sort, whose, archived]);

  /** Takes a journey off the shelves: deleted, or brought back from the archived ones. */
  const remove = (gone: JourneySummary) =>
    setPage(
      (shown) =>
        shown && {
          total: shown.total - 1,
          subjects: shown.subjects.map((s) =>
            s.subject === gone.subject ? { ...s, count: s.count - 1 } : s,
          ),
          journeys: shown.journeys.filter((j) => j.id !== gone.id),
          archived:
            shown.archived !== undefined && gone.archivedAt
              ? shown.archived - 1
              : shown.archived,
        },
    );

  return {
    page,
    pageError,
    loadingMore,
    more: () => load(page?.journeys.length ?? 0),
    remove,
  };
}

/** Results for the words typed so far, or null while the first are on their way. */
function useSearch({ search, subject, age }: LibraryView) {
  const [found, setFound] = useState<SearchResult[] | null>(null);
  const [searchError, setSearchError] = useState<string | null>(null);
  const text = search.trim();
  useEffect(() => {
    setSearchError(null);
    if (!text) {
      setFound(null);
      return;
    }
    const abort = new AbortController();
    // Waits for a pause in typing.
    const timer = setTimeout(() => {
      searchConcepts(text, { subject, age }, abort.signal).then(
        (results) => abort.signal.aborted || setFound(results),
        (e) => abort.signal.aborted || setSearchError(messageOf(e)),
      );
    }, 150);
    return () => {
      clearTimeout(timer);
      abort.abort();
    };
  }, [text, subject, age]);
  return { found, searchError };
}

interface FoundProps {
  text: string;
  narrowed: boolean;
  results: SearchResult[];
  onOpen: (journeyId: string, conceptId: string) => void;
}

/** Explored Concepts that match a search. Each opens its journey at that Concept. */
function Found({ text, narrowed, results, onOpen }: FoundProps) {
  if (results.length === 0)
    return (
      <p>
        No explored concept {narrowed && "here "}mentions “{text.trim()}”.
      </p>
    );
  return (
    <ul className="found" aria-label="Concepts found">
      {results.map((r) => (
        <li key={r.conceptId}>
          <a
            href={addressOf(r.journeyId, r.conceptId)}
            onClick={(e) => follow(e, () => onOpen(r.journeyId, r.conceptId))}
          >
            <span className="found-name">
              <strong>{r.name}</strong>
              {r.alsoCalled && (
                <span className="also-called">also called {r.alsoCalled}</span>
              )}
              {r.archived && <span className="archived-mark">Archived</span>}
            </span>
            <small>
              {r.route.length > 0
                ? r.route.join(" › ")
                : "Start of its journey"}
              , {ago(r.exploredAt)}
              {r.whose === "shared" &&
                `, in ${ownerName(r.owner ?? undefined)}’s ${r.journeyName}`}
            </small>
            <q>
              {excerptParts(r.excerpt).map((part, i) =>
                part.match ? <mark key={i}>{part.text}</mark> : part.text,
              )}
            </q>
          </a>
        </li>
      ))}
    </ul>
  );
}

/** Follows a link within the app, unless it is being opened in a new tab or window. */
export function follow(e: React.MouseEvent, open: () => void) {
  if (e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  open();
}
