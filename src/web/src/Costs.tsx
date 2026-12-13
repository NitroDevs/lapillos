import { useEffect, useRef, useState } from "react";
import { ConceptError, fetchJourneyCosts, fetchSpending } from "./ai";
import { writerLabel } from "./citations";
import {
  money,
  tokens,
  unpricedNote,
  type CostView,
  type JourneyCostsView,
  type ModelCostView,
  type SpendingView,
} from "./spending";

interface Props {
  onClose: () => void;
  /** The journey open now, to show what it has cost as well. */
  journey?: {
    id: string;
    name: string;
    nameOf: (conceptId: string) => string | undefined;
  } | null;
}

/** How many of a journey's dearest Concepts to list. */
const DEAREST = 8;

/**
 * What the AI has cost: this month and in all for the whole app, model by model, and for the journey open now. Each
 * figure is an estimate from the server's price list, not a provider's bill.
 */
export function Costs({ onClose, journey = null }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [spending, setSpending] = useState<SpendingView | null>(null);
  const [journeyCosts, setJourneyCosts] = useState<JourneyCostsView | null>(
    null,
  );
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const journeyId = journey?.id;
  useEffect(() => {
    const failed = (e: unknown) =>
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    fetchSpending().then(setSpending, failed);
    if (journeyId) fetchJourneyCosts(journeyId).then(setJourneyCosts, failed);
  }, [journeyId]);

  const dearest = journeyCosts?.concepts
    .filter((c) => c.cost.cost > 0)
    .toSorted((a, b) => b.cost.cost - a.cost.cost)
    .slice(0, DEAREST);

  return (
    <dialog
      ref={dialog}
      className="models costs"
      aria-labelledby="costs-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <h2 id="costs-title">What the AI has cost</h2>
      <p>
        Estimates from the prices in the server's settings, for every call to an
        AI provider. Your provider's bill is what counts.
      </p>
      {error && <p role="alert">{error}</p>}

      {journey && (
        <section aria-labelledby="costs-journey">
          <h3 id="costs-journey">This journey: {journey.name}</h3>
          {journeyCosts ? (
            <>
              <Total label="So far" cost={journeyCosts.total} />
              {dearest && dearest.length > 0 && (
                <table>
                  <caption>Its dearest topics</caption>
                  <tbody>
                    {dearest.map((c) => (
                      <tr key={c.conceptId}>
                        <th scope="row">
                          {journey.nameOf(c.conceptId) ?? c.conceptId}
                        </th>
                        <td>{money(c.cost.cost)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
              <ByModel models={journeyCosts.models} />
            </>
          ) : (
            !error && <p className="costs-loading">Adding it up…</p>
          )}
        </section>
      )}

      <section aria-labelledby="costs-all">
        <h3 id="costs-all">{journey ? "All journeys" : "Every journey"}</h3>
        {spending ? (
          <>
            <Total label="This month" cost={spending.thisMonth} />
            <Total label="In all" cost={spending.total} />
            <ByModel models={spending.models} />
            <p className="costs-note">
              Deleted journeys, and checks of each provider's key, are counted
              too.
            </p>
          </>
        ) : (
          !error && <p className="costs-loading">Adding it up…</p>
        )}
      </section>

      <div className="models-actions">
        <button onClick={onClose}>Done</button>
      </div>
    </dialog>
  );
}

function Total({ label, cost }: { label: string; cost: CostView }) {
  const unpriced = unpricedNote(cost);
  return (
    <p className="costs-total">
      <span>{label}</span>
      <strong>{money(cost.cost)}</strong>
      <small>
        {cost.calls} {cost.calls === 1 ? "call" : "calls"},{" "}
        {tokens(cost.inputTokens)} tokens in and {tokens(cost.outputTokens)} out
        {unpriced && `; ${unpriced}`}
      </small>
    </p>
  );
}

function ByModel({ models }: { models: ModelCostView[] }) {
  if (models.length === 0) return null;
  return (
    <table>
      <caption>By model</caption>
      <tbody>
        {[...models]
          .toSorted((a, b) => b.cost.cost - a.cost.cost)
          .map((m) => (
            <tr key={`${m.provider}/${m.model}`}>
              <th scope="row">{writerLabel(m.model, m.provider)}</th>
              <td>
                {m.cost.unpriced === m.cost.calls
                  ? "No price set"
                  : money(m.cost.cost)}
              </td>
            </tr>
          ))}
      </tbody>
    </table>
  );
}
