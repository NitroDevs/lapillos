import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  fetchTopicJourneySetup,
  getSources,
  startTopicJourney,
  type JourneyLinkView,
  type SourceManifest,
  type TopicJourneySetup,
} from "./ai";
import { GoalField } from "./JourneyGoal";

interface Props {
  journeyId: string;
  conceptId: string;
  /** The journeys already started from this topic that the reader may read. */
  started: JourneyLinkView[];
  onStarted: (link: JourneyLinkView) => void;
  onOpenJourney: (journeyId: string, conceptId: string) => void;
  onClose: () => void;
}

const messageOf = (e: unknown) =>
  e instanceof ConceptError ? e.message : "Something went wrong.";

/**
 * Starts a journey of the reader's own from a topic, to go on a tangent or to read it with another goal. It is set up
 * as a new journey is on the start page, beginning with the topic's name and the first journey's Sources.
 */
export function TopicJourney({
  journeyId,
  conceptId,
  started,
  onStarted,
  onOpenJourney,
  onClose,
}: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [setup, setSetup] = useState<TopicJourneySetup | null>(null);
  /** The Sources the reader may use on this server, to offer: the first journey's are ticked. */
  const [offered, setOffered] = useState<SourceManifest[]>([]);
  const [wanted, setWanted] = useState<ReadonlySet<string>>(new Set());
  const [name, setName] = useState("");
  const [goal, setGoal] = useState("");
  const [knows, setKnows] = useState(false);
  const [starting, setStarting] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  /** The journey just started, to open. */
  const [made, setMade] = useState<JourneyLinkView | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  useEffect(() => {
    let gone = false;
    Promise.all([
      fetchTopicJourneySetup(journeyId, conceptId),
      getSources().catch(() => null),
    ]).then(
      ([s, all]) => {
        if (gone) return;
        setSetup(s);
        setName(s.name);
        setWanted(new Set(s.sources));
        // The first journey's Sources first, in its order, then the others the reader may use.
        const byId = new Map(all?.sources.map((x) => [x.id, x]) ?? []);
        const first = s.sources.map((id) => byId.get(id) ?? { id, name: id });
        const rest = (all?.sources ?? []).filter(
          (x) => !s.sources.includes(x.id),
        );
        setOffered([...first, ...rest]);
      },
      (e) => !gone && setProblem(messageOf(e)),
    );
    return () => {
      gone = true;
    };
  }, [journeyId, conceptId]);

  const chosen = offered.filter((s) => wanted.has(s.id)).map((s) => s.id);
  const item =
    setup?.item && wanted.has(setup.item.sourceId) ? setup.item : null;

  const start = async () => {
    setStarting(true);
    setProblem(null);
    try {
      const { link } = await startTopicJourney(journeyId, conceptId, {
        name: name.trim(),
        sources: chosen,
        goal,
        knowsWhereItCameFrom: knows,
      });
      onStarted(link);
      setMade(link);
    } catch (e) {
      setProblem(messageOf(e));
    } finally {
      setStarting(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      className="confirm topic-journey"
      aria-labelledby="topic-journey-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!starting) onClose();
      }}
    >
      {made ? (
        <section role="status">
          <h2 id="topic-journey-title">Started a journey: {made.name}</h2>
          <p className="goal-note">
            It’s yours, and private until you share it. Its first topic is being
            written now.
          </p>
          <div>
            <button
              className="button primary"
              onClick={() => onOpenJourney(made.journey, made.journeyConcept)}
            >
              Open it
            </button>
            <button type="button" className="button" onClick={onClose}>
              Stay here
            </button>
          </div>
        </section>
      ) : (
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (name.trim()) void start();
          }}
        >
          <h2 id="topic-journey-title">Start a journey from here</h2>
          <p className="goal-note">
            A journey of your own, for a tangent or another goal. This journey
            stays as it is.
          </p>
          {started.length > 0 && (
            <p className="topic-journey-before">
              You started{" "}
              {started.length === 1
                ? "1 journey"
                : `${started.length} journeys`}{" "}
              from this topic:{" "}
              {started.map((l, i) => (
                <span key={l.journey}>
                  {i > 0 && ", "}
                  <button
                    type="button"
                    className="link"
                    onClick={() => onOpenJourney(l.journey, l.journeyConcept)}
                  >
                    {l.name}
                  </button>
                </span>
              ))}
            </p>
          )}
          <label className="topic-journey-name">
            <span>Starts with</span>
            <input
              value={name}
              onChange={(e) => setName(e.target.value)}
              maxLength={200}
              autoComplete="off"
              disabled={!setup}
              required
            />
          </label>
          <GoalField
            id="topic-journey-goal"
            value={goal}
            onChange={setGoal}
            autoFocus
          />
          <small className="goal-note">
            Left empty, the journey explores wherever its topics lead.
          </small>
          {offered.length > 0 && (
            <fieldset className="topic-journey-sources">
              <legend>Write it from</legend>
              {offered.map((s) => (
                <label key={s.id}>
                  <input
                    type="checkbox"
                    checked={wanted.has(s.id)}
                    onChange={(e) => {
                      const on = e.target.checked;
                      setWanted((w) => {
                        const next = new Set(w);
                        if (on) next.add(s.id);
                        else next.delete(s.id);
                        return next;
                      });
                    }}
                  />
                  <span>{s.name}</span>
                </label>
              ))}
              {item && (
                <small>Starts from {item.name}, as this topic does.</small>
              )}
            </fieldset>
          )}
          <label className="topic-journey-knows">
            <input
              type="checkbox"
              checked={knows}
              onChange={(e) => setKnows(e.target.checked)}
            />
            <span>
              Knows where it came from
              <small>
                Its first topic is written knowing this one, and how they
                connect. Without it, the journey starts fresh.
              </small>
            </span>
          </label>
          {problem && <p role="alert">{problem}</p>}
          <div>
            <button
              className="button primary"
              disabled={!setup || starting || !name.trim()}
            >
              {starting ? "Starting…" : "Start the journey"}
            </button>
            <button
              type="button"
              className="button"
              onClick={onClose}
              disabled={starting}
            >
              Cancel
            </button>
          </div>
        </form>
      )}
    </dialog>
  );
}
