import { useEffect, useRef, useState, type FormEvent } from "react";
import { ConceptError, planJourney, type JourneyPlan } from "./ai";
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
  onClose,
}: {
  concept: string;
  goal: string;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const pending = useRef<AbortController | null>(null);
  const [busy, setBusy] = useState(false);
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

  return (
    <dialog
      className="dialog plan-journey"
      ref={dialog}
      aria-labelledby="plan-title"
      onCancel={onClose}
    >
      <header className="dialog-heading">
        <h2 id="plan-title">Plan a journey</h2>
        <button type="button" className="button small" onClick={onClose}>
          {busy ? "Stop planning" : "Close"}
        </button>
      </header>
      <p>
        <strong>{concept}</strong> · {goal}
      </p>
      <form onSubmit={(e) => void preview(e)} onChange={() => setPlan(null)}>
        <fieldset disabled={busy}>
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
        <button className="button primary" disabled={busy}>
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
          <strong>{concept}</strong>
          <Branches parent={concept} concepts={plan.map.concepts} />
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
