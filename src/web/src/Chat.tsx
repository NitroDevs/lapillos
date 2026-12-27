import {
  createContext,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ContextType,
} from "react";
import Markdown from "react-markdown";
import remarkGfm from "remark-gfm";
import {
  addChatTopic,
  addPage,
  addLooseTopic,
  addSuggested,
  chatAbout,
  clearChat,
  ConceptError,
  RefusedError,
  fetchChat,
  keepChatDiagram,
  LONGEST_CHAT_MESSAGE,
  LONGEST_CHAT_WORDS,
  setChatSources,
  type ChatEntryView,
  startChatJourney,
  type ChatJourneyView,
  type ChatTopicView,
  type JourneyLinkView,
  type LooseTopicView,
  type PassageView,
  type SuggestedTopic,
} from "./ai";
import {
  linkOf,
  readableUrl,
  remarkCitations,
  remarkTopics,
  sourceIdOf,
} from "./citations";
import { CompletedReply, ReplyCode } from "./Diagram";
import type { Concept } from "./journey";

interface ChatPanelProps {
  journeyId: string;
  /** The open Concept: the panel follows it, showing its Chat, unless it shows the whole journey's. */
  concept: Concept;
  /** The Concept the journey began with. */
  start: Concept;
  /** Every Concept on the map, by its id, which a reply about the whole journey can lead to. */
  concepts: Record<string, Concept>;
  /** Whether the Chat shown is the one about the whole journey. */
  whole: boolean;
  onWhole: (whole: boolean) => void;
  /** Changes when the Chat may have others' messages in it, as after a merge. */
  changes: number;
  /** Whether the journey is written from any Sources, so that replies can draw on them too. */
  hasSources: boolean;
  /** Whether the reader may add to the journey, and so make topics of words in a reply. */
  canAdd: boolean;
  /** Told once words from a reply are on the map, to show it there. */
  onAdded: (made: ChatTopicView) => Promise<void>;
  /** Told once words from a reply have started a journey, to show its link here. */
  onStartedJourney: (link: JourneyLinkView) => void;
  /** Opens another journey at one of its Concepts. */
  onOpenJourney: (journeyId: string, conceptId: string) => void;
  /** Told once a page a reply drew on is added to the Concept, to show it there. */
  onAddedPage: () => Promise<void>;
  /** Opens an Asset kept from a reply, among a Concept's Assets. */
  onShowAsset: (assetId: string, conceptId: string) => void;
  /** Told once words from a reply are kept as a Loose topic, to put it in Build a bridge. */
  onKeptLoose: (loose: LooseTopicView) => void;
  /** Opens Build a bridge on a Loose topic, ready to bridge it. */
  onBridgeLoose: (looseId: string) => void;
  /** Opens a Concept, exploring it if it has no text yet. */
  onOpen: (id: string) => void;
  /** Goes to a Concept a reply names: opens it, or finds it on the map if it has no text yet. */
  onShow: (id: string) => void;
  /** Closes the panel, and goes back to the text. */
  onClose: () => void;
}

/** What is being said now, before the reply is whole and both are kept. */
interface Pending {
  said: string;
  reply: string;
}

/** Words selected in a reply, which can become a topic. */
interface Picked {
  entry: string;
  words: string;
}

/** What became of words made a topic, shown below the reply they came from. */
type Made =
  | { entry: string; adding: string }
  | { entry: string; made: ChatTopicView }
  | { entry: string; error: string }
  | { entry: string; keeping: string }
  | { entry: string; kept: LooseTopicView }
  | { entry: string; onMap: string; name: string }
  | { entry: string; starting: string }
  | { entry: string; journey: ChatJourneyView };

/**
 * The reader's own Chat about the open Concept, or about the whole journey, beside the map. Nobody else sees it, and
 * nothing said in it joins a Concept's text.
 */
export function ChatPanel({
  journeyId,
  concept: open,
  start,
  concepts,
  whole,
  onWhole,
  changes,
  hasSources,
  canAdd,
  onAdded,
  onStartedJourney,
  onOpenJourney,
  onAddedPage,
  onShowAsset,
  onKeptLoose,
  onBridgeLoose,
  onOpen,
  onShow,
  onClose,
}: ChatPanelProps) {
  // What is made from the whole journey's Chat goes with its Start.
  const concept = whole ? start : open;
  const at = whole ? null : open.id;
  const about = whole ? "the whole journey" : concept.name;
  const [messages, setMessages] = useState<ChatEntryView[] | null>(null);
  const [drawOnSources, setDrawOnSources] = useState(false);
  const [draft, setDraft] = useState("");
  const [pending, setPending] = useState<Pending | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [confirmingClear, setConfirmingClear] = useState(false);
  const [picked, setPicked] = useState<Picked | null>(null);
  const [made, setMade] = useState<Made | null>(null);
  const writing = useRef<AbortController | null>(null);
  const log = useRef<HTMLDivElement>(null);
  const box = useRef<HTMLTextAreaElement>(null);
  // An imported journey's Start may be unexplored while others aren't.
  const explored = whole
    ? Object.values(concepts).some((c) => c.status !== "Unexplored")
    : concept.status !== "Unexplored";
  // A reply begun before the reader left this Chat, still being written on the server.
  const [replying, setReplying] = useState(false);
  // The Chat shown now, for what was asked of another to leave it alone.
  const shown = useRef(at);

  // A reply still being written when the reader moves on carries on, and is kept: it shows when they come back.
  useEffect(() => {
    shown.current = at;
    setReplying(false);
    setMessages(null);
    setDrawOnSources(false);
    setPending(null);
    setError(null);
    setConfirmingClear(false);
    setPicked(null);
    setMade(null);
    if (!explored) return;
    let gone = false;
    fetchChat(journeyId, at).then(
      (chat) => {
        if (gone) return;
        setMessages(chat.messages);
        setReplying(chat.replying);
        setDrawOnSources(chat.drawOnSources);
      },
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
  }, [journeyId, at, explored]);

  // That reply shows once it is kept.
  useEffect(() => {
    if (!replying) return;
    let gone = false;
    const timer = setInterval(() => {
      fetchChat(journeyId, at).then((chat) => {
        if (gone || chat.replying) return;
        setMessages(chat.messages);
        setReplying(false);
      }, console.warn);
    }, 1500);
    return () => {
      gone = true;
      clearInterval(timer);
    };
  }, [replying, journeyId, at]);

  // Merging brings what was said at the other Concept, once no reply is being written here. What is typed stays.
  const [readAt, setReadAt] = useState(changes);
  const isBehind = changes !== readAt && messages !== null && !pending;
  useEffect(() => {
    if (!isBehind) return;
    let gone = false;
    fetchChat(journeyId, at).then((chat) => {
      if (gone) return;
      setMessages(chat.messages);
      setReadAt(changes);
    }, console.warn);
    return () => {
      gone = true;
    };
  }, [isBehind, changes, journeyId, at]);

  // The box takes the focus once the Chat is read, as it can't be typed in before, but not from the switch between Chats.
  const loaded = messages !== null;
  useEffect(() => {
    if (loaded && !document.activeElement?.closest(".chat-about"))
      box.current?.focus({ preventScroll: true });
  }, [at, loaded]);

  // The newest message stays in sight as the reply arrives.
  useEffect(() => {
    log.current?.scrollTo({ top: log.current.scrollHeight });
  }, [messages, pending, replying]);

  const send = async () => {
    const message = draft.trim();
    if (!message || pending || replying || !messages) return;
    const controller = new AbortController();
    writing.current = controller;
    setError(null);
    setDraft("");
    setPicked(null);
    setPending({ said: message, reply: "" });
    let kept: ChatEntryView[] = [];
    // At once, so that the reply never shows twice, and only when the answer ends, as another message is refused until then.
    const finish = () => {
      setMessages((m) => [...(m ?? []), ...kept]);
      setPending(null);
    };
    try {
      for await (const e of chatAbout(
        journeyId,
        at,
        message,
        controller.signal,
      )) {
        if (e.type === "text")
          setPending((p) => p && { ...p, reply: p.reply + e.chunk });
        else if (e.type === "replied") kept = [e.said, e.reply];
      }
      finish();
    } catch (e) {
      if (controller.signal.aborted) return;
      if (kept.length) return finish();
      // Nothing was kept, so what they said is theirs to send again.
      setPending(null);
      setDraft(message);
      setError(e instanceof ConceptError ? e.message : "Something went wrong.");
    }
  };

  const clear = async () => {
    try {
      await clearChat(journeyId, at);
      if (shown.current !== at) return;
      setMessages([]);
      setConfirmingClear(false);
      setMade(null);
    } catch (e) {
      if (shown.current !== at) return;
      setError(
        e instanceof ConceptError ? e.message : "The chat couldn't be cleared.",
      );
    }
  };

  const switchSources = async (on: boolean) => {
    setDrawOnSources(on);
    try {
      await setChatSources(journeyId, at, on);
    } catch (e) {
      if (shown.current !== at) return;
      setDrawOnSources(!on);
      setError(
        e instanceof ConceptError ? e.message : "That couldn't be changed.",
      );
    }
  };

  // Words selected within one reply can become a topic, or start a journey; anything else selected lets go of them.
  const notice = () => {
    if (pending) return;
    const selection = document.getSelection();
    const words = selection?.toString().replace(/\s+/g, " ").trim() ?? "";
    const range =
      selection && selection.rangeCount > 0 ? selection.getRangeAt(0) : null;
    const reply = (node: Node | null | undefined) =>
      (node instanceof Element
        ? node
        : node?.parentElement
      )?.closest<HTMLElement>(".said.model[data-entry]");
    const from = reply(range?.startContainer);
    if (
      !words ||
      words.length > LONGEST_CHAT_WORDS ||
      !from ||
      from !== reply(range?.endContainer)
    ) {
      setPicked(null);
      return;
    }
    setPicked({ entry: from.dataset.entry!, words: withoutCitations(words) });
  };

  const addTopic = async ({ entry, words }: Picked) => {
    setPicked(null);
    setMade({ entry, adding: words });
    document.getSelection()?.removeAllRanges();
    try {
      const topic = await addChatTopic(journeyId, at, entry, words);
      await onAdded(topic);
      setMade({ entry, made: topic });
    } catch (e) {
      setMade({
        entry,
        error:
          e instanceof ConceptError
            ? e.message
            : "That couldn't be put on the map.",
      });
    }
  };

  // Kept as they are, to bridge later: no AI is asked, so the words must already be a name.
  const keepLoose = async ({ entry, words }: Picked) => {
    setPicked(null);
    setMade({ entry, keeping: words });
    document.getSelection()?.removeAllRanges();
    try {
      const loose = await addLooseTopic(journeyId, words, undefined, entry);
      onKeptLoose(loose);
      setMade({ entry, kept: loose });
    } catch (e) {
      if (
        e instanceof RefusedError &&
        e.code === "alreadyOnMap" &&
        e.conceptId
      ) {
        setMade({ entry, onMap: e.conceptId, name: words });
        return;
      }
      setMade({
        entry,
        error: e instanceof ConceptError ? e.message : "That couldn't be kept.",
      });
    }
  };

  const startJourney = async ({ entry, words }: Picked) => {
    setPicked(null);
    setMade({ entry, starting: words });
    document.getSelection()?.removeAllRanges();
    try {
      const journey = await startChatJourney(journeyId, at, entry, words);
      onStartedJourney(journey.link);
      setMade({ entry, journey });
    } catch (e) {
      setMade({
        entry,
        error:
          e instanceof ConceptError
            ? e.message
            : "A journey couldn't be started from that.",
      });
    }
  };

  return (
    <aside
      className="chat"
      aria-label={`Chat about ${about}`}
      onKeyDown={(e) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        onClose();
      }}
    >
      <header>
        <h2>
          Chat <span>about {about}</span>
        </h2>
        <button
          className="close"
          onClick={onClose}
          aria-label="Close the chat"
          data-tip="Close the chat"
          data-key="Esc"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M3.5 3.5l9 9m0-9l-9 9" />
          </svg>
        </button>
      </header>
      <div
        className="segments chat-about"
        role="group"
        aria-label="What to chat about"
      >
        <button aria-pressed={!whole} onClick={() => onWhole(false)}>
          This topic
        </button>
        <button aria-pressed={whole} onClick={() => onWhole(true)}>
          Whole journey
        </button>
      </div>
      <p className="chat-note">
        Only you see this chat.{" "}
        {drawOnSources
          ? "Replies read the journey’s Sources first, and cite them."
          : "From the model, not checked against Sources."}
      </p>
      {hasSources && explored && (
        <label className="chat-sources">
          <input
            type="checkbox"
            checked={drawOnSources}
            disabled={!messages}
            onChange={(e) => void switchSources(e.target.checked)}
          />
          Draw on Sources
          <small>Replies start a few seconds later.</small>
        </label>
      )}

      <div
        className="chat-log"
        ref={log}
        role="log"
        aria-live="polite"
        onMouseUp={notice}
        onKeyUp={notice}
      >
        {!explored ? (
          <p className="chat-empty">
            Explore {concept.name} first, then chat about it here.
          </p>
        ) : messages?.length === 0 &&
          (pending || replying) ? null : messages?.length === 0 && whole ? (
          <p className="chat-empty">
            Ask what this journey covers, how its parts relate, what it leaves
            out, or where to go next. Replies are written from an outline of the
            map, and the text of the topics you name.
            {canAdd
              ? " They can suggest topics to add, and nothing joins the map until you add it."
              : " Select words in a reply to start a journey of your own from them."}
          </p>
        ) : messages?.length === 0 ? (
          <p className="chat-empty">
            Ask about {concept.name}, go deeper, or wander off somewhere else.
            Nothing said here joins its text.
            {canAdd
              ? " Select words in a reply to explore them as a Concept of their own, keep them to bridge to later, or start a journey from them. Ask for a diagram, and save the one you like as an Asset. Paste a link to have the page read, and add it to the topic."
              : " Select words in a reply to start a journey of your own from them."}
          </p>
        ) : null}
        {messages?.map((m, i) => (
          <Said
            key={m.id}
            entry={m.id}
            speaker={m.speaker}
            text={m.text}
            passages={m.passages}
            topics={m.topics}
            leadTo={{ concepts, show: onShow }}
            diagrams={{
              conceptName: concept.name,
              save: canAdd
                ? async (fence, text) =>
                    (
                      await keepChatDiagram(journeyId, at, m.id, {
                        at: fence,
                        text,
                      })
                    ).id
                : null,
              show: (id) => onShowAsset(id, concept.id),
            }}
          >
            {!!m.leftOut && (
              <p className="chat-left-out">
                This journey is too large to read whole:{" "}
                {m.leftOut === 1 ? "1 topic was" : `${m.leftOut} topics were`}{" "}
                left out of this reply, or cut short.
              </p>
            )}
            {canAdd && !!m.suggested?.length && (
              <Suggested
                topics={m.suggested}
                concepts={concepts}
                add={async (name) => {
                  const topic = await addSuggested(journeyId, m.id, name);
                  await onAdded(topic);
                  return topic.topic.id;
                }}
                onShow={onShow}
              />
            )}
            {/* A page is added to the topic it was given at. */}
            {canAdd && !whole && (
              <PagesGiven
                passages={m.passages ?? []}
                asked={
                  m.speaker === "model" ? (messages[i - 1]?.pages ?? []) : []
                }
                concept={concept}
                add={async (url) => {
                  await addPage(journeyId, concept.id, url);
                  await onAddedPage();
                }}
              />
            )}
            {picked?.entry === m.id && (
              <div className="chat-picked">
                {canAdd && (
                  <button
                    className="chat-explore"
                    onMouseDown={(e) => e.preventDefault()}
                    onClick={() => void addTopic(picked)}
                  >
                    Explore “{shortened(picked.words)}”
                  </button>
                )}
                {canAdd && fitsName(picked.words) && (
                  <button
                    className="chat-explore journey"
                    onMouseDown={(e) => e.preventDefault()}
                    onClick={() => void keepLoose(picked)}
                    data-tip="Keep it in Build a bridge, to find a way to it from the map later"
                  >
                    Keep for a bridge
                  </button>
                )}
                <button
                  className="chat-explore journey"
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => void startJourney(picked)}
                >
                  Start a journey from this
                </button>
              </div>
            )}
            {made?.entry === m.id && (
              <MadeNote
                made={made}
                onOpen={onOpen}
                onOpenJourney={onOpenJourney}
                onBridgeLoose={onBridgeLoose}
              />
            )}
          </Said>
        ))}
        {replying && (
          <p className="chat-empty">A reply is still being written…</p>
        )}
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
          aria-label={`Say something about ${about}`}
          disabled={!explored || !messages}
          readOnly={!!pending || replying}
          enterKeyHint="send"
        />
        <button
          disabled={
            !explored || !messages || !!pending || replying || !draft.trim()
          }
          aria-label="Send"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M8 13V3.5M3.8 7.5L8 3.2l4.2 4.3" />
          </svg>
        </button>
      </form>

      {!!messages?.length && !pending && !replying && (
        <footer>
          {confirmingClear ? (
            <p className="chat-clear">
              Clear this chat for good?{" "}
              <button
                className="button destroy small"
                onClick={() => void clear()}
              >
                Clear
              </button>{" "}
              <button
                className="button small"
                onClick={() => setConfirmingClear(false)}
              >
                Keep it
              </button>
            </p>
          ) : (
            <button
              className="button plain danger small"
              onClick={() => setConfirmingClear(true)}
            >
              Clear chat…
            </button>
          )}
        </footer>
      )}
    </aside>
  );
}

/** Selected text takes in the numbers of citations, which are no part of the words. */
const withoutCitations = (words: string) =>
  words.replace(/(?<=[.,;:!?)\]”’"'])\d{1,3}(?=\s|$)/g, "").trim();

/** The longest name a topic may have, as the server takes it. */
const LONGEST_NAME = 60;
/** Words that can be a Loose topic's name as they are: one short line, with no web address. */
const fitsName = (words: string) =>
  words.length <= LONGEST_NAME && !/https?:|www\./i.test(words);

const shortened = (words: string) =>
  words.length > 60 ? `${words.slice(0, 57).trimEnd()}…` : words;

function MadeNote({
  made,
  onOpen,
  onOpenJourney,
  onBridgeLoose,
}: {
  made: Made;
  onOpen: (id: string) => void;
  onOpenJourney: (journeyId: string, conceptId: string) => void;
  onBridgeLoose: (looseId: string) => void;
}) {
  if ("keeping" in made)
    return (
      <p className="chat-made" role="status">
        Keeping “{shortened(made.keeping)}” to bridge to…
      </p>
    );
  if ("kept" in made)
    return (
      <p className="chat-made" role="status">
        Kept <strong>{made.kept.name}</strong> in Build a bridge.{" "}
        <button
          className="button inline"
          onClick={() => onBridgeLoose(made.kept.id)}
        >
          Bridge it now
        </button>
      </p>
    );
  if ("onMap" in made)
    return (
      <p className="chat-made" role="status">
        <strong>{made.name}</strong> is on the map already.{" "}
        <button className="link" onClick={() => onOpen(made.onMap)}>
          Open it
        </button>
      </p>
    );
  if ("starting" in made)
    return (
      <p className="chat-made" role="status">
        Starting a journey from “{shortened(made.starting)}”…
      </p>
    );
  if ("journey" in made) {
    const { link, started } = made.journey;
    return (
      <p className="chat-made" role="status">
        {started ? (
          <>
            Started a journey: <strong>{link.name}</strong>. Its Start is being
            written.
          </>
        ) : (
          <>
            <strong>{link.name}</strong> was started from here before.
          </>
        )}{" "}
        <button
          className="link"
          onClick={() => onOpenJourney(link.journey, link.journeyConcept)}
        >
          Open it
        </button>
      </p>
    );
  }
  if ("adding" in made)
    return (
      <p className="chat-made" role="status">
        Putting “{shortened(made.adding)}” on the map…
      </p>
    );
  if ("error" in made)
    return (
      <p className="chat-made error" role="alert">
        {made.error}
      </p>
    );
  const { topic, under, isNew } = made.made;
  return (
    <p className="chat-made" role="status">
      {topic.status === "Unexplored" && isNew !== false ? (
        <>
          Added <strong>{topic.name}</strong> under {under.name}.
        </>
      ) : (
        <>
          <strong>{topic.name}</strong> is on the map already.
        </>
      )}{" "}
      <button
        className={topic.status === "Unexplored" ? "button inline" : "link"}
        onClick={() => onOpen(topic.id)}
      >
        {topic.status === "Unexplored" ? "Explore it now" : "Open it"}
      </button>
    </p>
  );
}

/** What the names in a reply lead to. */
const LeadTo = createContext<{
  concepts: Record<string, Concept>;
  show: (id: string) => void;
} | null>(null);

/** The name of a topic on the map, in a reply about the whole journey. Plain words once the topic is gone. */
function TopicName({
  "data-topic": id,
  children,
}: {
  "data-topic"?: string;
  children?: React.ReactNode;
}) {
  const to = useContext(LeadTo);
  const topic = id && to?.concepts[id];
  if (!topic) return children;
  const waiting = topic.status === "Unexplored";
  return (
    <button
      className={waiting ? "topic-name waiting" : "topic-name"}
      title={waiting ? "Waiting on the map, not explored yet" : undefined}
      onClick={() => to.show(id)}
    >
      {children}
    </button>
  );
}

/** Kept apart, so that a drawn Diagram isn't made again each time the Chat changes. */
const REPLY_PARTS = { pre: ReplyCode, button: TopicName };

/** The topics a reply suggests, each to add to the map with a click, or found there. */
function Suggested({
  topics,
  concepts,
  add,
  onShow,
}: {
  topics: SuggestedTopic[];
  concepts: Record<string, Concept>;
  /** Puts one on the map, and gives its id. */
  add: (name: string) => Promise<string>;
  onShow: (id: string) => void;
}) {
  const [adding, setAdding] = useState<string | null>(null);
  const [added, setAdded] = useState<Record<string, string>>({});
  const [problem, setProblem] = useState("");
  return (
    <ul className="chat-suggested" aria-label="Suggested topics">
      {topics.map(({ name, why, under, onMap }) => {
        const there = [added[name], onMap].find((id) => id && concepts[id]);
        return (
          <li key={name}>
            <p>
              <strong>{name}</strong>
              {why && <span>{why}</span>}
              <small role="status">
                {there
                  ? "On the map"
                  : `Under ${concepts[under.id]?.name ?? under.name}`}
              </small>
            </p>
            {there ? (
              <button
                className="link"
                aria-label={`Show it: ${name}`}
                onClick={() => onShow(there)}
              >
                Show it
              </button>
            ) : (
              <button
                className="button small"
                aria-label={`Add to map: ${name}`}
                disabled={adding !== null}
                onClick={() => {
                  setAdding(name);
                  setProblem("");
                  void add(name)
                    .then((id) => setAdded((all) => ({ ...all, [name]: id })))
                    .catch((e: unknown) =>
                      setProblem(
                        e instanceof ConceptError
                          ? e.message
                          : "That topic couldn't be added.",
                      ),
                    )
                    .finally(() => setAdding(null));
                }}
              >
                {adding === name ? "Adding…" : "Add to map"}
              </button>
            )}
          </li>
        );
      })}
      {problem && <li role="alert">{problem}</li>}
    </ul>
  );
}

function Said({
  entry,
  speaker,
  text,
  passages,
  topics,
  leadTo = null,
  diagrams,
  arriving = false,
  children,
}: {
  entry?: string;
  speaker: ChatEntryView["speaker"];
  text: string;
  passages?: PassageView[] | null;
  /** The topics on the map it names. */
  topics?: ChatEntryView["topics"];
  leadTo?: ContextType<typeof LeadTo>;
  /** What can be done with a whole reply's Diagrams. None are drawn while it arrives. */
  diagrams?: Omit<
    NonNullable<ContextType<typeof CompletedReply>>,
    "markdown" | "entry"
  >;
  arriving?: boolean;
  children?: React.ReactNode;
}) {
  const plugins = useMemo(
    () => [
      remarkGfm,
      remarkCitations,
      ...(topics?.length ? [() => remarkTopics(topics)] : []),
    ],
    [topics],
  );
  if (speaker === "reader")
    return (
      <div className="said reader">
        <p>{text}</p>
      </div>
    );
  return (
    <div
      className="said model"
      data-entry={entry}
      aria-busy={arriving || undefined}
    >
      {text ? (
        // Links and images never render from what the model wrote.
        <LeadTo value={leadTo}>
          <CompletedReply.Provider
            value={
              entry && diagrams ? { ...diagrams, markdown: text, entry } : null
            }
          >
            <Markdown
              remarkPlugins={plugins}
              disallowedElements={["img", "a"]}
              unwrapDisallowed
              skipHtml
              components={REPLY_PARTS}
            >
              {text}
            </Markdown>
          </CompletedReply.Provider>
        </LeadTo>
      ) : (
        <span className="chat-thinking" aria-label="Writing">
          <i /> <i /> <i />
        </span>
      )}
      {!!passages?.length && <Cited passages={passages} />}
      {children}
    </div>
  );
}

/** The pages a reply drew on, each to add to the Concept, so that what is written there later draws on it too. */
function PagesGiven({
  passages,
  asked,
  concept,
  add,
}: {
  passages: PassageView[];
  /** The pages in the message replied to: the reply may not have cited them. */
  asked: string[];
  concept: Concept;
  add: (url: string) => Promise<void>;
}) {
  const [adding, setAdding] = useState<string | null>(null);
  const [problem, setProblem] = useState("");
  const given = new Map(
    passages
      .filter((p) => sourceIdOf(p) === "pages")
      .flatMap((p) => {
        const link = linkOf(p);
        return link ? [[link, p.title] as const] : [];
      }),
  );
  for (const url of asked)
    if (!given.has(url)) given.set(url, readableUrl(url));
  if (!given.size) return null;
  return (
    <ul className="pages-given">
      {[...given].map(([url, title]) => (
        <li key={url}>
          <cite>{title}</cite>{" "}
          {concept.pages?.some((p) => p.url === url) ? (
            <span role="status">Added to {concept.name}</span>
          ) : (
            <button
              className="chat-explore"
              disabled={adding !== null}
              onClick={() => {
                setAdding(url);
                setProblem("");
                void add(url)
                  .catch((e: unknown) =>
                    setProblem(
                      e instanceof ConceptError
                        ? e.message
                        : "That page couldn't be added.",
                    ),
                  )
                  .finally(() => setAdding(null));
              }}
            >
              {adding === url ? "Adding…" : "Add to topic"}
            </button>
          )}
        </li>
      ))}
      {problem && <li role="alert">{problem}</li>}
    </ul>
  );
}

/** What a reply drew on, by the numbers in its text. */
function Cited({ passages }: { passages: PassageView[] }) {
  return (
    <details className="chat-cited">
      <summary>
        Drawn from{" "}
        {passages.length === 1 ? "1 passage" : `${passages.length} passages`}
      </summary>
      <ol>
        {passages.map((p) => {
          const link = linkOf(p);
          return (
            <li key={p.number} value={p.number}>
              <cite>{p.title}</cite>
              {p.heading && `, ${p.heading}`}
              {p.byline && ` · ${p.byline}`}
              {link && (
                <>
                  {" "}
                  <a href={link} target="_blank" rel="noopener noreferrer">
                    Open
                  </a>
                </>
              )}
            </li>
          );
        })}
      </ol>
    </details>
  );
}
