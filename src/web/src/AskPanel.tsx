import { useRef } from "react";
import type { AskView } from "./ai";
import { askedAt, askLine, askName, isOpenAsk } from "./agentAsks";

interface AskPanelProps {
  asks: AskView[];
  /** Explore goes to the agent, and not only what was left to it before. */
  withAgent: boolean;
  listening: boolean;
  isAtWork: boolean;
  error: string | null;
  nameOf: (conceptId: string) => string | undefined;
  /** What a Bridge asked for joins, such as "to Jazz". */
  bridgeName: (ask: AskView) => string;
  /** The topic a built Bridge ends with, while it is on the map. */
  bridgeEnd: (ask: AskView) => string | undefined;
  onCancel: (askId: string) => void;
  onOpen: (conceptId: string) => void;
  /** Shows a topic on the map. */
  onShow: (conceptId: string) => void;
}

/** What the reader left to their own agent, plainly (docs/explore-with-your-own-agent.md). */
export function AskPanel({
  asks,
  withAgent,
  listening,
  isAtWork,
  error,
  nameOf,
  bridgeName,
  bridgeEnd,
  onCancel,
  onOpen,
  onShow,
}: AskPanelProps) {
  const panel = useRef<HTMLElement>(null);
  return (
    <section
      ref={panel}
      className="agent-asks"
      aria-label="Your agent"
      tabIndex={-1}
    >
      <details open>
        <summary>
          <span role="status">
            {isAtWork
              ? "Your agent is at work."
              : listening
                ? "Your agent is listening."
                : "No agent is listening."}
          </span>
        </summary>
        <div
          className="agent-body"
          tabIndex={0}
          role="group"
          aria-label="Agent asks"
        >
          {!listening && !isAtWork ? (
            <p>
              Connect your agent with a read and write token from Menu → You. In
              its chat, say “Listen to my Lapillos asks.”
            </p>
          ) : (
            withAgent && (
              <p>
                Your agent handles Explore, Questions, Bridges, Find dates and
                what else you ask of a topic.
              </p>
            )
          )}

          {asks.length > 0 && (
            <ul>
              {asks.toReversed().map((ask) => {
                const conceptId = askedAt(ask);
                const isBridge =
                  ask.kind === "bridge" || ask.kind === "writeBridge";
                const madeId = isBridge
                  ? bridgeEnd(ask)
                  : (ask.topicId ?? conceptId);
                const name = askName(
                  ask,
                  isBridge
                    ? bridgeName(ask)
                    : ((conceptId && nameOf(conceptId)) ?? "A topic"),
                );
                const open = isBridge ? "Show" : "Open";
                return (
                  <li key={ask.id}>
                    <span role="status">
                      <strong>{name}</strong> {askLine(ask)}
                      {ask.state === "taken" && ask.progress && (
                        <progress
                          aria-label={name}
                          value={ask.progress.done}
                          max={ask.progress.of}
                        />
                      )}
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
                      madeId &&
                      nameOf(madeId) && (
                        <button
                          aria-label={`${open} ${name}`}
                          onClick={() => (isBridge ? onShow : onOpen)(madeId)}
                        >
                          {open}
                        </button>
                      )
                    )}
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      </details>
      {error && <p role="alert">{error}</p>}
    </section>
  );
}
