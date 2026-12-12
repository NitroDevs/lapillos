import { useState } from 'react';
import { Canvas } from './Canvas';
import { StillGround } from './Ground';
import { prefersReducedMotion } from './motion';

const EXAMPLES = ['Photosynthesis', 'Great Oxidation Event', 'Autumn leaf colour', 'Mitochondria', 'Carbon cycle'];

export function App() {
  const [journey, setJourney] = useState<{ startingConcept: string; key: number } | null>(null);
  const [leaving, setLeaving] = useState(false);

  const start = (concept: string) => {
    if (!concept.trim()) return;
    setJourney({ startingConcept: concept, key: Date.now() });
    setLeaving(true);
    setTimeout(() => setLeaving(false), prefersReducedMotion() ? 0 : 500);
  };

  return (
    <>
      {journey && <Canvas key={journey.key} startingConcept={journey.startingConcept} onLeave={() => setJourney(null)} />}
      {(!journey || leaving) && <Start onStart={start} leaving={leaving} />}
    </>
  );
}

function Start({ onStart, leaving }: { onStart: (concept: string) => void; leaving: boolean }) {
  const [concept, setConcept] = useState('');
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
          <button disabled={!concept.trim()}>Explore</button>
        </div>
        <p>Read about it, then follow what it touches. Your map grows as you go.</p>
        <div className="examples">
          {EXAMPLES.map((name, i) => (
            <button type="button" key={name} data-tone={i + 1} data-shape={i} onClick={() => onStart(name)}>
              {name}
            </button>
          ))}
        </div>
        <small>Prototype. These and the topics around them have written content. Anything else gets placeholder text.</small>
      </form>
    </main>
  );
}
