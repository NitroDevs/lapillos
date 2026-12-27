import { useState } from "react";
import { ConceptError, openExample } from "./ai";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

interface Props {
  onOpen: (journeyId: string) => void;
}

/** Offers the journey that comes with Lapillos and explains it. Each time, the reader gets a new copy of their own. */
export function TryExample({ onOpen }: Props) {
  const [opening, setOpening] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const open = async () => {
    setOpening(true);
    setError(null);
    try {
      onOpen((await openExample()).id);
    } catch (error) {
      setError(messageOf(error));
    } finally {
      // Also when it was made: opening it is another request, and may fail with this still on the page.
      setOpening(false);
    }
  };
  return (
    <div className="try-example">
      <span>
        See what Lapillos can do, in a journey of its own to explore.{" "}
      </span>
      <button
        type="button"
        className="button small"
        disabled={opening}
        onClick={() => void open()}
      >
        {opening ? "Opening…" : "Try the example journey"}
      </button>
      {error && <p role="alert">{error}</p>}
    </div>
  );
}
