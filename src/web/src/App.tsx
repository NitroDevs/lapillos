import { useCallback, useEffect, useRef, useState } from "react";
import { addressOf, placeIn } from "./address";
import {
  ConceptError,
  fetchJourney,
  findJourneys,
  getModels,
  getSources,
  onSignInExpired,
  startJourney,
  type JourneyView,
  type LibraryPage,
  type ModelView,
  type SourceManifest,
} from "./ai";
import { Canvas } from "./Canvas";
import { choosePicture, pictureIn, type ChosenPicture } from "./picture";
import { StillGround } from "./Ground";
import { follow, Library } from "./Library";
import { Masthead } from "./Masthead";
import { Costs } from "./Costs";
import { Models } from "./Models";
import { addressOfLibrary, ago, conceptCount, libraryIn } from "./shelf";
import { prefersReducedMotion } from "./motion";
import { useIsAdmin } from "./SignIn";

/** How many journeys the start page offers to pick up again. The rest are in the Library. */
const LATEST = 4;
const EXAMPLES = [
  "Photosynthesis",
  "Roman concrete",
  "Jazz harmony",
  "Coral reefs",
  "Black holes",
];

const idInAddress = () => placeIn(location).journeyId;
const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

export function App() {
  const [journey, setJourney] = useState<JourneyView | null>(null);
  /** The Concept to open the journey at, instead of where the reader left off. */
  const [startAt, setStartAt] = useState<string | null>(null);
  /** What the Library shows, or null on the start page. */
  const [library, setLibrary] = useState(() => libraryIn(location));
  /** Where leaving a journey leads: the Library as it was. */
  const libraryAddress = useRef("/journeys");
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
    document.title = "Lapillos";
    if (!id) {
      setLibrary(libraryIn(location));
      return;
    }
    try {
      const found = await fetchJourney(id);
      if (idInAddress() !== id) return;
      // Once opened there, the journey's own address is enough: reloading picks up where the reader is by then.
      if (conceptId) history.replaceState(null, "", addressOf(id));
      show(found, conceptId);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setOpening(false);
    }
  }, [show]);

  useEffect(() => {
    void followAddress();
    window.addEventListener("popstate", followAddress);
    return () => window.removeEventListener("popstate", followAddress);
  }, [followAddress]);

  const go = (address: string) => {
    history.pushState(null, "", address);
    void followAddress();
  };

  const start = async (
    concept: string,
    sources: string[],
    picture?: ChosenPicture,
  ) => {
    if ((!concept.trim() && !picture) || opening) return;
    setError(null);
    setOpening(true);
    try {
      const started = await startJourney(
        concept.trim(),
        sources,
        picture?.upload,
      );
      history.pushState(null, "", addressOf(started.id));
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
            <strong>Your sign-in has run out.</strong> Nothing written so far is
            lost.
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
          onNew={() => go("/")}
          onDeleted={() => {
            // Replaced, so that Back does not return to a journey that is gone.
            history.replaceState(null, "", libraryAddress.current);
            void followAddress();
          }}
        />
      )}
      {(!journey || leaving) && library && (
        <Library
          view={library}
          onView={(view) => {
            history.replaceState(null, "", addressOfLibrary(view));
            setLibrary(view);
          }}
          onOpen={(id, conceptId) => go(addressOf(id, conceptId))}
          onNew={() => go("/")}
          onHome={() => go(libraryAddress.current)}
          leaving={leaving}
          error={error}
        />
      )}
      {(!journey || leaving) && !library && (
        <Start
          onStart={start}
          onOpen={(id) => go(addressOf(id))}
          onLibrary={() => go("/journeys")}
          leaving={leaving}
          opening={opening}
          error={error}
        />
      )}
    </>
  );
}

/** Where this browser keeps the reader's last choice of a Source, for the next journey. */
const sourceChoiceKey = (id: string) => `lapillos.useSource.${id}`;

/** How the start page offers a Source: what to call it, and what using it does. */
const OFFERS: Record<string, { label: string; does: string }> = {
  wikipedia: {
    label: "Use Wikipedia",
    does: "write from its articles, and cite them",
  },
  zotero: {
    label: "Use my Zotero library",
    does: "write from its papers and books, and cite them",
  },
  "kentico-docs": {
    label: "Use Kentico documentation",
    does: "write from its guides, and cite them",
  },
  git: {
    label: "Use code repositories",
    does: "write from their code and documentation, and cite them",
  },
};
const offerOf = (source: SourceManifest) =>
  OFFERS[source.id] ?? {
    label: `Use ${source.name}`,
    does: "write from it, and cite it",
  };

interface StartProps {
  onStart: (
    concept: string,
    sources: string[],
    picture?: ChosenPicture,
  ) => void;
  onOpen: (journeyId: string) => void;
  onLibrary: () => void;
  leaving: boolean;
  opening: boolean;
  error: string | null;
}

function Start({
  onStart,
  onOpen,
  onLibrary,
  leaving,
  opening,
  error,
}: StartProps) {
  const [concept, setConcept] = useState("");
  /** A Picture to start from, alone or with a question about it in place of a name. */
  const [picture, setPicture] = useState<ChosenPicture | null>(null);
  const [pictureProblem, setPictureProblem] = useState<string | null>(null);
  const pictureInput = useRef<HTMLInputElement>(null);
  const take = async (file: File | undefined) => {
    if (!file) return;
    setPictureProblem(null);
    try {
      const chosen = await choosePicture(file);
      setPicture((was) => {
        if (was) URL.revokeObjectURL(was.preview);
        return chosen;
      });
    } catch (e) {
      setPictureProblem(messageOf(e));
    }
  };
  const dropPicture = () => {
    setPicture((was) => {
      if (was) URL.revokeObjectURL(was.preview);
      return null;
    });
    if (pictureInput.current) pictureInput.current.value = "";
  };
  // Lets go of the preview when the page does.
  const shown = useRef(picture);
  shown.current = picture;
  useEffect(
    () => () => {
      if (shown.current) URL.revokeObjectURL(shown.current.preview);
    },
    [],
  );
  /** The Sources the server can read: only those are offered. */
  const [offered, setOffered] = useState<SourceManifest[]>([]);
  const [wanted, setWanted] = useState<Partial<Record<string, boolean>>>({});
  /** The ticked Sources, in the server's order. */
  const chosen = offered.filter((s) => wanted[s.id]).map((s) => s.id);
  const [latest, setLatest] = useState<LibraryPage | null>(null);
  const [latestError, setLatestError] = useState<string | null>(null);
  /** The model that writes now, to name it. Left unnamed without an answer. */
  const [writer, setWriter] = useState<ModelView | null>(null);
  const [choosingModel, setChoosingModel] = useState(false);
  const [showingCosts, setShowingCosts] = useState(false);
  const isAdmin = useIsAdmin();
  const findWriter = () =>
    getModels().then(
      (m) => setWriter(m.models.find((x) => x.current) ?? null),
      () => setWriter(null),
    );
  useEffect(() => {
    findJourneys({ take: LATEST }).then(setLatest, (e) =>
      setLatestError(messageOf(e)),
    );
    void findWriter();
    // Without an answer, no Source is offered, and the journey is written from the model alone.
    getSources().then(
      (s) => {
        setOffered(s.sources);
        setWanted(
          Object.fromEntries(
            s.sources.map((x) => [
              x.id,
              localStorage.getItem(sourceChoiceKey(x.id)) === "true",
            ]),
          ),
        );
      },
      () => setOffered([]),
    );
  }, []);
  const problem = pictureProblem ?? error ?? latestError;

  return (
    <main className="start" data-leaving={leaving || undefined} inert={leaving}>
      <StillGround />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          onStart(concept, chosen, picture ?? undefined);
        }}
        onDragOver={(e) => {
          if (
            [...e.dataTransfer.items].some((i) => i.type.startsWith("image/"))
          )
            e.preventDefault();
        }}
        onDrop={(e) => {
          const file = pictureIn(e.dataTransfer.files);
          if (!file) return;
          e.preventDefault();
          void take(file);
        }}
      >
        <h1>
          <label htmlFor="concept">What are you curious about?</label>
        </h1>
        <div className="seed" data-picture={picture ? true : undefined}>
          {picture && (
            <span className="picture">
              <img
                src={picture.preview}
                alt={`Your picture, ${picture.name}`}
              />
              <button
                type="button"
                className="drop-picture"
                onClick={dropPicture}
                aria-label="Remove the picture"
              >
                ×
              </button>
            </span>
          )}
          <input
            id="concept"
            value={concept}
            onChange={(e) => setConcept(e.target.value)}
            onPaste={(e) => {
              const file = pictureIn(e.clipboardData.files);
              if (!file) return;
              e.preventDefault();
              void take(file);
            }}
            placeholder={
              picture ? "Ask about it, or just Explore" : "Name a concept"
            }
            maxLength={picture ? 200 : 60}
            autoComplete="off"
            autoFocus
          />
          <input
            ref={pictureInput}
            type="file"
            accept="image/*"
            hidden
            onChange={(e) => void take(e.target.files?.[0])}
          />
          <button
            type="button"
            className="add-picture"
            onClick={() => pictureInput.current?.click()}
            aria-label={
              picture ? "Choose another picture" : "Start from a picture"
            }
            title="Start from a picture: choose one, paste it or drop it here"
          >
            <PictureIcon />
          </button>
          <button disabled={(!concept.trim() && !picture) || opening}>
            {opening && picture ? "Looking…" : "Explore"}
          </button>
        </div>
        {offered.length > 0 && (
          <div className="use-sources">
            {offered.map((source) => {
              const { label, does } = offerOf(source);
              return (
                <label className="use-source" key={source.id}>
                  <input
                    type="checkbox"
                    checked={wanted[source.id] ?? false}
                    onChange={(e) => {
                      const checked = e.target.checked;
                      setWanted((w) => ({ ...w, [source.id]: checked }));
                      localStorage.setItem(
                        sourceChoiceKey(source.id),
                        String(checked),
                      );
                    }}
                  />
                  <span>
                    <strong>{label}</strong>: {does}
                  </span>
                </label>
              );
            })}
          </div>
        )}
        {problem && <p role="alert">{problem}</p>}
        {latest && latest.total > 0 ? (
          <section className="recent" aria-labelledby="recent">
            <div className="recent-head">
              <h2 id="recent">Pick up again</h2>
              <a href="/journeys" onClick={(e) => follow(e, onLibrary)}>
                {latest.total > latest.journeys.length
                  ? `All ${latest.total} journeys`
                  : "All journeys"}
              </a>
            </div>
            <ul>
              {latest.journeys.map((j) => (
                <li key={j.id}>
                  <a
                    href={addressOf(j.id)}
                    onClick={(e) => follow(e, () => onOpen(j.id))}
                  >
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
            <p>
              Read about it, then follow what it touches. Your map grows as you
              go.
            </p>
            <div className="examples">
              {EXAMPLES.map((name, i) => (
                <button
                  type="button"
                  key={name}
                  data-tone={i + 1}
                  data-shape={i}
                  onClick={() => onStart(name, chosen)}
                >
                  {name}
                </button>
              ))}
            </div>
          </>
        )}
        <small>
          Written by AI
          {writer && (
            <>
              {" "}
              with{" "}
              <span className="writer">
                {writer.provider} · {writer.model}
              </span>
            </>
          )}
          . Check anything you plan to rely on.{" "}
          {isAdmin && (
            <button
              type="button"
              className="link"
              onClick={() => setChoosingModel(true)}
            >
              Change model
            </button>
          )}
        </small>
      </form>
      {/* Leaving, the map's own is already in its place. */}
      {!leaving && (
        <Masthead
          onHome={onLibrary}
          items={[
            {
              label: "AI models",
              onSelect: () => setChoosingModel(true),
              adminOnly: true,
            },
            {
              label: "Costs",
              onSelect: () => setShowingCosts(true),
              adminOnly: true,
            },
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

function PictureIcon() {
  return (
    <svg viewBox="0 0 24 24" width="24" height="24" aria-hidden="true">
      <rect
        x="3"
        y="5"
        width="18"
        height="14"
        rx="3"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.8"
      />
      <circle cx="9" cy="10" r="1.8" fill="currentColor" />
      <path
        d="M4.5 17.5 10 12.5l3.5 3 2.5-2 3.5 3.5"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.8"
        strokeLinejoin="round"
      />
    </svg>
  );
}
