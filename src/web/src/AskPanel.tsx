import { useRef } from "react";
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
  const panel = useRef<HTMLElement>(null);
  const isWriting = asks.some((a) => a.state === "taken");
  return (
    <section
      ref={panel}
      className="agent-asks"
      aria-label="Your agent"
      tabIndex={-1}
    >
      <p role="status">
        {listening
          ? "Your agent is listening. Explore goes to it."
          : isWriting
            ? "Your agent is at work."
            : "No agent is listening. In its chat, say: Listen to my Lapillos asks."}
      </p>
      {error && <p role="alert">{error}</p>}
      {asks.length > 0 && (
        <ul>
          {asks.map((ask) => {
            const [conceptId] = ask.conceptIds;
            const name = nameOf(conceptId) ?? "A topic";
            return (
              <li key={ask.id}>
                <span role="status">
                  <strong>{name}</strong> {askLine(ask)}
                </span>
                {isOpenAsk(ask) ? (
                  <button
                    aria-label={`Cancel ${name}`}
                    onClick={() => {
                      // The button goes once it is cancelled, so the keyboard stays with the panel.
                      panel.current?.focus();
                      onCancel(ask.id);
                    }}
                  >
                    Cancel
                  </button>
                ) : (
                  ask.state === "done" &&
                  nameOf(conceptId) && (
                    <button
                      aria-label={`Open ${name}`}
                      onClick={() => onOpen(conceptId)}
                    >
                      Open
                    </button>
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
