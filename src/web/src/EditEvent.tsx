import { useEffect, useRef, useState } from "react";
import { correctEvent, RefusedError, removeEvent } from "./ai";
import { ConfirmHere } from "./ConfirmHere";
import { whenOf } from "./eventDate";
import type { DatedEvent } from "./timelines";

/** Who may change a journey's Events by hand, and what follows. */
export interface EventEditing {
  journeyId: string;
  readerId: string | null;
  isOwner: boolean;
  /** Looks the Timeline up again, and answers whether it could, once what it says now is there to show. */
  onChanged: () => Promise<boolean>;
}

/** The owner may change every Event, and who else may edit the journey those given for them, or made theirs by hand. */
export const mayChange = (
  { isOwner, readerId }: EventEditing,
  { agent, correctedBy }: DatedEvent,
) =>
  isOwner ||
  (readerId !== null && (agent?.readerId ?? correctedBy?.id) === readerId);

const messageOf = (error: unknown) =>
  error instanceof Error ? error.message : String(error);
const isGone = (error: unknown) =>
  error instanceof RefusedError && error.code === "eventGone";

/** What was changed is saved, and the Timeline still shows it as it was. */
export const NOT_SHOWN =
  "That is saved, but the Timeline couldn’t be looked up again. Load the page again to see it.";

/** Corrects an Event by hand, in place of what the list says of it. */
export function EditEvent({
  event,
  editing,
  onSaved,
  onCancel,
  onGone,
}: {
  event: DatedEvent;
  editing: EventEditing;
  onSaved: () => void;
  onCancel: () => void;
  /** Put away, where the Event was gone from the journey already. */
  onGone: () => Promise<void>;
}) {
  const [name, setName] = useState(event.name);
  const [date, setDate] = useState(event.date);
  const [quote, setQuote] = useState(event.quote ?? "");
  const [isPersonal, setIsPersonal] = useState(event.visibility === "personal");
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  /** Kept from when the form opened: the Timeline may be looked up again under it. */
  const [writtenAt] = useState(event.writtenAt);
  const [gone, setGone] = useState(false);
  const first = useRef<HTMLInputElement>(null);
  useEffect(() => first.current?.focus(), []);
  const when = whenOf(date.trim());

  const save = async () => {
    setSaving(true);
    setProblem(null);
    try {
      await correctEvent(editing.journeyId, event.id, {
        name,
        date,
        quote: quote.trim() || null,
        visibility: isPersonal ? "personal" : "public",
        writtenAt,
      });
      if (await editing.onChanged()) return onSaved();
      setProblem(NOT_SHOWN);
    } catch (error) {
      setProblem(messageOf(error));
      setGone(isGone(error));
      // What the form goes back to is then the Event as it is now.
      if (error instanceof RefusedError && error.code === "eventChanged")
        void editing.onChanged();
    }
    setSaving(false);
  };
  const cancel = () => {
    if (saving) return;
    if (gone) void onGone();
    else onCancel();
  };

  return (
    <form
      className="event-edit"
      aria-label={`Edit ${event.name}`}
      onSubmit={(e) => {
        e.preventDefault();
        if (!saving && when && name.trim()) void save();
      }}
      // The Timeline's own keys would leave it, with what was typed.
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === "Escape") cancel();
      }}
    >
      <label className="field">
        What happened
        <input
          ref={first}
          value={name}
          maxLength={60}
          required
          autoComplete="off"
          onChange={(e) => setName(e.target.value)}
        />
      </label>
      <div>
        <label className="field">
          When
          <input
            value={date}
            maxLength={25}
            required
            autoComplete="off"
            autoCapitalize="off"
            spellCheck={false}
            aria-describedby="event-when"
            aria-invalid={!when}
            onChange={(e) => setDate(e.target.value)}
          />
        </label>
        <p id="event-when" className="hint" role="status">
          {when
            ? `Reads as ${when.text}.`
            : "Write 1841-03-04, 1841-03 or 1841, 163X for the 1630s, or 17XX for the 1700s. Add ~ for about or ? for disputed. What lasted is 1789/1801, or 1789/.. if it still does."}
        </p>
      </div>
      <div>
        <label className="field">
          Words that say so
          <textarea
            value={quote}
            maxLength={300}
            rows={3}
            aria-describedby="event-quote"
            onChange={(e) => setQuote(e.target.value)}
          />
        </label>
        <p id="event-quote" className="hint">
          {event.quote && !quote.trim() && !isPersonal
            ? "Without them a public link shows this Event, even if they were personal text."
            : "Copied from a Passage its Concept cites, or empty."}
        </p>
      </div>
      {/* What a public link leaves out is the owner's to show. */}
      {(editing.isOwner || event.visibility === "public") && (
        <label className="check">
          <input
            type="checkbox"
            checked={isPersonal}
            onChange={(e) => setIsPersonal(e.target.checked)}
          />
          <span>Personal: a public link leaves it out</span>
        </label>
      )}
      {problem && (
        <p className="notice problem" role="alert">
          {problem}
        </p>
      )}
      <div className="row-buttons">
        <button
          className="button primary small"
          disabled={!when || !name.trim()}
          // Not disabled, which would lose the focus, and the form's keys with it.
          aria-disabled={saving}
        >
          {saving ? "Saving…" : "Save"}
        </button>
        <button
          type="button"
          className="button small"
          aria-disabled={saving}
          onClick={cancel}
        >
          Cancel
        </button>
      </div>
    </form>
  );
}

/** Asks before an Event is removed. */
export function RemoveEvent({
  event,
  editing,
  onRemoved,
  onKeep,
}: {
  event: DatedEvent;
  editing: EventEditing;
  /** It is gone from the journey, and not yet from what shows. */
  onRemoved: () => Promise<void>;
  onKeep: () => void;
}) {
  const [problem, setProblem] = useState<string | null>(null);
  return (
    <div
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === "Escape") onKeep();
      }}
    >
      <ConfirmHere
        label={`Remove ${event.name}`}
        action="Remove"
        busyAction="Removing…"
        onKeep={onKeep}
        onConfirm={() =>
          removeEvent(editing.journeyId, event.id)
            .catch((error: unknown) => {
              // Somebody else did, which is as good.
              if (!isGone(error)) throw error;
            })
            .then(onRemoved)
            .catch((error: unknown) => setProblem(messageOf(error)))
        }
      >
        Remove “{event.name}” from the Timeline for good? Its Concept’s text
        stays as it is.
      </ConfirmHere>
      {problem && (
        <p className="notice problem" role="alert">
          {problem}
        </p>
      )}
    </div>
  );
}
