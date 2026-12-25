import { CloseButton } from "./CloseButton";
import { useEffect, useRef, useState } from "react";
import {
  ConceptError,
  fetchJourneyCosts,
  fetchMyCosts,
  fetchSpending,
} from "./ai";
import { writerLabel } from "./citations";
import { dailyCapMessage, useDailyCap } from "./dailyCap";
import { useIsAdmin, useSignedIn } from "./SignIn";
import {
  KIND_LABELS,
  money,
  priced,
  tokens,
  unpricedNote,
  type CostView,
  type JourneyCostsView,
  type MyCostsView,
  type PersonCostView,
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
 * What the AI has cost: for the journey open now, for what the reader asked for, and, for an admin, for the whole app,
 * model by model and Person by Person. Each figure is an estimate from the server's price list, not a provider's bill.
 */
export function Costs({ onClose, journey = null }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const isAdmin = useIsAdmin();
  // With no sign-in, everything is the one owner's, so the app's costs are theirs.
  const signedIn = useSignedIn();
  const mine = !!signedIn && signedIn.status.mode !== "none";
  const [spending, setSpending] = useState<SpendingView | null>(null);
  const [myCosts, setMyCosts] = useState<MyCostsView | null>(null);
  const [journeyCosts, setJourneyCosts] = useState<JourneyCostsView | null>(
    null,
  );
  const [error, setError] = useState<string | null>(null);
  const capped = useDailyCap();
  // With no sign-in, a cap for each Person holds for the one owner too.
  const myCap = myCosts?.dailyCap?.amount;

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const journeyId = journey?.id;
  useEffect(() => {
    const failed = (e: unknown) =>
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    if (isAdmin) fetchSpending().then(setSpending, failed);
    fetchMyCosts().then(setMyCosts, failed);
    if (journeyId) fetchJourneyCosts(journeyId).then(setJourneyCosts, failed);
  }, [journeyId, isAdmin]);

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
      <header className="dialog-heading">
        <h2 id="costs-title">What the AI has cost</h2>
        <CloseButton onClose={onClose} />
      </header>
      <p>
        Estimates from the prices in the server's settings, for every call to an
        AI provider. Your provider's bill is what counts.
      </p>
      {error && <p role="alert">{error}</p>}
      {capped && <p role="status">{dailyCapMessage(capped)}</p>}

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
              <ByKind kinds={journeyCosts.kinds ?? []} />
              <ByModel models={journeyCosts.models} />
            </>
          ) : (
            !error && <p className="costs-loading">Adding it up…</p>
          )}
        </section>
      )}

      {(mine || myCap != null) && (
        <section aria-labelledby="costs-mine">
          <h3 id="costs-mine">What you asked for</h3>
          {myCosts ? (
            <>
              <Today
                cost={myCosts.today}
                timeZone={myCosts.timeZone}
                cap={myCap}
              />
              <Total label="This month" cost={myCosts.thisMonth} />
              <Total label="In all" cost={myCosts.total} />
            </>
          ) : (
            !error && <p className="costs-loading">Adding it up…</p>
          )}
        </section>
      )}

      {isAdmin && (
        <section aria-labelledby="costs-all">
          <h3 id="costs-all">{journey ? "All journeys" : "Every journey"}</h3>
          {spending ? (
            <>
              <Today
                cost={spending.today}
                timeZone={spending.timeZone}
                cap={spending.dailyCap?.amount}
              />
              <Total label="This month" cost={spending.thisMonth} />
              <Total label="In all" cost={spending.total} />
              <ByModel models={spending.models} />
              {mine && <ByPerson people={spending.people} />}
              <p className="costs-note">
                Deleted journeys, and checks of each provider's key, are counted
                too.
              </p>
            </>
          ) : (
            !error && <p className="costs-loading">Adding it up…</p>
          )}
        </section>
      )}
    </dialog>
  );
}

/** What today has cost, since midnight in the server's time zone, and of how much, where there is a Daily cap. */
function Today({
  cost,
  timeZone = "UTC",
  cap,
}: {
  cost?: CostView;
  timeZone?: string;
  cap?: number | null;
}) {
  const label = `Today (${timeZone.replaceAll("_", " ")})`;
  return cost ? <Total label={label} cost={cost} of={cap} /> : null;
}

export function Total({
  label,
  cost,
  of,
}: {
  label: string;
  cost: CostView;
  /** The most it may come to, where there is a cap. */
  of?: number | null;
}) {
  const unpriced = unpricedNote(cost);
  return (
    <p className="costs-total">
      <span>{label}</span>
      <strong>
        {money(cost.cost)}
        {of != null && ` of ${money(of)}`}
      </strong>
      <small>
        {cost.calls} {cost.calls === 1 ? "call" : "calls"},{" "}
        {tokens(cost.inputTokens)} tokens in and {tokens(cost.outputTokens)} out
        {unpriced && `; ${unpriced}`}
      </small>
    </p>
  );
}

/** Each Person's share, today, this month and in all, the dearest this month first, as the server sends them. */
function ByPerson({ people }: { people: PersonCostView[] }) {
  if (people.length === 0) return null;
  return (
    <table className="costs-people">
      <caption>By person</caption>
      <thead>
        <tr>
          <td />
          <th scope="col">Today</th>
          <th scope="col">This month</th>
          <th scope="col">In all</th>
        </tr>
      </thead>
      <tbody>
        {people.map((p) => (
          <tr key={p.id}>
            <th scope="row">
              {p.name}
              {p.removed && " (removed)"}
            </th>
            <td>{p.today && priced(p.today)}</td>
            <td>{priced(p.thisMonth)}</td>
            <td>{priced(p.total)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** What each kind of request has cost, as the server orders them, the dearest first. */
export function ByKind({
  kinds,
}: {
  kinds: NonNullable<JourneyCostsView["kinds"]>;
}) {
  const shown = kinds.filter((k) => k.cost.calls > 0);
  if (shown.length === 0) return null;
  return (
    <table>
      <caption>By kind of request</caption>
      <tbody>
        {shown.map((k) => (
          <tr key={k.kind ?? ""}>
            <th scope="row">
              {k.kind ? (KIND_LABELS[k.kind] ?? k.kind) : "Other"}
            </th>
            <td>{priced(k.cost)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function ByModel({ models }: { models: ModelCostView[] }) {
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
              <td>{priced(m.cost)}</td>
            </tr>
          ))}
      </tbody>
    </table>
  );
}
