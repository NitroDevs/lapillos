import { useEffect, useRef, useState } from "react";
import Markdown from "react-markdown";
import remarkGfm from "remark-gfm";
import {
  chatAbout,
  clearChat,
  ConceptError,
  fetchChat,
  LONGEST_CHAT_MESSAGE,
  type ChatEntryView,
} from "./ai";
import type { Concept } from "./journey";

interface ChatPanelProps {
  journeyId: string;
  /** The open Concept: the panel follows it, showing its Chat. */
  concept: Concept;
  /** Closes the panel, and goes back to the text. */
  onClose: () => void;
}

/** What is being said now, before the reply is whole and both are kept. */
interface Pending {
  said: string;
  reply: string;
}

/**
 * The reader's own Chat about the open Concept, beside the map. Nobody else sees it, and nothing said in it joins the
 * Concept's text.
 */
export function ChatPanel({ journeyId, concept, onClose }: ChatPanelProps) {
  const [messages, setMessages] = useState<ChatEntryView[] | null>(null);
  const [draft, setDraft] = useState("");
  const [pending, setPending] = useState<Pending | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [confirmingClear, setConfirmingClear] = useState(false);
  const writing = useRef<AbortController | null>(null);
  const log = useRef<HTMLDivElement>(null);
  const box = useRef<HTMLTextAreaElement>(null);
  const explored = concept.status !== "Unexplored";

  // A reply still being written when the reader moves on carries on, and is kept: it shows when they come back.
  useEffect(() => {
    setMessages(null);
    setPending(null);
    setError(null);
    setConfirmingClear(false);
    if (!explored) return;
    let gone = false;
    fetchChat(journeyId, concept.id).then(
      (chat) => !gone && setMessages(chat.messages),
      (e: unknown) =>
        !gone &&
        setError(
          e instanceof ConceptError ? e.message : "The chat couldn't be read.",
        ),
    );
    return () => {
      gone = true;
      writing.current?.abort();
    };
  }, [journeyId, concept.id, explored]);

  // The box takes the focus once the Chat is read, as it can't be typed in before.
  const loaded = messages !== null;
  useEffect(() => {
    if (loaded) box.current?.focus({ preventScroll: true });
  }, [concept.id, loaded]);

  // The newest message stays in sight as the reply arrives.
  useEffect(() => {
    log.current?.scrollTo({ top: log.current.scrollHeight });
  }, [messages, pending]);

  const send = async () => {
    const message = draft.trim();
    if (!message || pending || !messages) return;
    const controller = new AbortController();
    writing.current = controller;
    setError(null);
    setDraft("");
    setPending({ said: message, reply: "" });
    try {
      for await (const e of chatAbout(
        journeyId,
        concept.id,
        message,
        controller.signal,
      )) {
        if (e.type === "text")
          setPending((p) => p && { ...p, reply: p.reply + e.chunk });
        else if (e.type === "replied")
          setMessages((m) => [...(m ?? []), e.said, e.reply]);
      }
      setPending(null);
    } catch (e) {
      if (controller.signal.aborted) return;
      // Nothing was kept, so what they said is theirs to send again.
      setPending(null);
      setDraft(message);
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    }
  };

  const clear = async () => {
    try {
      await clearChat(journeyId, concept.id);
      setMessages([]);
      setConfirmingClear(false);
    } catch (e) {
      setError(
        e instanceof ConceptError ? e.message : "The chat couldn't be cleared.",
      );
    }
  };

  return (
    <aside
      className="chat"
      aria-label={`Chat about ${concept.name}`}
      onKeyDown={(e) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        onClose();
      }}
    >
      <header>
        <h2>
          Chat <span>about {concept.name}</span>
        </h2>
        <button
          className="close"
          onClick={onClose}
          aria-label="Close the chat"
          title="Escape"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M3.5 3.5l9 9m0-9l-9 9" />
          </svg>
        </button>
      </header>
      <p className="chat-note">
        Only you see this chat. From the model, not checked against Sources.
      </p>

      <div className="chat-log" ref={log} role="log" aria-live="polite">
        {!explored ? (
          <p className="chat-empty">
            Explore {concept.name} first, then chat about it here.
          </p>
        ) : messages?.length === 0 && !pending ? (
          <p className="chat-empty">
            Ask about {concept.name}, go deeper, or wander off somewhere else.
            Nothing said here joins its text.
          </p>
        ) : null}
        {messages?.map((m) => (
          <Said key={m.id} speaker={m.speaker} text={m.text} />
        ))}
        {pending && (
          <>
            <Said speaker="reader" text={pending.said} />
            <Said speaker="model" text={pending.reply} arriving />
          </>
        )}
      </div>

      {error && (
        <p className="chat-error" role="alert">
          {error}
        </p>
      )}

      <form
        className="chat-say"
        onSubmit={(e) => {
          e.preventDefault();
          void send();
        }}
      >
        <textarea
          ref={box}
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
          onKeyDown={(e) => {
            // Enter sends, and Shift+Enter starts a new line.
            if (
              e.key === "Enter" &&
              !e.shiftKey &&
              !e.nativeEvent.isComposing
            ) {
              e.preventDefault();
              void send();
            }
          }}
          maxLength={LONGEST_CHAT_MESSAGE}
          rows={2}
          placeholder={explored ? "Say something" : ""}
          aria-label={`Say something about ${concept.name}`}
          disabled={!explored || !messages}
          readOnly={!!pending}
          enterKeyHint="send"
        />
        <button
          disabled={!explored || !messages || !!pending || !draft.trim()}
          aria-label="Send"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M8 13V3.5M3.8 7.5L8 3.2l4.2 4.3" />
          </svg>
        </button>
      </form>

      {!!messages?.length && !pending && (
        <footer>
          {confirmingClear ? (
            <p className="chat-clear">
              Clear this chat for good?{" "}
              <button className="link danger" onClick={() => void clear()}>
                Clear
              </button>{" "}
              <button
                className="link"
                onClick={() => setConfirmingClear(false)}
              >
                Keep it
              </button>
            </p>
          ) : (
            <button className="link" onClick={() => setConfirmingClear(true)}>
              Clear chat…
            </button>
          )}
        </footer>
      )}
    </aside>
  );
}

function Said({
  speaker,
  text,
  arriving = false,
}: {
  speaker: ChatEntryView["speaker"];
  text: string;
  arriving?: boolean;
}) {
  if (speaker === "reader")
    return (
      <div className="said reader">
        <p>{text}</p>
      </div>
    );
  return (
    <div className="said model" aria-busy={arriving || undefined}>
      {text ? (
        // Links and images never render from what the model wrote.
        <Markdown
          remarkPlugins={[remarkGfm]}
          disallowedElements={["img", "a"]}
          unwrapDisallowed
          skipHtml
        >
          {text}
        </Markdown>
      ) : (
        <span className="chat-thinking" aria-label="Writing">
          <i /> <i /> <i />
        </span>
      )}
    </div>
  );
}
