import { useCallback, useEffect, useState } from 'react';
import { ConceptError, fetchJourney, recentJourneys, startJourney, type JourneyView, type RecentJourney } from './ai';
import { Canvas } from './Canvas';
import { StillGround } from './Ground';
import { prefersReducedMotion } from './motion';

const EXAMPLES = ['Photosynthesis', 'Roman concrete', 'Jazz harmony', 'Coral reefs', 'Black holes'];

const addressOf = (id: string) => `/journeys/${id}`;
const idInAddress = () => /^\/journeys\/([\w-]+)$/.exec(location.pathname)?.[1] ?? null;
const messageOf = (error: unknown) => (error instanceof ConceptError ? error.message : 'Something went wrong.');

export function App() {
  const [journey, setJourney] = useState<JourneyView | null>(null);
  const [opening, setOpening] = useState(idInAddress() !== null);
  const [leaving, setLeaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const show = useCallback((next: JourneyView) => {
    document.title = `${next.concepts.find((c) => c.id === next.rootId)!.name} · Lapillos`;
    setJourney(next);
    setLeaving(true);
    setTimeout(() => setLeaving(false), prefersReducedMotion() ? 0 : 500);
  }, []);

  /** Shows whatever the address says: a journey, or the start page. */
  const followAddress = useCallback(async () => {
    const id = idInAddress();
    setError(null);
    setJourney(null);
    setOpening(id !== null);
    document.title = 'Lapillos';
    if (!id) return;
    try {
      const found = await fetchJourney(id);
      if (idInAddress() === id) show(found);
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

  const start = async (concept: string) => {
    if (!concept.trim() || opening) return;
    setError(null);
    setOpening(true);
    try {
      const started = await startJourney(concept);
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
          onLeave={() => go('/')}
          onDeleted={() => {
            // Replaced, so that Back does not return to a journey that is gone.
            history.replaceState(null, '', '/');
            void followAddress();
          }}
        />
      )}
      {(!journey || leaving) && (
        <Start onStart={start} onOpen={(id) => go(addressOf(id))} leaving={leaving} opening={opening} error={error} />
      )}
    </>
  );
}

interface StartProps {
  onStart: (concept: string) => void;
  onOpen: (id: string) => void;
  leaving: boolean;
  opening: boolean;
  error: string | null;
}

function Start({ onStart, onOpen, leaving, opening, error }: StartProps) {
  const [concept, setConcept] = useState('');
  const [recent, setRecent] = useState<RecentJourney[]>([]);
  const [recentError, setRecentError] = useState<string | null>(null);
  useEffect(() => {
    recentJourneys().then(setRecent, (e) => setRecentError(messageOf(e)));
  }, []);
  const problem = error ?? recentError;

  return (
    <main className="start" data-leaving={leaving || undefined} inert={leaving}>
      <StillGround />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          onStart(concept);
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
        {problem && <p role="alert">{problem}</p>}
        {recent.length > 0 ? (
          <section className="recent" aria-labelledby="recent">
            <h2 id="recent">Your journeys</h2>
            <ul>
              {recent.map((j) => (
                <li key={j.id}>
                  <a
                    href={addressOf(j.id)}
                    onClick={(e) => {
                      if (e.ctrlKey || e.metaKey || e.shiftKey) return; // Opens in a new tab or window.
                      e.preventDefault();
                      onOpen(j.id);
                    }}
                  >
                    <strong>{j.name}</strong>
                    <span>
                      {j.explored} {j.explored === 1 ? 'concept' : 'concepts'}, {ago(j.updatedAt)}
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
                <button type="button" key={name} data-tone={i + 1} data-shape={i} onClick={() => onStart(name)}>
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

const relative = new Intl.RelativeTimeFormat('en', { numeric: 'auto' });

function ago(date: string) {
  const minutes = (Date.now() - Date.parse(date)) / 60_000;
  if (minutes < 1) return 'just now';
  if (minutes < 60) return relative.format(-Math.floor(minutes), 'minute');
  if (minutes < 60 * 24) return relative.format(-Math.floor(minutes / 60), 'hour');
  if (minutes < 60 * 24 * 30) return relative.format(-Math.floor(minutes / 60 / 24), 'day');
  return new Date(date).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' });
}
