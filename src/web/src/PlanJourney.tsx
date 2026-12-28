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
  concept,
  goal,
  sources,
  onCreated,
  onClose,
}: {
  concept: string;
  goal: string;
  sources: SourceManifest[];
  onCreated: (run: JourneyRun) => void;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const pending = useRef<AbortController | null>(null);
  const [busy, setBusy] = useState(false);
  const [saving, setSaving] = useState(false);
  const [detailed, setDetailed] = useState(false);
  const [threshold, setThreshold] = useState("");
  const [saveError, setSaveError] = useState("");
  const [error, setError] = useState("");
  const [plan, setPlan] = useState<JourneyPlan | null>(null);
  const result = useRef<HTMLElement>(null);
  useEffect(() => {
    dialog.current?.showModal();
    return () => pending.current?.abort();
  }, []);
  useEffect(() => {
    if (plan) result.current?.focus();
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
    setPlan(null);
    try {
      setPlan(
        await planJourney(
          {
            concept,
            goal,
            approach,
            ...(grouping.trim() && { grouping: grouping.trim() }),
            ...Object.fromEntries(
              limits.map(([key]) => [key, Number(data.get(key))]),
            ),
          },
          request.signal,
        ),
      );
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
  return (
    <dialog
      className="dialog plan-journey"
      ref={dialog}
      aria-labelledby="plan-title"
      onCancel={(event) => {
        if (saving) event.preventDefault();
        else onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="plan-title">Plan a journey</h2>
        <button
          type="button"
          disabled={saving}
          className="button small"
          onClick={onClose}
        >
          {busy ? "Stop planning" : "Close"}
        </button>
      </header>
      <p>
        <strong>{concept}</strong> · {goal}
      </p>
      <form onSubmit={(e) => void preview(e)} onChange={() => setPlan(null)}>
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
        <p>
          Each preview asks the model without consulting Sources and may cost
          money. It won’t create a journey.
        </p>
        <button className="button primary" disabled={busy || saving}>
          {busy ? "Planning…" : plan ? "Plan again" : "Preview plan"}
        </button>
      </form>
      {error && <p role="alert">{error}</p>}
      {plan && (
        <section tabIndex={-1} ref={result}>
          <h3>
            {plan.map.approach} · {plan.map.grouping}
          </h3>
          <p>{plan.map.reason}</p>
          <p>{plan.map.detail}</p>
          <p>
            {plan.map.concepts.length + 1} Concepts · depth {plan.preview.depth}{" "}
            · up to {plan.preview.width} children · {plan.map.crossLinks}{" "}
            suggested {plan.map.crossLinks === 1 ? "Cross-link" : "Cross-links"}
          </p>
          <p>
            Planning cost{" "}
            {plan.planningCost === null ? "unknown" : money(plan.planningCost)}
          </p>
          {[...plan.preview.conflicts, ...plan.map.gaps].map((message, i) => (
            <p role="alert" key={i}>
              {message}
            </p>
          ))}
          {plan.preview.missing.length > 0 && (
            <p role="alert">
              Missing from the map: {plan.preview.missing.join(", ")}
            </p>
          )}
          <details>
            <summary>Proposed coverage ({plan.map.inventory.length})</summary>
            {plan.map.inventory.join(" · ")}
          </details>
          <strong>{plan.request.concept}</strong>
          <Branches
            parent={plan.request.concept}
            concepts={plan.map.concepts}
          />
          {!plan.preview.conflicts.length &&
            !plan.preview.missing.length &&
            !plan.map.gaps.length && (
              <form onSubmit={(e) => void approve(e)}>
                <h3>Write this journey</h3>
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
                  <summary>How this is estimated</summary>Assumes {inputTokens}{" "}
                  input and {outputTokens} output tokens per Concept at the
                  planning model’s prices. Actual usage, model changes, searches
                  and citation checks can change the total.
                </details>
                {saveError && <p role="alert">{saveError}</p>}
                <button className="button primary" disabled={saving}>
                  {saving ? "Saving…" : "Create and write journey"}
                </button>
              </form>
            )}
        </section>
      )}
    </dialog>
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
