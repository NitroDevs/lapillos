import { useCallback, useEffect, useRef, useState } from 'react';
import { addressOf, placeIn } from './address';
import {
  ConceptError, fetchJourney, findJourneys, getModels, getSources, onSignInExpired, startJourney, type JourneyView, type LibraryPage, type ModelView,
} from './ai';
import { Canvas } from './Canvas';
import { StillGround } from './Ground';
import { follow, Library } from './Library';
import { Masthead } from './Masthead';
import { Costs } from './Costs';
import { Models } from './Models';
import { addressOfLibrary, ago, conceptCount, libraryIn } from './shelf';
import { prefersReducedMotion } from './motion';

/** How many journeys the start page offers to pick up again. The rest are in the Library. */
const LATEST = 4;
const EXAMPLES = ['Photosynthesis', 'Roman concrete', 'Jazz harmony', 'Coral reefs', 'Black holes'];

const idInAddress = () => placeIn(location).journeyId;
const messageOf = (error: unknown) => (error instanceof ConceptError ? error.message : 'Something went wrong.');

export function App() {
  const [journey, setJourney] = useState<JourneyView | null>(null);
  /** The Concept to open the journey at, instead of where the reader left off. */
  const [startAt, setStartAt] = useState<string | null>(null);
  /** What the Library shows, or null on the start page. */
  const [library, setLibrary] = useState(() => libraryIn(location));
  /** Where leaving a journey leads: the Library as it was. */
  const libraryAddress = useRef('/journeys');
  if (library) libraryAddress.current = addressOfLibrary(library);
  const [opening, setOpening] = useState(idInAddress() !== null);
  /** A request found the reader's sign-in has run out. */
  const [signedOut, setSignedOut] = useState(false);
  useEffect(() => onSignInExpired(() => setSignedOut(true)), []);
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
    if (!id) {
      setLibrary(libraryIn(location));
      return;
    }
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

  const start = async (concept: string, useWikipedia: boolean, useZotero: boolean) => {
    if (!concept.trim() || opening) return;
    setError(null);
    setOpening(true);
    try {
      const started = await startJourney(concept, useWikipedia, useZotero);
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
      {signedOut && (
        <div className="signed-out" role="alert">
          <p>
            <strong>Your sign-in has run out.</strong> Nothing written so far is lost.
          </p>
          {/* Loading the page goes through the sign-in, and comes back here. */}
          <button onClick={() => location.reload()}>Sign in again</button>
        </div>
      )}
      {journey && (
        <Canvas
          key={journey.id}
          saved={journey}
          startAt={startAt}
          onLeave={() => go(libraryAddress.current)}
          onNew={() => go('/')}
          onDeleted={() => {
            // Replaced, so that Back does not return to a journey that is gone.
            history.replaceState(null, '', libraryAddress.current);
            void followAddress();
          }}
        />
      )}
      {(!journey || leaving) && library && (
        <Library
          view={library}
          onView={(view) => {
            history.replaceState(null, '', addressOfLibrary(view));
            setLibrary(view);
          }}
          onOpen={(id, conceptId) => go(addressOf(id, conceptId))}
          onNew={() => go('/')}
          onHome={() => go(libraryAddress.current)}
          leaving={leaving}
          error={error}
        />
      )}
      {(!journey || leaving) && !library && (
        <Start
          onStart={start}
          onOpen={(id) => go(addressOf(id))}
          onLibrary={() => go('/journeys')}
          leaving={leaving}
          opening={opening}
          error={error}
        />
      )}
    </>
  );
}

/** Where this browser keeps the reader's last choice, for the next journey. */
const USE_WIKIPEDIA = 'lapillos.useWikipedia';
const USE_ZOTERO = 'lapillos.useZotero';

interface StartProps {
  onStart: (concept: string, useWikipedia: boolean, useZotero: boolean) => void;
  onOpen: (journeyId: string) => void;
  onLibrary: () => void;
  leaving: boolean;
  opening: boolean;
  error: string | null;
}

function Start({ onStart, onOpen, onLibrary, leaving, opening, error }: StartProps) {
  const [concept, setConcept] = useState('');
  const [useWikipedia, setUseWikipedia] = useState(() => localStorage.getItem(USE_WIKIPEDIA) === 'true');
  /** Offered only when the server has a Zotero library set. */
  const [canUseZotero, setCanUseZotero] = useState(false);
  const [wantsZotero, setWantsZotero] = useState(() => localStorage.getItem(USE_ZOTERO) === 'true');
  const useZotero = canUseZotero && wantsZotero;
  const [latest, setLatest] = useState<LibraryPage | null>(null);
  const [latestError, setLatestError] = useState<string | null>(null);
  /** The model that writes now, to name it. Left unnamed without an answer. */
  const [writer, setWriter] = useState<ModelView | null>(null);
  const [choosingModel, setChoosingModel] = useState(false);
  const [showingCosts, setShowingCosts] = useState(false);
  const findWriter = () => getModels().then((m) => setWriter(m.models.find((x) => x.current) ?? null), () => setWriter(null));
  useEffect(() => {
    findJourneys({ take: LATEST }).then(setLatest, (e) => setLatestError(messageOf(e)));
    void findWriter();
    // Without an answer, the library is simply not offered.
    getSources().then((s) => setCanUseZotero(s.zotero), () => setCanUseZotero(false));
  }, []);
  const problem = error ?? latestError;

  return (
    <main className="start" data-leaving={leaving || undefined} inert={leaving}>
      <StillGround />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          onStart(concept, useWikipedia, useZotero);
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
          <input
            type="checkbox"
            checked={useWikipedia}
            onChange={(e) => {
              setUseWikipedia(e.target.checked);
              localStorage.setItem(USE_WIKIPEDIA, String(e.target.checked));
            }}
          />
          <span>
            <strong>Use Wikipedia</strong>: write from its articles, and cite them
          </span>
        </label>
        {canUseZotero && (
          <label className="use-wikipedia use-zotero">
            <input
              type="checkbox"
              checked={wantsZotero}
              onChange={(e) => {
                setWantsZotero(e.target.checked);
                localStorage.setItem(USE_ZOTERO, String(e.target.checked));
              }}
            />
            <span>
              <strong>Use my Zotero library</strong>: write from its papers and books, and cite them
            </span>
          </label>
        )}
        {problem && <p role="alert">{problem}</p>}
        {latest && latest.total > 0 ? (
          <section className="recent" aria-labelledby="recent">
            <div className="recent-head">
              <h2 id="recent">Pick up again</h2>
              <a href="/journeys" onClick={(e) => follow(e, onLibrary)}>
                {latest.total > latest.journeys.length ? `All ${latest.total} journeys` : 'All journeys'}
              </a>
            </div>
            <ul>
              {latest.journeys.map((j) => (
                <li key={j.id}>
                  <a href={addressOf(j.id)} onClick={(e) => follow(e, () => onOpen(j.id))}>
                    <strong>{j.name}</strong>
                    <span>
                      {conceptCount(j.explored)}, {ago(j.updatedAt)}
                    </span>
                  </a>
                </li>
              ))}
            </ul>
          </section>
        ) : (
          <>
            <p>Read about it, then follow what it touches. Your map grows as you go.</p>
            <div className="examples">
              {EXAMPLES.map((name, i) => (
                <button type="button" key={name} data-tone={i + 1} data-shape={i} onClick={() => onStart(name, useWikipedia, useZotero)}>
                  {name}
                </button>
              ))}
            </div>
          </>
        )}
        <small>
          Written by AI{writer && <> with <span className="writer">{writer.provider} · {writer.model}</span></>}. Check anything
          you plan to rely on.{' '}
          <button type="button" className="link" onClick={() => setChoosingModel(true)}>
            Change model
          </button>
        </small>
      </form>
      {/* Leaving, the map's own is already in its place. */}
      {!leaving && (
        <Masthead
          onHome={onLibrary}
          items={[
            { label: 'AI models', onSelect: () => setChoosingModel(true) },
            { label: 'Costs', onSelect: () => setShowingCosts(true) },
          ]}
        />
      )}
      {choosingModel && (
        <Models
          onClose={() => {
            setChoosingModel(false);
            void findWriter();
          }}
        />
      )}
      {showingCosts && <Costs onClose={() => setShowingCosts(false)} />}
    </main>
  );
}
