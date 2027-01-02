import { Fragment, useCallback, useEffect, useRef, useState } from "react";
import {
  addressOf,
  follow,
  goTo,
  isHeld,
  overviewIn,
  pageIn,
  placeIn,
  staysHere,
} from "./address";
import { AppPage } from "./AppPage";
import {
  fetchUnfinishedPlans,
  ConceptError,
  fetchJourney,
  findJourneys,
  getModels,
  getSources,
  onSignInExpired,
  saveDefaultSources,
  startJourney,
  type ItemAnchor,
  type JourneyView,
  type LibraryPage,
  type ModelView,
  type SourceManifest,
} from "./ai";
import { Canvas } from "./Canvas";
import { wordsFor } from "./citations";
import { JourneyOverviewPage } from "./Overview";
import {
  choosePicture,
  keepPicture,
  pictureIn,
  type ChosenPicture,
} from "./picture";
import { StillGround } from "./Ground";
import { GoalField } from "./JourneyGoal";
import { PlanJourney } from "./PlanJourney";
import { WriteJourney } from "./WriteJourney";
import { TryExample } from "./TryExample";
import { Library } from "./Library";
import { Masthead } from "./Masthead";
import { addressOfLibrary, ago, conceptCount, libraryIn } from "./shelf";
import { prefersReducedMotion } from "./motion";
import { useIsAdmin } from "./SignIn";
import { PlexStatus, StartFromItem } from "./SourceItems";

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
  /** The journey to open with its press of Find dates, which the reader left. */
  const datesOf = useRef<string | null>(null);
  const [goesOnWithDates, setGoesOnWithDates] = useState(false);
  /** What the Library shows, or null on the start page. */
  const [library, setLibrary] = useState(() => libraryIn(location));
  /** The page of the app's own that shows, or null. */
  const [page, setPage] = useState(() => pageIn(location));
  /** The journey whose overview shows, or null. */
  const [overviewOf, setOverviewOf] = useState(() => overviewIn(location));
  const onPage = page !== null || overviewOf !== null;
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
    setGoesOnWithDates(datesOf.current === next.id);
    datesOf.current = null;
    document.title = `${next.concepts.find((c) => c.id === next.rootId)!.name} · Lapillos`;
    setJourney(next);
    // One may have been opened while the journey was starting.
    setPage(null);
    setOverviewOf(null);
    setLeaving(true);
    setTimeout(() => setLeaving(false), prefersReducedMotion() ? 0 : 500);
  }, []);

  /** Shows whatever the address says: a journey, one of the app's pages, the Library or the start page. */
  const followAddress = useCallback(async () => {
    const { journeyId: id, conceptId } = placeIn(location);
    setError(null);
    setJourney(null);
    setOpening(id !== null);
    const next = pageIn(location);
    setPage(next);
    const about = overviewIn(location);
    setOverviewOf(about);
    // A page says its own.
    if (next || about) return;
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
    const onPop = () => {
      if (!staysHere()) void followAddress();
    };
    window.addEventListener("popstate", onPop);
    return () => window.removeEventListener("popstate", onPop);
  }, [followAddress]);

  const go = (address: string) => {
    // An import may finish while a backup is being put back.
    if (isHeld()) return;
    history.pushState(null, "", address);
    void followAddress();
  };

  const start = async (
    concept: string,
    sources: string[],
    picture?: ChosenPicture,
    goal?: string,
    anchor?: ItemAnchor,
  ) => {
    if ((!concept.trim() && !picture && !anchor) || opening) return;
    setError(null);
    setOpening(true);
    try {
      const started = await startJourney(
        concept.trim(),
        sources,
        picture?.upload,
        goal,
        anchor,
      );
      await keepPicture(started, picture);
      // A backup being put back replaces it, and that page has to stay.
      if (isHeld()) return;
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
          goesOnWithDates={goesOnWithDates}
          onLeave={() => go(libraryAddress.current)}
          onDeleted={() => {
            // Replaced, so that Back does not return to a journey that is gone.
            history.replaceState(null, "", libraryAddress.current);
            void followAddress();
          }}
          onOpenJourney={(id, conceptId) => go(addressOf(id, conceptId))}
        />
      )}
      {page && (
        <AppPage
          key={page}
          page={page}
          onHome={() => go(libraryAddress.current)}
        />
      )}
      {overviewOf && (
        <JourneyOverviewPage
          key={overviewOf}
          journeyId={overviewOf}
          onHome={() => go(libraryAddress.current)}
        />
      )}
      {(!journey || leaving) && !onPage && library && (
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
      {(!journey || leaving) && !onPage && !library && (
        <Start
          onStart={start}
          onOpen={(id) => go(addressOf(id))}
          onFindDates={(id) => {
            datesOf.current = id;
            go(addressOf(id));
          }}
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
  websites: {
    label: "Use trusted websites",
    does: "write from pages on websites this server trusts, and cite them",
  },
  mcp: {
    label: "Use trusted MCP servers",
    does: "write from documents on MCP servers this server trusts, and cite them",
  },
  plex: {
    label: "Use my Plex library",
    does: "write from its films, shows and music, and cite them",
  },
  "films-tv": {
    label: "Use films and TV data",
    does: "cite facts about films, shows, people, genres and studios",
  },
};
/** A word under a Source's tick-box, where readers may wonder what it reads. */
const NOTES: Record<string, string> = {
  plex: "Titles and summaries only, never what you watched.",
  "films-tv": "Facts, not plots: tick Wikipedia too for a film's story.",
};
/** How many of what a Source includes are named before "and n more". */
const NAMED = 2;
/** Sources that make the text start later, as they wait for a web search and then the pages. */
const SLOWER = new Set(["websites"]);

const sameList = (a: string[], b: string[]) =>
  a.length === b.length && a.every((x, i) => x === b[i]);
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
    goal?: string,
    anchor?: ItemAnchor,
  ) => void;
  onOpen: (journeyId: string) => void;
  /** Opens a journey to go on with its press of Find dates. */
  onFindDates: (journeyId: string) => void;
  onLibrary: () => void;
  leaving: boolean;
  opening: boolean;
  error: string | null;
}

function Start({
  onStart,
  onOpen,
  onFindDates,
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
  /** The reader's default Sources, as the server keeps them, or null before they ever chose. */
  const [defaults, setDefaults] = useState<string[] | null>(null);
  const [savingDefaults, setSavingDefaults] = useState(false);
  const [defaultsError, setDefaultsError] = useState<string | null>(null);
  const areDefaults = defaults !== null && sameList(chosen, defaults);
  /** Shown once the ticks are saved, until they change again. */
  const [justSaved, setJustSaved] = useState(false);
  const saveDefaults = async () => {
    setSavingDefaults(true);
    setDefaultsError(null);
    try {
      setDefaults(await saveDefaultSources(chosen));
      setJustSaved(true);
    } catch (e) {
      setDefaultsError(messageOf(e));
    } finally {
      setSavingDefaults(false);
    }
  };
  /** The journey's goal, optional for exploration. Left empty, it explores organically. */
  const [goal, setGoal] = useState("");
  const [latest, setLatest] = useState<LibraryPage | null>(null);
  const [latestError, setLatestError] = useState<string | null>(null);
  /** The model that writes now, to name it. Left unnamed without an answer. */
  const [writer, setWriter] = useState<ModelView | null>(null);

  /** The explorable Source whose items are open, to start from one. */
  const [browsing, setBrowsing] = useState<SourceManifest | null>(null);
  const isAdmin = useIsAdmin();
  useEffect(() => {
    findJourneys({ take: LATEST }).then(setLatest, (e) =>
      setLatestError(messageOf(e)),
    );
    getModels().then(
      (m) => setWriter(m.models.find((x) => x.current) ?? null),
      () => setWriter(null),
    );
    // Without an answer, no Source is offered, and the journey is written from the model alone.
    getSources().then(
      (s) => {
        setOffered(s.sources);
        setDefaults(s.defaults ?? null);
        // The reader's defaults, once they have chosen them. Until then, what this browser last ticked.
        setWanted(
          Object.fromEntries(
            s.sources.map((x) => [
              x.id,
              s.defaults
                ? s.defaults.includes(x.id)
                : localStorage.getItem(sourceChoiceKey(x.id)) === "true",
            ]),
          ),
        );
      },
      () => setOffered([]),
    );
  }, []);
  const problem = pictureProblem ?? error ?? defaultsError ?? latestError;
  const goalGiven = goal.trim() || undefined;
  const [previewing, setPreviewing] = useState(false);
  const [planning, setPlanning] = useState(false);
  const [plans, setPlans] = useState<
    Awaited<ReturnType<typeof fetchUnfinishedPlans>>
  >([]);
  const [writing, setWriting] = useState<string | null>(null);
  // Asked again once writing closes, as the plan may be finished or dropped.
  useEffect(() => {
    if (writing) return;
    let left = false;
    fetchUnfinishedPlans().then(
      (found) => !left && setPlans(found),
      () => {},
    );
    return () => {
      left = true;
    };
  }, [writing]);

  return (
    <main className="start" data-leaving={leaving || undefined} inert={leaving}>
      <StillGround />
      {/* First, as it is at the top. Leaving, the map's own is already in its place. */}
      {!leaving && <Masthead onHome={onLibrary} />}
      <div className="creation">
        <form
          inert={previewing}
          onSubmit={(e) => {
            e.preventDefault();
            if (planning) return;
            onStart(concept, chosen, picture ?? undefined, goalGiven);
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
          <div
            className="creation-modes"
            role="group"
            aria-label="How to explore"
          >
            <button
              type="button"
              disabled={opening}
              aria-pressed={!planning}
              onClick={() => setPlanning(false)}
            >
              Explore as I go
              <span>Start with one Concept and choose what to follow.</span>
            </button>
            <button
              type="button"
              disabled={opening}
              aria-pressed={planning}
              onClick={() => setPlanning(true)}
            >
              Plan a journey
              <span>Review a map, then let AI write each Concept.</span>
            </button>
          </div>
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
                picture
                  ? planning
                    ? "Add a hint (optional)"
                    : "Ask about it, or just Explore"
                  : "Name a concept"
              }
              maxLength={picture ? 200 : 60}
              autoComplete="off"
              autoFocus={!window.matchMedia("(pointer: coarse)").matches}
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
              data-tip="Start from a picture: choose one, paste it or drop it here"
            >
              <PictureIcon />
            </button>
            {!planning && (
              <button disabled={(!concept.trim() && !picture) || opening}>
                {opening && picture ? "Looking…" : "Explore"}
              </button>
            )}
          </div>
          {picture && (
            <label className="keep-picture">
              <input
                type="checkbox"
                checked={picture.keep}
                disabled={opening}
                onChange={(e) =>
                  setPicture({ ...picture, keep: e.currentTarget.checked })
                }
              />
              <span>
                Keep this picture with the journey
                <small>
                  Save a resized copy as an Asset on the starting Concept.
                </small>
              </span>
            </label>
          )}
          <div className="start-goal">
            <GoalField value={goal} onChange={setGoal} />
            <small>
              {planning
                ? picture
                  ? "The model uses your picture to plan topics. Review identifications before writing."
                  : "Your goal guides the choice of topics and how they connect."
                : "Optional. Leave blank to follow your curiosity."}
            </small>
          </div>
          {plans.map((p) => (
            <Fragment key={p.id}>
              {/* A plan with more to do goes on by itself, apart from the press. */}
              {!(p.findDates && p.onlyDates) && (
                <button
                  type="button"
                  className="button small give-goal"
                  onClick={() => setWriting(p.id)}
                >
                  Resume planned journey: {p.name} (
                  {p.onlyDates ? "finding dates" : `${p.written} of ${p.total}`}
                  )
                </button>
              )}
              {p.findDates && (
                <button
                  type="button"
                  className="button small give-goal"
                  onClick={() => onFindDates(p.id)}
                >
                  Go on finding dates: {p.name}
                </button>
              )}
            </Fragment>
          ))}
          {offered.length > 0 && (
            <details className="source-picker">
              <summary>
                Sources for writing{" "}
                <span>
                  {chosen.length
                    ? offered
                        .filter((s) => wanted[s.id])
                        .map((s) => s.name)
                        .join(", ")
                    : "Model alone"}
                </span>
              </summary>
              <div className="use-sources">
                <span>
                  {planning
                    ? "The preview uses the model alone. These choices apply when writing the journey."
                    : "Choose what the model can consult as you explore."}
                </span>
                {offered.map((source) => {
                  const { label, does } = offerOf(source);
                  return (
                    <div className="use-source" key={source.id}>
                      <label>
                        <input
                          type="checkbox"
                          checked={wanted[source.id] ?? false}
                          onChange={(e) => {
                            const checked = e.target.checked;
                            setWanted((w) => ({ ...w, [source.id]: checked }));
                            setJustSaved(false);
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
                      {source.includes && source.includes.length > 0 && (
                        <Includes names={source.includes} />
                      )}
                      {SLOWER.has(source.id) && (
                        <small className="source-note">
                          Text starts a few seconds later.
                        </small>
                      )}
                      {NOTES[source.id] && (
                        <small className="source-note">
                          {NOTES[source.id]}
                        </small>
                      )}
                      {!planning &&
                        source.roles?.some(
                          (role) =>
                            role === "Explorable" || role === "Searchable",
                        ) && (
                          <button
                            type="button"
                            className="button inline start-from-open"
                            onClick={() => setBrowsing(source)}
                          >
                            Start from something in{" "}
                            {wordsFor(source.id).yours ??
                              wordsFor(source.id).name}
                          </button>
                        )}
                      {source.id === "plex" && isAdmin && <PlexStatus />}
                    </div>
                  );
                })}
                {justSaved && areDefaults ? (
                  <p className="defaults-saved" role="status">
                    Saved as your defaults
                  </p>
                ) : (
                  !areDefaults &&
                  (defaults !== null || chosen.length > 0) && (
                    <button
                      type="button"
                      className="button small make-defaults"
                      disabled={savingDefaults}
                      onClick={() => void saveDefaults()}
                    >
                      {savingDefaults ? "Saving…" : "Make these my defaults"}
                    </button>
                  )
                )}
              </div>
            </details>
          )}
          {problem && <p role="alert">{problem}</p>}
          {!planning && (
            <>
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
                    Read about it, then follow what it touches. Your map grows
                    as you go.
                  </p>
                  <div className="examples">
                    {EXAMPLES.map((name, i) => (
                      <button
                        type="button"
                        key={name}
                        data-tone={i + 1}
                        data-shape={i}
                        onClick={() =>
                          onStart(name, chosen, undefined, goalGiven)
                        }
                      >
                        {name}
                      </button>
                    ))}
                  </div>
                </>
              )}
              <TryExample onOpen={onOpen} />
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
              <a
                className="link"
                href="/models"
                onClick={(e) => follow(e, () => goTo("/models"))}
              >
                Change model
              </a>
            )}
          </small>
        </form>
        {planning && (
          <PlanJourney
            picture={picture}
            concept={concept.trim()}
            goal={goalGiven ?? ""}
            busy={previewing}
            setBusy={setPreviewing}
            sources={offered.filter((s) => wanted[s.id])}
            onCreated={(id) => {
              setPlanning(false);
              setWriting(id);
            }}
          />
        )}
      </div>
      {writing && (
        <WriteJourney
          key={writing}
          id={writing}
          onOpen={onOpen}
          onClose={() => setWriting(null)}
        />
      )}
      {browsing && !leaving && (
        <StartFromItem
          sourceId={browsing.id}
          searchable={!!browsing.roles?.includes("Searchable")}
          opening={opening}
          startError={error}
          onClose={() => setBrowsing(null)}
          onExplore={(item) => {
            onStart("", chosen, undefined, goalGiven, {
              sourceId: browsing.id,
              itemKey: item.key,
            });
          }}
        />
      )}
    </main>
  );
}

/** What a Source holds on this server, such as the sites it searches: a few by name, and the rest on demand. */
function Includes({ names }: { names: string[] }) {
  const [all, setAll] = useState(false);
  const rest = names.length - NAMED;
  return (
    <small className="source-includes">
      {all || rest <= 0 ? (
        names.join(", ")
      ) : (
        <>
          {names.slice(0, NAMED).join(", ")} and{" "}
          <button
            type="button"
            className="button inline"
            onClick={() => setAll(true)}
            aria-label={`Show all ${names.length}`}
          >
            {rest} more
          </button>
        </>
      )}
    </small>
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
