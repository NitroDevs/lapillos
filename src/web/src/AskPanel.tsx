import type { AskView } from "./ai";
import { askLine, isOpenAsk } from "./agentAsks";

interface AskPanelProps {
  asks: AskView[];
  listening: boolean;
  error: string | null;
  nameOf: (conceptId: string) => string | undefined;
  onCancel: (askId: string) => void;
  onOpen: (conceptId: string) => void;
}

/** What the reader left to their own agent, plainly (docs/explore-with-your-own-agent.md). */
export function AskPanel({
  asks,
  listening,
  error,
  nameOf,
  onCancel,
  onOpen,
}: AskPanelProps) {
  return (
    <section className="agent-asks" aria-label="Your agent">
      <p role="status">
        {listening
          ? "Your agent is listening. Explore goes to it."
          : "No agent is listening. In its chat, say: Listen to my Lapillos asks."}
      </p>
      {error && <p role="alert">{error}</p>}
      {asks.length > 0 && (
        <ul>
          {asks.map((ask) => {
            const [conceptId] = ask.conceptIds;
            return (
              <li key={ask.id}>
                <span>
                  <strong>{nameOf(conceptId) ?? "A topic"}</strong>{" "}
                  {askLine(ask)}
                </span>
                {isOpenAsk(ask) ? (
                  <button onClick={() => onCancel(ask.id)}>Cancel</button>
                ) : (
                  ask.state === "done" &&
                  nameOf(conceptId) && (
                    <button onClick={() => onOpen(conceptId)}>Open</button>
                  )
                )}
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
