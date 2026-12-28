import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { ConceptError, fetchPublicList, type ListedJourney } from "./ai";
import { StillGround } from "./Ground";
import { Goal, Pebble, SubjectName } from "./JourneyShelf";
import { Logo } from "./Logo";
import { ago } from "./shelf";

// The Public list: the journeys their owners show to anyone who visits. It is beside the sign-in, and at an address of
// its own, which visitors can reach where something else asks them to sign in first. See docs/sign-in-and-sharing.md.

export const PUBLIC_LIST = "/p";

export const isPublicList = (where: { pathname: string }) =>
  /^\/p\/?$/.test(where.pathname);

/** Put after a journey's address on the list, to say that the reader came from there. */
const FROM_LIST = "#list";

/**
 * Whether the reader came to this page from the list. What says so is taken out of the address, so that a copy of it is
 * only the journey's, and is kept with the browser's history, so that a reload still knows.
 */
export function cameFromList() {
  if (location.hash === FROM_LIST)
    history.replaceState({ fromList: true }, "", location.pathname);
  return !!(history.state as { fromList?: boolean } | null)?.fromList;
}

interface Listed {
  total: number;
  journeys: ListedJourney[];
  /** Where the next page starts. Journeys may move up the list meanwhile, so it isn't how many are shown. */
  next: number;
}

/** The first page, asked for at once, and the pages after it. */
function usePublicList() {
  const [list, setList] = useState<Listed | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [asking, setAsking] = useState(false);
  const load = async (after: Listed | null) => {
    setAsking(true);
    setProblem(null);
    try {
      let from = after?.next ?? 0;
      let page = await fetchPublicList(from);
      // Those taken off the list since moved the rest up, past where this page starts.
      const gone = (after?.total ?? 0) - page.total;
      if (gone > 0) {
        from = Math.max(from - gone, 0);
        page = await fetchPublicList(from);
      }
      const { total, journeys } = page;
      const known = after?.journeys ?? [];
      const links = new Set(known.map((j) => j.link));
      setList({
        total,
        journeys: [...known, ...journeys.filter((j) => !links.has(j.link))],
        // With nothing more to give, there is no more to ask for.
        next: journeys.length ? from + journeys.length : Infinity,
      });
    } catch (e) {
      setProblem(
        e instanceof ConceptError ? e.message : "Something went wrong.",
      );
    } finally {
      setAsking(false);
    }
  };
  useEffect(() => {
    void load(null);
  }, []);
  return { list, problem, asking, more: () => load(list) };
}

/** How long the sign-in waits for the list, so that it needn't move as the list comes. */
const LONGEST_WAIT = 1000;

/**
 * The list to put beside the sign-in: null when there is none, as signing in goes on without it, and undefined while
 * it is worth waiting for.
 */
export function useListBesideSignIn(): React.ReactNode {
  const found = usePublicList();
  const [waited, setWaited] = useState(false);
  useEffect(() => {
    const timer = setTimeout(() => setWaited(true), LONGEST_WAIT);
    return () => clearTimeout(timer);
  }, []);
  if (!found.list && !found.problem && !waited) return undefined;
  if (!found.list?.total) return null;
  return (
    <section className="public-list" aria-labelledby="public-list">
      <h2 id="public-list">Public journeys</h2>
      <p>Anyone can read these, without signing in.</p>
      <Journeys {...found} />
    </section>
  );
}

/** The list on a page of its own. */
export function PublicListPage() {
  const found = usePublicList();
  const { list, problem, asking, more } = found;
  useEffect(() => {
    document.title = "Public journeys · Lapillos";
  }, []);
  return (
    <main className="public-list-page">
      <StillGround />
      <section className="public-list" aria-labelledby="public-list">
        <Logo size={40} />
        <h1 id="public-list">Public journeys</h1>
        <p role="status">
          {!list
            ? asking && "Loading…"
            : list.total === 0
              ? "No journeys are listed here now."
              : "Anyone can read these, without signing in."}
        </p>
        {list ? (
          <Journeys {...found} />
        ) : (
          problem && (
            <>
              <p role="alert">{problem}</p>
              <button className="button" onClick={() => void more()}>
                Try again
              </button>
            </>
          )
        )}
        <p>
          <a className="link" href="/">
            Go to Lapillos
          </a>
        </p>
      </section>
    </main>
  );
}

const plural = (n: number, one: string) =>
  `${n.toLocaleString("en")} ${n === 1 ? one : `${one}s`}`;

const dayOf = (date: string) =>
  new Date(date).toLocaleDateString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
  });

function Journeys({
  list,
  problem,
  asking,
  more,
}: ReturnType<typeof usePublicList>) {
  const shown = useRef<HTMLUListElement>(null);
  const pendingFocus = useRef<number | null>(null);
  // A response can arrive a frame before React commits the new links.
  useLayoutEffect(() => {
    const before = pendingFocus.current;
    if (before === null || asking) return;
    pendingFocus.current = null;
    if (problem) return;
    const links = shown.current?.querySelectorAll("a");
    if (!links) return;
    const to =
      links[before] ??
      (document.activeElement === document.body
        ? links[links.length - 1]
        : null);
    to?.focus();
  }, [list, asking, problem]);
  if (!list) return null;
  const { total, journeys, next } = list;
  const showMore = async () => {
    if (asking) return;
    pendingFocus.current = journeys.length;
    await more();
  };
  return (
    <div className="shelves">
      <ul ref={shown}>
        {journeys.map((j) => (
          <li key={j.link}>
            {/* A page of its own, loaded apart from the sign-in. */}
            <a href={j.link + FROM_LIST}>
              <Pebble subject={j.subject} explored={j.topics} />
              <strong>{j.name}</strong>
              {j.goal && <Goal goal={j.goal} />}
              {j.summary && <p>{j.summary}</p>}
              <span className="facts">
                {j.subject && <SubjectName subject={j.subject} />}
                <span>{plural(j.topics, "topic")}</span>
                {j.connections > 0 && (
                  <span>{plural(j.connections, "connection")}</span>
                )}
                {j.crossLinks > 0 && (
                  <span>{plural(j.crossLinks, "cross-link")}</span>
                )}
              </span>
              <small>
                Started {dayOf(j.startedAt)}, changed {ago(j.updatedAt)}
              </small>
            </a>
          </li>
        ))}
      </ul>
      {problem && <p role="alert">{problem}</p>}
      {next < total && (
        <button
          className="button"
          onClick={() => void showMore()}
          // Not disabled, which would drop the focus.
          aria-disabled={asking}
        >
          {asking ? "Loading…" : "Show more"}
        </button>
      )}
    </div>
  );
}
