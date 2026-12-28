import { keepPicture, type ChosenPicture } from "./picture";
import { useEffect, useRef, useState, type FormEvent } from "react";
import {
  ConceptError,
  planJourney,
  createPlannedJourney,
  type JourneyPlan,
  type SourceManifest,
} from "./ai";
import { rememberRun, type JourneyRun } from "./WriteJourney";
import { money } from "./spending";

const limits = [
  ["maxConcepts", "Concepts", 30, 2, 200],
  ["maxDepth", "Depth", 3, 1, 199],
  ["maxWidth", "Children", 6, 1, 199],
  ["maxCrossLinks", "Cross-links", 15, 0, 200],
] as const;

function PlanLimit({ limit }: { limit: (typeof limits)[number] }) {
  const [name, label, initial, min, max] = limit;
  const [value, setValue] = useState<number>(initial);
  return (
    <label>
      <span className="plan-limit">
        {label}
        <strong aria-hidden="true">{value}</strong>
      </span>
      <input
        type="range"
        name={name}
        value={value}
        min={min}
        max={max}
        onChange={(e) => setValue(e.currentTarget.valueAsNumber)}
      />
    </label>
  );
}

export function PlanJourney({
  picture,
  concept,
  goal,
  sources,
  onCreated,
  busy,
  setBusy,
}: {
  picture: ChosenPicture | null;
  concept: string;
  goal: string;
  sources: SourceManifest[];
  onCreated: (run: JourneyRun) => void;
  busy: boolean;
  setBusy: (value: boolean) => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const pending = useRef<AbortController | null>(null);

  const [saving, setSaving] = useState(false);
  const [detailed, setDetailed] = useState(false);
  const [threshold, setThreshold] = useState("");
  const [saveError, setSaveError] = useState("");
  const [error, setError] = useState("");
  const [plan, setPlan] = useState<JourneyPlan | null>(null);
  const [original, setOriginal] = useState<string>();
  const [settings, setSettings] = useState("");
  const key = JSON.stringify([concept, goal, picture?.preview, settings]);
  const current = plan && key === original;
  useEffect(() => () => pending.current?.abort(), []);
  useEffect(() => {
    if (plan) dialog.current?.showModal();
  }, [plan]);

  async function preview(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending.current) return;
    const data = new FormData(event.currentTarget);
    const approach = data.get("approach");
    const grouping = data.get("grouping");
    if (typeof approach !== "string" || typeof grouping !== "string") return;
    const request = new AbortController();
    pending.current = request;
    setBusy(true);
    setError("");
    setSaveError("");

    try {
      const next = await planJourney(
        {
          concept,
          ...(picture && { picture: picture.upload }),
          goal,
          approach,
          ...(grouping.trim() && { grouping: grouping.trim() }),
          ...Object.fromEntries(
            limits.map(([key]) => [key, Number(data.get(key))]),
          ),
        },
        request.signal,
      );
      if (!request.signal.aborted) {
        const snapshot = JSON.stringify([...data]);
        setSettings(snapshot);
        setOriginal(
          JSON.stringify([concept, goal, picture?.preview, snapshot]),
        );
        setPlan(next);
      }
    } catch (e) {
      if (!request.signal.aborted)
        setError(
          e instanceof ConceptError
            ? e.message
            : "Could not plan this journey.",
        );
    } finally {
      setBusy(false);
      pending.current = null;
    }
  }

  async function approve(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!plan || saving) return;
    setSaving(true);
    try {
      const j = await createPlannedJourney(
        plan,
        sources.map((s) => s.id),
        picture !== null,
      );
      const byName = new Map(j.concepts.map((c) => [c.name, c.id]));
      const next = {
        id: j.id,
        ids: [j.rootId, ...plan.map.concepts.map((c) => byName.get(c.name)!)],
        maxCrossLinks: plan.map.crossLinks,
        detailed,
        stopAt: threshold ? Number(threshold) : null,
      };
      rememberRun(next);
      await keepPicture(j, picture);
      onCreated(next);
    } catch (e) {
      setSaveError(
        e instanceof ConceptError ? e.message : "Could not save the plan.",
      );
      setSaving(false);
    }
  }
  const inputTokens = sources.length ? 8500 : 2500;
  const outputTokens = detailed ? 1400 : 1000;
  const estimate = plan?.price
    ? ((plan.map.concepts.length + 1) *
        (plan.price.input * inputTokens + plan.price.output * outputTokens)) /
      1000000
    : null;

  const blocked = !!(
    plan?.preview.conflicts.length || plan?.preview.missing.length
  );
  return (
    <>
      <section className="plan-journey setup">
        <h2>Map structure</h2>
        <p>
          Choose a collection for a set, a sequence for an order or an overview
          for a broad subject. Automatic lets the model decide.
        </p>
        <form
          onSubmit={(e) => void preview(e)}
          onChange={(e) =>
            setSettings(JSON.stringify([...new FormData(e.currentTarget)]))
          }
        >
          <fieldset disabled={busy || saving}>
            <label>
              Approach
              <select name="approach">
                <option>Automatic</option>
                <option value="Collection">Complete collection</option>
                <option>Sequence</option>
                <option value="Overview">Field overview</option>
              </select>
            </label>
            <label>
              Group by (optional)
              <input
                name="grouping"
                maxLength={300}
                placeholder="For example, by time period"
              />
            </label>
            {limits.map((limit) => (
              <PlanLimit key={limit[0]} limit={limit} />
            ))}
          </fieldset>
          <p>
            These are maximums. The start counts as one Concept at depth zero.
            Children are counted per parent.
          </p>

          {(!concept && !picture) || !goal ? (
            <p>
              Enter a Concept or add a picture, then give your journey a goal.
            </p>
          ) : (
            <p>
              Each new preview may cost money. Nothing is saved to your Library
              until you approve.
            </p>
          )}
          {busy ? (
            <>
              <PlanningProgress />
              <button
                type="button"
                className="button"
                onClick={(event) => {
                  // React can reuse this button for submit before the click finishes.
                  event.preventDefault();
                  pending.current?.abort();
                }}
              >
                Stop planning
              </button>
            </>
          ) : (
            <>
              {current && (
                <button
                  type="button"
                  className="button primary"
                  onClick={() => dialog.current?.showModal()}
                >
                  Return to preview
                </button>
              )}
              <button
                className={current ? "button" : "button primary"}
                disabled={(!concept && !picture) || !goal}
              >
                {current ? "Plan again" : "Preview plan"}
              </button>
            </>
          )}
          {error && <p role="alert">{error}</p>}
        </form>
      </section>
      {plan && (
        <dialog
          className="dialog plan-journey review"
          ref={dialog}
          aria-labelledby="plan-title"
          onCancel={(e) => {
            if (saving) e.preventDefault();
          }}
        >
          <form onSubmit={(e) => void approve(e)}>
            <div className="review-body">
              <strong>Journey preview</strong>
              <h2 id="plan-title">{plan.request.concept}</h2>
              <p>{goal}</p>
              <dl className="plan-stats">
                {[
                  ["Concepts", plan.map.concepts.length + 1],
                  ["Depth", plan.preview.depth],
                  ["Most children", plan.preview.width],
                  ["Suggested Cross-links", plan.map.crossLinks],
                  [
                    "Planning cost",
                    plan.planningCost === null
                      ? "Unknown"
                      : money(plan.planningCost),
                  ],
                ].map(([title, value]) => (
                  <div key={title}>
                    <dt>{title}</dt>
                    <dd>{value}</dd>
                  </div>
                ))}
              </dl>
              {blocked && (
                <div role="alert">
                  <strong>Adjust your settings and preview again.</strong>
                  {plan.preview.conflicts.map((message) => (
                    <p key={message}>{message}</p>
                  ))}
                  {!!plan.preview.missing.length && (
                    <p>
                      Missing from the map: {plan.preview.missing.join(", ")}
                    </p>
                  )}
                </div>
              )}
              <h3>Proposed topics</h3>
              <p>
                <strong>{plan.map.approach}</strong> · {plan.map.grouping}
              </p>
              <Branches
                parent={plan.request.concept}
                concepts={plan.map.concepts}
              />
              <details>
                <summary>Why this structure?</summary>
                <p>{plan.map.reason}</p>
              </details>
              <details>
                <summary>Writing suggestions</summary>
                <p>{plan.map.detail}</p>
              </details>
              {!!plan.map.notes.length && (
                <details>
                  <summary>
                    Limitations and alternatives ({plan.map.notes.length})
                  </summary>
                  {plan.map.notes.map((note, i) => (
                    <p key={i}>{note}</p>
                  ))}
                </details>
              )}
              {!blocked && (
                <>
                  <h3>Writing settings</h3>{" "}
                  <p>
                    Save the map to your Library and write each Concept with the
                    current model
                    {sources.length
                      ? ` and ${sources.map((s) => s.name).join(", ")}`
                      : " alone"}
                    .
                  </p>
                  <fieldset disabled={saving}>
                    <label>
                      Section length
                      <select
                        value={detailed ? "long" : "normal"}
                        onChange={(e) => setDetailed(e.target.value === "long")}
                      >
                        <option value="normal">180–280 words</option>
                        <option value="long">320–450 words</option>
                      </select>
                    </label>
                    <label>
                      Pause at USD (optional)
                      <input
                        type="number"
                        min="0.01"
                        step="0.01"
                        value={threshold}
                        onChange={(e) => setThreshold(e.target.value)}
                        placeholder="No threshold"
                      />
                    </label>
                  </fieldset>
                  <p>
                    Estimated writing cost{" "}
                    {estimate === null ? "unknown" : money(estimate)}. Checked
                    between Concepts. A Concept in progress can exceed the
                    threshold.
                  </p>
                  <details>
                    <summary>How this is estimated</summary>Assumes{" "}
                    {inputTokens} input and {outputTokens} output tokens per
                    Concept at the planning model’s prices. Actual usage, model
                    changes, searches and citation checks can change the total.
                  </details>
                </>
              )}
            </div>
            <footer>
              {saveError && <span role="alert">{saveError}</span>}
              <button
                className="button"
                type="button"
                disabled={saving}
                onClick={() => dialog.current?.close()}
              >
                Edit settings
              </button>
              {!blocked && (
                <>
                  <span>
                    Writing estimate{" "}
                    {estimate === null ? "unknown" : money(estimate)}
                  </span>
                  <button className="button primary" disabled={saving}>
                    {saving ? "Saving…" : "Create and write journey"}
                  </button>
                </>
              )}
            </footer>
          </form>
        </dialog>
      )}
    </>
  );
}

function PlanningProgress() {
  const [seconds, setSeconds] = useState(0);
  useEffect(() => {
    const start = Date.now();
    const timer = setInterval(
      () => setSeconds(Math.floor((Date.now() - start) / 1000)),
      1000,
    );
    return () => clearInterval(timer);
  }, []);
  return (
    <div>
      <span role="status">Planning your map…</span> <span>{seconds}s</span>
      <progress aria-label="Planning your map" />
    </div>
  );
}

function Branches({
  parent,
  concepts,
}: {
  parent: string;
  concepts: JourneyPlan["map"]["concepts"];
}) {
  const children = concepts.filter((c) => c.parent === parent);
  if (!children.length) return null;
  return (
    <ul>
      {children.map((c) => (
        <li key={c.name}>
          <strong>{c.name}</strong> · {c.why}
          <Branches parent={c.name} concepts={concepts} />
        </li>
      ))}
    </ul>
  );
}
