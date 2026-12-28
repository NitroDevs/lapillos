import { useEffect, useRef, useState } from "react";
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
      const { total, journeys } = await fetchPublicList(after?.next ?? 0);
      const known = after?.journeys ?? [];
      const links = new Set(known.map((j) => j.link));
      setList({
        total,
        journeys: [...known, ...journeys.filter((j) => !links.has(j.link))],
        // With nothing more to give, there is no more to ask for.
        next: journeys.length ? (after?.next ?? 0) + journeys.length : Infinity,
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

/** The list beside the sign-in, or nothing while there is none: signing in goes on without it. */
export function ListBesideSignIn() {
  const found = usePublicList();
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
  const { list, problem } = found;
  useEffect(() => {
    document.title = "Public journeys · Lapillos";
  }, []);
  return (
    <main className="public-list-page">
      <StillGround />
      <section className="public-list" aria-labelledby="public-list">
        <Logo size={40} />
        <h1 id="public-list">Public journeys</h1>
        {list?.total === 0 ? (
          <p>No journeys are listed here now.</p>
        ) : (
          <p>Anyone can read these, without signing in.</p>
        )}
        {list ? (
          <Journeys {...found} />
        ) : (
          problem && <p role="alert">{problem}</p>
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
  if (!list) return null;
  const { total, journeys, next } = list;
  const showMore = async () => {
    const before = journeys.length;
    await more();
    // The button goes with the last page, and would drop the focus.
    requestAnimationFrame(() =>
      shown.current?.querySelectorAll("a")[before]?.focus(),
    );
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
          disabled={asking}
        >
          {asking ? "Loading…" : "Show more"}
        </button>
      )}
    </div>
  );
}
