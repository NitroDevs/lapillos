import { useCallback, useEffect, useState } from 'react';
import { addressOf, placeIn } from './address';
import {
  ConceptError, fetchJourney, recentJourneys, searchConcepts, startJourney,
  type JourneyView, type RecentJourney, type SearchResult,
} from './ai';
import { Canvas } from './Canvas';
import { StillGround } from './Ground';
import { prefersReducedMotion } from './motion';
import { excerptParts } from './search';

const EXAMPLES = ['Photosynthesis', 'Roman concrete', 'Jazz harmony', 'Coral reefs', 'Black holes'];

const idInAddress = () => placeIn(location).journeyId;
const messageOf = (error: unknown) => (error instanceof ConceptError ? error.message : 'Something went wrong.');

export function App() {
  const [journey, setJourney] = useState<JourneyView | null>(null);
  /** The Concept to open the journey at, instead of where the reader left off. */
  const [startAt, setStartAt] = useState<string | null>(null);
  const [opening, setOpening] = useState(idInAddress() !== null);
  const [leaving, setLeaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const show = useCallback((next: JourneyView, at: string | null = null) => {
    setStartAt(at);
    document.title = `${next.concepts.find((c) => c.id === next.rootId)!.name} · Lapillos`;
    setJourney(next);
    setLeaving(true);
    setTimeout(() => setLeaving(false), prefersReducedMotion() ? 0 : 500);
  }, []);

  /** Shows whatever the address says: a journey, or the start page. */
  const followAddress = useCallback(async () => {
    const { journeyId: id, conceptId } = placeIn(location);
    setError(null);
    setJourney(null);
    setOpening(id !== null);
    document.title = 'Lapillos';
    if (!id) return;
    try {
      const found = await fetchJourney(id);
      if (idInAddress() !== id) return;
      // Once opened there, the journey's own address is enough: reloading picks up where the reader is by then.
      if (conceptId) history.replaceState(null, '', addressOf(id));
      show(found, conceptId);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setOpening(false);
    }
  }, [show]);

  useEffect(() => {
    void followAddress();
    window.addEventListener('popstate', followAddress);
    return () => window.removeEventListener('popstate', followAddress);
  }, [followAddress]);

  const go = (address: string) => {
    history.pushState(null, '', address);
    void followAddress();
  };

  const start = async (concept: string, useWikipedia: boolean) => {
    if (!concept.trim() || opening) return;
    setError(null);
    setOpening(true);
    try {
      const started = await startJourney(concept, useWikipedia);
      history.pushState(null, '', addressOf(started.id));
      show(started);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setOpening(false);
    }
  };

  return (
    <>
      {journey && (
        <Canvas
          key={journey.id}
          saved={journey}
          startAt={startAt}
          onLeave={() => go('/')}
          onDeleted={() => {
            // Replaced, so that Back does not return to a journey that is gone.
            history.replaceState(null, '', '/');
            void followAddress();
          }}
        />
      )}
      {(!journey || leaving) && (
        <Start
          onStart={start}
          onOpen={(id, conceptId) => go(addressOf(id, conceptId))}
          leaving={leaving}
          opening={opening}
          error={error}
        />
      )}
    </>
  );
}

interface StartProps {
  onStart: (concept: string, useWikipedia: boolean) => void;
  onOpen: (journeyId: string, conceptId?: string) => void;
  leaving: boolean;
  opening: boolean;
  error: string | null;
}

function Start({ onStart, onOpen, leaving, opening, error }: StartProps) {
  const [concept, setConcept] = useState('');
  const [useWikipedia, setUseWikipedia] = useState(false);
  const [recent, setRecent] = useState<RecentJourney[]>([]);
  const [recentError, setRecentError] = useState<string | null>(null);
  useEffect(() => {
    recentJourneys().then(setRecent, (e) => setRecentError(messageOf(e)));
  }, []);
  const [search, setSearch] = useState('');
  const { found, searchError } = useSearch(search);
  const problem = error ?? recentError ?? searchError;

  return (
    <main className="start" data-leaving={leaving || undefined} inert={leaving}>
      <StillGround />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          onStart(concept, useWikipedia);
        }}
      >
        <h1>
          <label htmlFor="concept">What are you curious about?</label>
        </h1>
        <div className="seed">
          <input
            id="concept"
            value={concept}
            onChange={(e) => setConcept(e.target.value)}
            placeholder="Name a concept"
            maxLength={60}
            autoComplete="off"
            autoFocus
          />
          <button disabled={!concept.trim() || opening}>Explore</button>
        </div>
        <label className="use-wikipedia">
          <input type="checkbox" checked={useWikipedia} onChange={(e) => setUseWikipedia(e.target.checked)} />
          <span>
            <strong>Use Wikipedia</strong>: write from its articles, and cite them
          </span>
        </label>
        {problem && <p role="alert">{problem}</p>}
        {recent.length > 0 ? (
          <section className="recent" aria-labelledby="recent">
            <div className="recent-head">
              <h2 id="recent">Your journeys</h2>
              <input
                type="search"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key !== 'Enter') return;
                  e.preventDefault(); // The search is not the concept to explore.
                  if (found?.[0]) onOpen(found[0].journeyId, found[0].conceptId);
                }}
                placeholder="Search them"
                aria-label="Search your journeys"
                autoComplete="off"
              />
            </div>
            {search.trim() ? (
              <Found text={search} results={found} onOpen={onOpen} />
            ) : (
              <ul>
                {recent.map((j) => (
                  <li key={j.id}>
                    <a href={addressOf(j.id)} onClick={(e) => follow(e, () => onOpen(j.id))}>
                      <strong>{j.name}</strong>
                      <span>
                        {j.explored} {j.explored === 1 ? 'concept' : 'concepts'}, {ago(j.updatedAt)}
                      </span>
                    </a>
                  </li>
                ))}
              </ul>
            )}
          </section>
        ) : (
          <>
            <p>Read about it, then follow what it touches. Your map grows as you go.</p>
            <div className="examples">
              {EXAMPLES.map((name, i) => (
                <button type="button" key={name} data-tone={i + 1} data-shape={i} onClick={() => onStart(name, useWikipedia)}>
                  {name}
                </button>
              ))}
            </div>
          </>
        )}
        <small>Written by AI. Check anything you plan to rely on.</small>
      </form>
    </main>
  );
}

/** Results for the words typed so far, or null while they are on their way. */
function useSearch(text: string) {
  const [found, setFound] = useState<SearchResult[] | null>(null);
  const [searchError, setSearchError] = useState<string | null>(null);
  useEffect(() => {
    setFound(null);
    setSearchError(null);
    if (!text.trim()) return;
    const abort = new AbortController();
    // Waits for a pause in typing.
    const timer = setTimeout(() => {
      searchConcepts(text, abort.signal).then(setFound, (e) => abort.signal.aborted || setSearchError(messageOf(e)));
    }, 150);
    return () => {
      clearTimeout(timer);
      abort.abort();
    };
  }, [text]);
  return { found, searchError };
}

interface FoundProps {
  text: string;
  results: SearchResult[] | null;
  onOpen: (journeyId: string, conceptId: string) => void;
}

/** Explored Concepts that match a search. Each opens its journey at that Concept. */
function Found({ text, results, onOpen }: FoundProps) {
  if (!results) return null;
  if (results.length === 0) return <p className="none">No explored concept mentions “{text.trim()}”.</p>;
  return (
    <ul aria-label="Concepts found">
      {results.map((r) => (
        <li key={r.conceptId}>
          <a href={addressOf(r.journeyId, r.conceptId)} onClick={(e) => follow(e, () => onOpen(r.journeyId, r.conceptId))}>
            <strong>{r.name}</strong>
            <span>
              {r.route.length > 0 ? r.route.join(' › ') : 'Start of its journey'}, {ago(r.exploredAt)}
            </span>
            <q>
              {excerptParts(r.excerpt).map((part, i) => (part.match ? <mark key={i}>{part.text}</mark> : part.text))}
            </q>
          </a>
        </li>
      ))}
    </ul>
  );
}

/** Follows a link within the app, unless it is being opened in a new tab or window. */
function follow(e: React.MouseEvent, open: () => void) {
  if (e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  open();
}

const relative = new Intl.RelativeTimeFormat('en', { numeric: 'auto' });

function ago(date: string) {
  const minutes = (Date.now() - Date.parse(date)) / 60_000;
  if (minutes < 1) return 'just now';
  if (minutes < 60) return relative.format(-Math.floor(minutes), 'minute');
  if (minutes < 60 * 24) return relative.format(-Math.floor(minutes / 60), 'hour');
  if (minutes < 60 * 24 * 30) return relative.format(-Math.floor(minutes / 60 / 24), 'day');
  return new Date(date).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' });
}
