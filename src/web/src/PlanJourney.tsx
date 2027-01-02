import { keepPicture, type ChosenPicture } from "./picture";
import { useEffect, useRef, useState, type FormEvent } from "react";
import {
  checkPlan,
  ConceptError,
  planJourney,
  createPlannedJourney,
  type JourneyPlan,
  type PlanSetup,
  type SourceManifest,
} from "./ai";
import {
  addTopic,
  branchOf,
  moveTopic,
  removeTopic,
  renameTopic,
} from "./planEdits";
import { datingTokens, money, roughly } from "./spending";

const limits = [
  ["maxConcepts", "Concepts", 30, 2, 200],
  ["maxDepth", "Depth", 3, 1, 199],
  ["maxWidth", "Children", 6, 1, 199],
  ["maxCrossLinks", "Cross-links", 15, 0, 200],
] as const;

/** A limit is the model's to recommend until the reader moves its slider. */
function PlanLimit({
  limit,
  set,
  onSet,
}: {
  limit: (typeof limits)[number];
  set: number | undefined;
  onSet: (value: number | undefined) => void;
}) {
  const [, label, initial, min, max] = limit;
  const [value, setValue] = useState<number>(set ?? initial);
  const open = set === undefined;
  return (
    <div className="plan-limit-choice">
      <label>
        <span className="plan-limit">
          {label}
          <strong aria-hidden="true">{open ? "Recommended" : value}</strong>
        </span>
        <input
          type="range"
          value={value}
          min={min}
          max={max}
          data-open={open || undefined}
          aria-valuetext={open ? "Recommended by the model" : undefined}
          onChange={(e) => {
            setValue(e.currentTarget.valueAsNumber);
            onSet(e.currentTarget.valueAsNumber);
          }}
        />
      </label>
      {!open && (
        <button
          type="button"
          className="button inline"
          aria-label={`Let the model recommend ${label}`}
          onClick={() => onSet(undefined)}
        >
          Recommend
        </button>
      )}
    </div>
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
  onCreated: (id: string) => void;
  busy: boolean;
  setBusy: (value: boolean) => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const pending = useRef<AbortController | null>(null);

  const [saving, setSaving] = useState(false);
  const [detailed, setDetailed] = useState(false);
  const [threshold, setThreshold] = useState("");
  /** Whether to find dates, once the reader chose. Until then the plan shown suggests it. */
  const [datesChosen, setDatesChosen] = useState<boolean | null>(null);
  const [saveError, setSaveError] = useState("");
  const [error, setError] = useState("");
  // The first plan, then the same coverage grouped other ways, to compare.
  const [plans, setPlans] = useState<JourneyPlan[]>([]);
  const [reviewing, setReviewing] = useState(false);
  const [reviewed, setReviewed] = useState(false);
  const [shown, setShown] = useState(0);
  const [editing, setEditing] = useState(false);
  const plan = plans[shown] ?? null;
  const planned = plan !== null;
  const [original, setOriginal] = useState<string>();
  const [settings, setSettings] = useState("");
  /** The limits the reader set. The model recommends the rest. */
  const [own, setOwn] = useState<
    Partial<Record<(typeof limits)[number][0], number>>
  >({});
  const key = JSON.stringify([concept, goal, picture?.preview, settings, own]);
  const current = planned && key === original;
  useEffect(() => () => pending.current?.abort(), []);
  useEffect(() => {
    if (planned && !dialog.current?.open) dialog.current?.showModal();
  }, [planned, plans]);

  async function preview(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending.current) return;
    const data = new FormData(event.currentTarget);
    const approach = data.get("approach");
    const grouping = data.get("grouping");
    const topics = data.get("mustInclude");
    if (
      typeof approach !== "string" ||
      typeof grouping !== "string" ||
      typeof topics !== "string"
    )
      return;
    const mustInclude = topics
      .split("\n")
      .map((t) => t.trim())
      .filter(Boolean);
    const request = new AbortController();
    pending.current = request;
    setBusy(true);
    setError("");
    setSaveError("");

    try {
      const setup = {
        concept,
        ...(picture && { picture: picture.upload }),
        goal,
        approach,
        ...(grouping.trim() && { grouping: grouping.trim() }),
        ...(mustInclude.length > 0 && { mustInclude }),
        ...own,
      };
      const next = await planJourney(setup, request.signal);
      const drafts = [next];
      if (data.get("effort") === "thorough" && !request.signal.aborted) {
        setReviewing(true);
        try {
          drafts.push(
            await planJourney(
              {
                ...setup,
                review: next.map.concepts.map((c) => c.name),
              },
              request.signal,
            ),
          );
        } catch (e) {
          if (request.signal.aborted) return;
          // A rejected map can still incur a charge that the error response cannot price.
          drafts[0] = { ...next, planningCost: null };
          setSaveError(
            `Coverage review failed. Showing the original draft. ${e instanceof ConceptError ? e.message : ""}`,
          );
        }
      }
      if (!request.signal.aborted) {
        const snapshot = JSON.stringify([...data]);
        setSettings(snapshot);
        setOriginal(
          JSON.stringify([concept, goal, picture?.preview, snapshot, own]),
        );
        setPlans(drafts);
        setReviewed(drafts.length === 2);
        setShown(drafts.length - 1);
        setEditing(false);
      }
    } catch (e) {
      if (!request.signal.aborted)
        setError(
          e instanceof ConceptError
            ? e.message
            : "Could not plan this journey.",
        );
    } finally {
      setReviewing(false);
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
        detailed,
        threshold ? Number(threshold) : null,
        dates,
      );
      await keepPicture(j, picture);
      onCreated(j.id);
    } catch (e) {
      setSaveError(
        e instanceof ConceptError ? e.message : "Could not save the plan.",
      );
      setSaving(false);
    }
  }
  /** Shows a changed plan once the server has checked it, which asks the AI nothing. */
  async function change(request: PlanSetup, map: JourneyPlan["map"]) {
    if (!plan || (request === plan.request && map === plan.map)) return;
    setSaveError("");
    setBusy(true);
    try {
      const checked = await checkPlan(request, map);
      setPlans((all) =>
        all.map((p, i) =>
          i === shown ? { ...p, request, map, preview: checked } : p,
        ),
      );
    } catch (e) {
      setSaveError(
        e instanceof ConceptError ? e.message : "Could not check the plan.",
      );
    } finally {
      setBusy(false);
    }
  }

  async function regroup(by: string) {
    if (!plan || pending.current) return;
    const request = new AbortController();
    pending.current = request;
    setBusy(true);
    setSaveError("");
    try {
      const next = await planJourney(
        {
          ...plan.request,
          approach: plan.map.approach,
          grouping: by,
          inventory: plan.map.inventory,
          // It is in the inventory, unless the reader has since removed it.
          mustInclude: undefined,
        },
        request.signal,
      );
      if (request.signal.aborted) return;
      setPlans([...plans, next]);
      setShown(plans.length);
    } catch (e) {
      if (!request.signal.aborted)
        setSaveError(
          e instanceof ConceptError ? e.message : "Could not group it so.",
        );
    } finally {
      setBusy(false);
      pending.current = null;
    }
  }

  const inputTokens = sources.length ? 8500 : 2500;
  const outputTokens = detailed ? 1400 : 1000;
  const count = (plan?.map.concepts.length ?? 0) + 1;
  const costOf = (input: number, output: number) =>
    plan?.price
      ? (plan.price.input * input + plan.price.output * output) / 1000000
      : null;
  const estimate = costOf(count * inputTokens, count * outputTokens);
  const dates = datesChosen ?? plan?.map.hasHistory ?? false;
  const dating = datingTokens(count, detailed);
  const datesEstimate = costOf(dating.input, dating.output);
  const whole =
    estimate === null || datesEstimate === null
      ? null
      : estimate + (dates ? datesEstimate : 0);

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
            <label className="must-include">
              Must include (optional)
              <textarea
                name="mustInclude"
                rows={4}
                aria-describedby="must-include-help"
                placeholder="One topic on each line"
              />
              <small id="must-include-help">
                The model can add others. The preview says if one of these is
                missing.
              </small>
            </label>
            <label className="discovery-effort">
              Discovery effort
              <select name="effort" aria-describedby="effort-help">
                <option value="standard">Standard</option>
                <option value="thorough">Thorough</option>
              </select>
              <small id="effort-help">
                Thorough adds a second model pass to look for missing topics.
                Allow roughly twice the planning time and cost. Compare both
                drafts before writing.
              </small>
            </label>
            {limits.map((limit) => (
              <PlanLimit
                key={limit[0]}
                limit={limit}
                set={own[limit[0]]}
                onSet={(value) => setOwn((o) => ({ ...o, [limit[0]]: value }))}
              />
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
              <PlanningProgress reviewing={reviewing} />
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
                  ["Cross-links at most", plan.request.maxCrossLinks ?? 0],
                  [
                    "Planning cost",
                    plans.some((p) => p.planningCost === null)
                      ? "Unknown"
                      : money(
                          plans.reduce((n, p) => n + (p.planningCost ?? 0), 0),
                        ),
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
                  {plan.preview.conflicts.some((c) =>
                    c.startsWith("Allow"),
                  ) && (
                    <button
                      type="button"
                      className="button small"
                      disabled={busy}
                      onClick={() => {
                        const { request, map, preview: needs } = plan;
                        const most = (limit: number | undefined, n: number) =>
                          Math.max(limit ?? 0, n);
                        void change(
                          {
                            ...request,
                            maxConcepts: most(
                              request.maxConcepts,
                              map.concepts.length + 1,
                            ),
                            maxDepth: most(request.maxDepth, needs.depth),
                            maxWidth: most(request.maxWidth, needs.width),
                            maxCrossLinks: most(
                              request.maxCrossLinks,
                              needs.crossLinks,
                            ),
                          },
                          map,
                        );
                      }}
                    >
                      Use the limits this plan needs
                    </button>
                  )}
                </div>
              )}
              <h3>Proposed topics</h3>
              <p>
                <strong>{plan.map.approach}</strong> · {plan.map.grouping}
              </p>
              {/* A regrouping has the first plan's coverage, so the first says who chose it. */}
              {!plans[0].request.mustInclude && (
                <p>
                  {reviewed
                    ? "Both drafts come from model memory and can still miss topics."
                    : "The model chose these topics from memory, and nothing has checked that none is missing."}{" "}
                  To be sure of some, list them under Must include and plan
                  again.
                </p>
              )}
              {plan.map.reference && (
                <p>
                  Coverage follows {plan.map.reference}
                  {plan.map.referenceCount
                    ? `, which has ${plan.map.referenceCount} items. The plan lists ${plan.map.inventory.length}`
                    : ""}
                  . The model names this from memory, so check it.
                </p>
              )}
              {plans.length > 1 && (
                <div
                  className="writing-actions"
                  role="group"
                  aria-label={
                    reviewed ? "Drafts to compare" : "Groupings to compare"
                  }
                >
                  {plans.map((p, i) => (
                    <button
                      type="button"
                      className="button small"
                      key={i}
                      aria-pressed={i === shown}
                      onClick={() => setShown(i)}
                    >
                      {reviewed && i < 2
                        ? i === 0
                          ? "Original"
                          : "Reviewed"
                        : p.map.grouping}
                    </button>
                  ))}
                </div>
              )}
              {reviewed && shown < 2 && (
                <details>
                  <summary>What changed in review?</summary>
                  {plans.slice(0, 2).map((draft, i) => {
                    const other = new Set(
                      plans[1 - i].map.concepts.map((c) => c.name),
                    );
                    const names = draft.map.concepts.filter(
                      (c) => !other.has(c.name),
                    );
                    return (
                      <p key={i}>
                        <strong>
                          {i === 0 ? "Only in original" : "Only in reviewed"}
                        </strong>{" "}
                        {names.map((c) => c.name).join(", ") || "None"}
                      </p>
                    );
                  })}
                </details>
              )}
              {editing ? (
                <EditTopics
                  root={plan.request.concept}
                  map={plan.map}
                  busy={busy}
                  onChange={(map) => {
                    if (map === plan.map) return;
                    // Coverage agreed for a regrouping changes with the topics, or what was removed would stay missing.
                    const { request } = plan;
                    void change(
                      request.inventory
                        ? { ...request, inventory: map.inventory }
                        : request,
                      map,
                    );
                  }}
                />
              ) : (
                <Branches
                  parent={plan.request.concept}
                  concepts={plan.map.concepts}
                />
              )}
              <button
                type="button"
                className="button small"
                disabled={saving}
                onClick={() => setEditing(!editing)}
              >
                {editing ? "Done editing topics" : "Edit topics"}
              </button>
              {plan.map.alternatives.length > 0 && (
                <details>
                  <summary>Group the same topics another way</summary>
                  {plan.map.alternatives.map((a) => (
                    <p key={a.grouping}>
                      <strong>{a.grouping}</strong> · {a.tradeOff}{" "}
                      <button
                        type="button"
                        className="button small"
                        disabled={busy || saving}
                        onClick={() => void regroup(a.grouping)}
                      >
                        Preview {a.grouping}
                      </button>
                    </p>
                  ))}
                  <small>Each preview may cost money.</small>
                </details>
              )}
              <details>
                <summary>Why this structure?</summary>
                <p>{plan.map.reason}</p>
                {plan.map.limits && <p>{plan.map.limits.reason}</p>}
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
                    <label className="check">
                      <input
                        type="checkbox"
                        checked={dates}
                        aria-describedby="dates-help"
                        onChange={(e) => setDatesChosen(e.target.checked)}
                      />
                      <span>
                        Find dates for the Timeline
                        <small id="dates-help">
                          {plan.map.hasHistory &&
                            "Suggested, as this subject has a history. "}
                          {datesEstimate === null
                            ? "What it adds to the cost is unknown."
                            : `Adds about ${roughly(datesEstimate)}.`}
                        </small>
                      </span>
                    </label>
                  </fieldset>
                  <p>
                    Estimated cost:{" "}
                    {estimate === null || datesEstimate === null
                      ? "unknown"
                      : `writing ${roughly(estimate)}${dates ? `, dates ${roughly(datesEstimate)}` : ""}`}
                    . The threshold is checked between steps, so the one in
                    progress can exceed it.
                  </p>
                  <details>
                    <summary>How this is estimated</summary>Assumes{" "}
                    {inputTokens} input and {outputTokens} output tokens per
                    Concept at the planning model’s prices.{" "}
                    {dates &&
                      `For dates it assumes ${dating.calls} calls, with ${dating.input.toLocaleString("en")} input and ${dating.output.toLocaleString("en")} output tokens in all, going by two journeys that used Wikipedia. Without Sources there is less to read. `}
                    Actual usage, model changes, searches and citation checks
                    can change the total.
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
                    {dates ? "Estimate with dates" : "Writing estimate"}{" "}
                    {whole === null ? "unknown" : roughly(whole)}
                  </span>
                  <button className="button primary" disabled={saving || busy}>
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

function PlanningProgress({ reviewing = false }: { reviewing?: boolean }) {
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
      <span role="status">
        {reviewing ? "Checking coverage (2 of 2)…" : "Planning your map…"}
      </span>{" "}
      <span>{seconds}s</span>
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

/** Changes the topics before anything is written. Each change is checked, and costs nothing. */
function EditTopics({
  root,
  map,
  busy,
  onChange,
}: {
  root: string;
  map: JourneyPlan["map"];
  busy: boolean;
  onChange: (map: JourneyPlan["map"]) => void;
}) {
  const [name, setName] = useState("");
  const [under, setUnder] = useState(root);
  const places = [root, ...map.concepts.map((c) => c.name)];
  const taken = places.some(
    (p) => p.toLowerCase() === name.trim().toLowerCase(),
  );
  const add = () => {
    onChange(addTopic(map, name, places.includes(under) ? under : root));
    setName("");
  };
  return (
    <ul className="edit-topics">
      {map.concepts.map((c, i) => {
        const own = branchOf(map.concepts, c.name);
        return (
          <li key={`${c.name} ${i}`}>
            <input
              aria-label={`Name of ${c.name}`}
              defaultValue={c.name}
              maxLength={60}
              disabled={busy}
              onKeyDown={(e) => {
                // Enter would otherwise approve the plan.
                if (e.key !== "Enter") return;
                e.preventDefault();
                e.currentTarget.blur();
              }}
              onBlur={(e) =>
                onChange(renameTopic(map, c.name, e.currentTarget.value))
              }
            />
            <select
              aria-label={`${c.name} goes under`}
              value={c.parent}
              disabled={busy}
              onChange={(e) =>
                onChange(moveTopic(map, c.name, e.currentTarget.value))
              }
            >
              {places
                .filter((p) => !own.has(p))
                .map((p) => (
                  <option key={p}>{p}</option>
                ))}
            </select>
            <button
              type="button"
              className="button small"
              aria-label={`Remove ${c.name}`}
              disabled={busy}
              onClick={() => onChange(removeTopic(map, c.name))}
            >
              Remove
            </button>
          </li>
        );
      })}
      <li>
        <input
          aria-label="New topic"
          placeholder="Add a topic"
          value={name}
          maxLength={60}
          disabled={busy}
          onChange={(e) => setName(e.currentTarget.value)}
          onKeyDown={(e) => {
            if (e.key !== "Enter") return;
            e.preventDefault();
            if (name.trim() && !taken) add();
          }}
        />
        <select
          aria-label="New topic goes under"
          value={places.includes(under) ? under : root}
          disabled={busy}
          onChange={(e) => setUnder(e.currentTarget.value)}
        >
          {places.map((p) => (
            <option key={p}>{p}</option>
          ))}
        </select>
        <button
          type="button"
          className="button small"
          disabled={busy || !name.trim() || taken}
          onClick={add}
        >
          Add topic
        </button>
      </li>
    </ul>
  );
}
