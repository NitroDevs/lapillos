import { CompletedSection, SectionCode } from "./Diagram";
import { mayHoldMermaid } from "./mermaidFence";
import { JourneyAssets } from "./JourneyAssets";
import { LinkedPages } from "./LinkedPages";
import { Dots, Menu, type MenuItem } from "./Menu";
import { PdfChoice } from "./PdfChoice";
import { CloseButton } from "./CloseButton";
import {
  createContext,
  memo,
  useCallback,
  useContext,
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import { flushSync } from "react-dom";
import { useViewportStore, type Node, type NodeProps } from "@xyflow/react";
import Markdown from "react-markdown";
import remarkGfm from "remark-gfm";
import { askLine, askName, isOpenAsk } from "./agentAsks";
import { StoneActionsContext, type CardPanel, type CardTab } from "./actions";
import {
  LONGEST_QUESTION,
  type AssetView,
  type JourneyLinkView,
  type SectionView,
  type VersionView,
  type Visibility,
} from "./ai";
import {
  citedArticles,
  dayOf,
  isPersonalFromPdf,
  numberOffsets,
  remarkCitations,
  sourceLabel,
  writerLabel,
  writtenLabel,
} from "./citations";
import { dailyCapMessage, useDailyCap, type DailyCapReached } from "./dailyCap";
import { HighlightButton, HighlightLink } from "./Highlight";
import { rehypeHighlights } from "./highlights";
import { pick } from "./layout";
import { addsText, onOpenBridge, type Concept } from "./journey";
import { prefersReducedMotion } from "./motion";
import { ago } from "./shelf";
import {
  CitationNote,
  citingSentence,
  noteAt,
  passageLabel,
  sameCitation,
  showInSources,
  showInText,
  SourceList,
  type Noted,
} from "./Sources";

export interface CardLink {
  id: string;
  otherId: string;
  otherName: string;
  label: string;
  outgoing: boolean;
}

export interface StoneData extends Record<string, unknown> {
  concept: Concept;
  isOpen: boolean;
  isCursor: boolean;
  folded: boolean;
  /** Related Topics not yet explored. */
  unexplored: number;
  /** How many stones its branch has beyond it. The start's isn't collapsed, and has 0. */
  beyond: number;
  /** Those stones are hidden behind this one. */
  collapsed: boolean;
  /** For a Related Topic whose name is already a Concept elsewhere. */
  alreadyOnMap: boolean;
  links: CardLink[];
  /** Its Related Topics, when there is no room to see them beside the card. */
  topics: Concept[];
  /** How many Cross-links the pebble is marked with. */
  crossLinks: number;
  /** Says how long ago it was explored, in place of its summary. */
  showAge: boolean;
  goal: string | null;
  /** Dropped back, because another Concept is in focus. */
  dimmed: boolean;
  /** The colour of the Era the map shows, as the Timeline has it, where this is one of its stones. */
  era: CSSProperties | null;
  /** The journey writes from Wikipedia's passages. */
  usesWikipedia: boolean;
  /** The journey writes from the reader's Zotero library. */
  usesZotero: boolean;
  /** Who is reading now, when they are named. */
  reader: string | null;
  /** The Person reading now. */
  readerId: string | null;
}
export type StoneNodeType = Node<StoneData, "stone">;

/** Below this zoom a card is too small to read, so it shows its title instead. */
const READABLE_ZOOM = 0.62;

export const StoneNode = ({ data }: NodeProps<StoneNodeType>) => {
  const { concept, isOpen, folded, alreadyOnMap } = data;
  const isTopic = concept.status === "Unexplored" && !isOpen && !folded;
  return (
    <>
      <StoneFace {...data} />
      {/* Beside the stone, which cuts off whatever reaches past its edge. */}
      {isTopic && !alreadyOnMap && <ForLater concept={concept} />}
      {isTopic && <DropTopic concept={concept} />}
      {!isOpen && !folded && data.beyond > 0 && <BranchToggle {...data} />}
    </>
  );
};

/** On the edge its branch grows from: hides the branch, or says how many Concepts are hidden and shows them. */
function BranchToggle({ concept, beyond, collapsed }: StoneData) {
  const actions = useContext(StoneActionsContext);
  const what = `${beyond} Concept${beyond > 1 ? "s" : ""}`;
  return (
    <button
      className="branch-toggle"
      data-side={concept.side}
      data-collapsed={collapsed || undefined}
      aria-expanded={!collapsed}
      aria-label={collapsed ? `Show ${what}` : `Hide ${what}`}
      aria-description={`Grown from ${concept.name}`}
      data-tip={collapsed ? `Show ${what}` : `Hide ${what}`}
      data-key="B"
      onClick={() => actions.toggleBranch(concept.id)}
    >
      {collapsed ? `+${beyond}` : "−"}
    </button>
  );
}

/** Deletes a Related Topic, and what grew from it, after asking. Its journey's owner only. */
function DropTopic({ concept }: { concept: Concept }) {
  const actions = useContext(StoneActionsContext);
  if (!actions.isOwner || concept.busy || concept.status === "Loading")
    return null;
  return (
    <button
      className="drop-topic"
      aria-label={`Delete ${concept.name}…`}
      data-tip="Delete…"
      onClick={() => actions.deleteConcept(concept.id)}
    >
      <TrashIcon />
    </button>
  );
}

const TrashIcon = () => (
  <svg viewBox="0 0 16 16" aria-hidden="true">
    <path d="M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5M6.8 7v3.8M9.2 7v3.8" />
  </svg>
);

const StoneFace = memo(function StoneFace(data: StoneData) {
  const { concept, isOpen, isCursor, folded, dimmed, era } = data;
  // An open Concept can be Unexplored when writing it failed. It still looks like a card.
  const isTopic = concept.status === "Unexplored" && !isOpen;
  const card = useLingering(isOpen, 260);
  const { setHover, journeyLinks, litBridgeId, openBridges } =
    useContext(StoneActionsContext);
  const journeys = journeysAt(journeyLinks, concept.id);
  return (
    <div
      className="stone"
      data-status={
        concept.status === "Unexplored" && isOpen ? "Failed" : concept.status
      }
      data-tone={concept.tone}
      data-shape={pick(concept.id, 5)}
      data-open={isOpen || undefined}
      data-cursor={isCursor || undefined}
      data-folded={folded || undefined}
      data-dimmed={dimmed || undefined}
      data-era={era ? "" : undefined}
      style={era ?? undefined}
      data-journeys={journeys.out || journeys.in ? true : undefined}
      data-bridge={onOpenBridge(concept, openBridges) || undefined}
      data-lit={
        (onOpenBridge(concept, openBridges) &&
          concept.bridgeId === litBridgeId) ||
        undefined
      }
      // Not onPointerEnter, which also fires when the map moves a stone under a pointer lying still.
      onPointerMove={() => setHover(concept.id)}
      onPointerLeave={() => setHover(null)}
    >
      {isTopic ? <TopicFace {...data} /> : <PebbleFace {...data} />}
      {card && <CardFace {...data} />}
    </div>
  );
});

/** Stays true for a moment after `on` ends, so the content can fade out. */
function useLingering(on: boolean, ms: number) {
  const [lingering, setLingering] = useState(on);
  useEffect(() => {
    if (on) return setLingering(true);
    const timer = setTimeout(() => setLingering(false), ms);
    return () => clearTimeout(timer);
  }, [on, ms]);
  return on || lingering;
}

/** Measure at the largest zoomed-out size once per name, never on each camera move. */
function StoneName({ name, topic = false }: { name: string; topic?: boolean }) {
  const ref = useRef<HTMLSpanElement>(null);
  useLayoutEffect(() => {
    const title = ref.current!;
    const fit = () => {
      // Leave room for the rounded ends and, on explored stones, the marks.
      const height = topic ? 54 : 84;
      let low = 8;
      let high = topic ? 26 : 29;
      while (low < high) {
        const size = Math.ceil((low + high) / 2);
        title.style.fontSize = `${size}px`;
        if (title.offsetHeight <= height) low = size;
        else high = size - 1;
      }
      title.style.removeProperty("font-size");
      title.style.setProperty("--title-limit", `${low}px`);
    };
    fit();
    if (document.fonts.status === "loading") {
      void document.fonts.ready.then(() => {
        if (ref.current === title) fit();
      });
    }
  }, [name, topic]);
  return (
    <span className="name" ref={ref}>
      {name}
    </span>
  );
}

function TopicFace({ concept, folded, alreadyOnMap }: StoneData) {
  const capped = useDailyCap();
  const actions = useContext(StoneActionsContext);
  return (
    <button
      className="face topic"
      data-asked={!!actions.askedOf(concept.id) || undefined}
      data-failed={!!concept.error || undefined}
      data-stone={concept.id}
      tabIndex={folded ? -1 : 0}
      // Still reached by the arrow keys, to read what it is about.
      aria-disabled={!actions.canEdit || undefined}
      onFocus={() => actions.setCursor(concept.id)}
      onClick={(e) =>
        e.ctrlKey || e.metaKey
          ? actions.exploreInBackground(concept.id)
          : actions.open(concept.id)
      }
    >
      <StoneName name={concept.name} topic />
      <span className="why">
        {concept.error
          ? capped
            ? "Couldn't be written."
            : "Couldn't be written. Click to try again."
          : alreadyOnMap
            ? "Already on your map"
            : (actions.askedOf(concept.id) ?? concept.why)}
      </span>
    </button>
  );
}

/** Does what Ctrl-click does, for a reader without the key. */
function ForLater({ concept }: { concept: Concept }) {
  const actions = useContext(StoneActionsContext);
  if (!actions.canEdit) return null;
  return (
    <button
      className="for-later"
      data-side={concept.side}
      aria-label={`Explore ${concept.name} for later`}
      onClick={() => actions.exploreInBackground(concept.id)}
    >
      For later
    </button>
  );
}

/** Why a Concept's last request failed. After a Daily cap, only while the cap still holds. */
const whyFailed = (concept: Concept, capped: DailyCapReached | null) =>
  !concept.dailyCap
    ? concept.error
    : capped
      ? dailyCapMessage(capped)
      : "The daily cap for AI writing was reached. You can write again now.";

/** What a Related Topic listed in the card says about itself. */
function aboutTopic(topic: Concept, capped: boolean) {
  if (topic.error)
    return capped
      ? "Couldn't be written."
      : "Couldn't be written. Choose it to try again.";
  if (topic.status === "Unexplored") return topic.why;
  if (topic.status === "Loading") return "Being written…";
  return topic.opened ? topic.summary || topic.why : <b>Ready to read</b>;
}

function PebbleFace({
  concept,
  isOpen,
  folded,
  unexplored,
  crossLinks,
  showAge,
  goal,
  reader,
  readerId,
}: StoneData) {
  const actions = useContext(StoneActionsContext);
  const isNew = concept.status === "Reading" && !concept.opened;
  const kept = actions.assets.filter((a) =>
    a.concepts.some((c) => c.id === concept.id),
  ).length;
  const { out: startedHere, in: startedFrom } = journeysAt(
    actions.journeyLinks,
    concept.id,
  );
  // Through a public link nobody is reading as themself, and no names are given.
  const isYours =
    !actions.isPublic &&
    ["Section", "Highlight", "Chat", "Loose"].includes(concept.origin);
  // In a journey another reader shared, what they thought of carries their name. The Person who made it says whose it
  // is; without one, as in an imported journey, the name does.
  const byOther = concept.readerId
    ? concept.readerId !== readerId
      ? concept.reader || "Another reader"
      : null
    : concept.reader && concept.reader !== reader
      ? concept.reader
      : null;
  const byAgent = concept.origin === "Agent";
  return (
    <button
      className="face pebble"
      data-stone={isOpen ? undefined : concept.id}
      tabIndex={isOpen || folded ? -1 : 0}
      aria-hidden={isOpen || folded}
      onFocus={() => actions.setCursor(concept.id)}
      onClick={() => actions.open(concept.id)}
    >
      <StoneName name={concept.name} />
      <span className="summary" data-age={showAge || undefined}>
        {concept.status === "Loading"
          ? "Loading…"
          : showAge && concept.exploredAt
            ? `Explored ${ago(concept.exploredAt)}`
            : concept.summary || concept.why || goal}
      </span>
      {(isNew ||
        isYours ||
        byAgent ||
        unexplored > 0 ||
        crossLinks > 0 ||
        kept > 0 ||
        startedHere > 0 ||
        startedFrom) && (
        <span className="marks">
          {isYours && (
            <span
              className="yours"
              data-tip={
                byOther
                  ? `${byOther} thought of this one`
                  : "You thought of this one"
              }
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path d="M2.6 13.4l.8-3.3 7.4-7.4 2.5 2.5-7.4 7.4z" />
              </svg>
              {byOther ?? "Yours"}
            </span>
          )}
          {byAgent && (
            <span
              className="yours by-agent"
              data-tip={
                actions.isPublic
                  ? "An agent added this one"
                  : byOther
                    ? `${byOther}’s agent added this one`
                    : "Your agent added this one"
              }
            >
              <AgentIcon />
              Agent
            </span>
          )}
          {isNew && <span className="new">Ready to read</span>}
          {!isNew && unexplored > 0 && (
            <span
              className="grit"
              aria-label={`${unexplored} Related Topics not explored yet`}
            >
              {Array.from({ length: Math.min(unexplored, 8) }, (_, i) => (
                <i key={i} />
              ))}
            </span>
          )}
          {crossLinks > 0 && (
            <span
              className="link-mark"
              role="img"
              aria-label={`${crossLinks} Cross-link${crossLinks > 1 ? "s" : ""}`}
            >
              <svg viewBox="0 0 20 12" aria-hidden="true">
                <path d="M3 9Q10 -3 17 9" />
                <circle cx="3" cy="9" r="2.4" />
                <circle cx="17" cy="9" r="2.4" />
              </svg>
              {crossLinks}
            </span>
          )}
          {kept > 0 && (
            <span
              className="asset-mark"
              role="img"
              aria-label={`${kept} Asset${kept > 1 ? "s" : ""}`}
              data-tip={`${kept} Asset${kept > 1 ? "s" : ""} kept with it`}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <rect x="2" y="3" width="12" height="10" rx="2" />
                <path d="M2.5 11l3.3-3.3 2.6 2.6 1.9-1.9 3.2 3" />
              </svg>
              {kept}
            </span>
          )}
          {startedHere > 0 && (
            <span
              className="journey-mark"
              role="img"
              aria-label={`${startedHere} journey${startedHere > 1 ? "s" : ""} started here`}
              data-tip={`${startedHere === 1 ? "A journey was" : `${startedHere} journeys were`} started here`}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path d="M3 13L13 3M7 3h6v6" />
              </svg>
              {startedHere > 1 && startedHere}
            </span>
          )}
          {startedFrom && (
            <span
              className="journey-mark"
              role="img"
              aria-label={`Started from ${startedFrom.name}, in another journey`}
              data-tip={`Started from ${startedFrom.name}${startedFrom.journeyName && startedFrom.journeyName !== startedFrom.name ? `, in ${startedFrom.journeyName}` : ""}`}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path d="M13 3L3 13M3 7v6h6" />
              </svg>
            </span>
          )}
        </span>
      )}
    </button>
  );
}

const scrollMemory = new Map<string, number>();

const TABS: { id: CardTab; name: string }[] = [
  { id: "read", name: "Read" },
  { id: "sources", name: "Sources" },
  { id: "assets", name: "Assets" },
];

/** An agent's mark: a spark, for what an agent such as Claude Code wrote or added. */
const AgentIcon = () => (
  <svg viewBox="0 0 16 16" aria-hidden="true">
    <path d="M8 1.8l1.5 4.7 4.7 1.5-4.7 1.5L8 14.2l-1.5-4.7L1.8 8l4.7-1.5z" />
  </svg>
);

function CardFace({
  concept,
  isOpen,
  links,
  topics,
  usesWikipedia,
  usesZotero,
  readerId,
}: StoneData) {
  const actions = useContext(StoneActionsContext);
  const capped = useDailyCap();
  const body = useRef<HTMLDivElement>(null);
  /** The position of the Section the reader asked for, while it should be brought into view. */
  const follow = useRef<number | null>(null);
  const tooFar = useViewportStore((s) => s.transform[2] < READABLE_ZOOM);
  const loading = concept.status === "Loading";
  const reading = concept.status === "Reading";
  const followUp =
    actions.followUps.findLast(
      (a) => a.conceptIds.includes(concept.id) && isOpenAsk(a),
    ) ?? actions.followUps.findLast((a) => a.conceptIds.includes(concept.id));
  const waiting = followUp && isOpenAsk(followUp);
  const disabled =
    !reading || !!concept.busy || !actions.agentReady || !!waiting;
  const sections = concept.sections ?? [];
  const offsets = numberOffsets(sections);
  const articles = citedArticles(sections);
  const ownTopic = useCallback(
    (section: number) => actions.openAsTopic(concept.id, section),
    [actions, concept.id],
  );
  const panel =
    reading && actions.panel?.conceptId === concept.id ? actions.panel : null;
  const sourceCount = articles.length + (concept.pages?.length ?? 0);
  // A tab that could only ever be empty isn't offered.
  const tabs = TABS.filter(
    ({ id }) =>
      (id !== "sources" || sourceCount > 0 || actions.usesSources) &&
      (id !== "assets" || !actions.isPublic || actions.assets.length > 0),
  );
  const tab = tabs.find((t) => t.id === panel?.tab)?.id ?? "read";
  /** How Assets was last opened here. It stays while the reader looks at another tab, with what was chosen in it. */
  const [assetsAsked, setAssetsAsked] = useState<CardPanel | null>(null);
  if (panel?.tab === "assets") {
    if (
      !assetsAsked ||
      (panel.opened !== undefined && panel.opened !== assetsAsked.opened)
    )
      setAssetsAsked(panel);
  } else if (assetsAsked && !isOpen) setAssetsAsked(null);
  const panelId = useId();
  const startingImage =
    concept.parentId === null && isOpen
      ? actions.assets.find(
          (a) =>
            a.kind === "Image" &&
            !a.fileMissing &&
            a.concepts.some((c) => c.id === concept.id),
        )
      : undefined;
  const sourcesPanel = useRef<HTMLDivElement>(null);
  /** What has the keyboard under Sources. A Passage that goes from there takes it along. */
  const inSources = useRef<HTMLElement | null>(null);
  useLayoutEffect(() => {
    if (!inSources.current || inSources.current.isConnected) return;
    inSources.current = null;
    if (document.activeElement === document.body)
      sourcesPanel.current?.focus({ preventScroll: true });
  });
  const counts: Record<CardTab, number> = {
    read: 0,
    sources: sourceCount,
    assets: actions.assets.filter((a) =>
      a.concepts.some((c) => c.id === concept.id),
    ).length,
  };
  const { showPanel } = actions;
  // The tab has to be showing before anything in it can be scrolled to.
  const readWhole = useCallback(
    (number: number) => {
      flushSync(() => showPanel(concept.id, "sources"));
      showInSources(sourcesPanel.current!, number);
    },
    [showPanel, concept.id],
  );
  const backToText = (number: number) => {
    flushSync(() => showPanel(concept.id, "read"));
    showInText(body.current!, number);
  };
  /** Asks for more text, and goes to where it will be. */
  const askHere = (...asked: Parameters<typeof actions.ask>) => {
    showPanel(concept.id, "read");
    return actions.ask(...asked);
  };
  /** Goes up as the picture has gone, which moves the text beside it. */
  const [settled, setSettled] = useState(0);
  const illustrationsGone = useCallback(() => setSettled((n) => n + 1), []);
  const extraText = sections
    .slice(1)
    .map((s) => s.text)
    .join("");

  useLayoutEffect(() => {
    body.current!.scrollTop = scrollMemory.get(concept.id) ?? 0;
  }, [concept.id, tab]);

  useEffect(() => {
    if (isOpen) body.current?.focus({ preventScroll: true });
  }, [isOpen]);

  // "Tell me more" or a question brings the start of its new text to the top, until the reader scrolls somewhere
  // else. Following the end instead would carry a long answer's beginning out of sight.
  useEffect(() => {
    const added =
      follow.current === null
        ? null
        : body.current!.querySelectorAll(":scope > section")[follow.current];
    if (added) {
      const top =
        added.getBoundingClientRect().top -
        body.current!.getBoundingClientRect().top;
      body.current!.scrollTo({
        top: body.current!.scrollTop + top - 8,
        behavior: prefersReducedMotion() ? "auto" : "smooth",
      });
    }
    if (!addsText(concept.busy)) follow.current = null;
  }, [concept.busy, extraText]);

  return (
    <article
      className={`face card ${tooFar ? "far" : "nowheel nopan"}`}
      aria-label={concept.name}
      aria-hidden={!isOpen}
      onKeyDown={(e) => {
        // Steps back to the text before it steps back to the map.
        if (e.key !== "Escape" || tab === "read") return;
        if ((e.target as HTMLElement).closest("select, input, dialog")) return;
        e.nativeEvent.stopPropagation();
        flushSync(() => showPanel(concept.id, "read"));
        body.current!.focus({ preventScroll: true });
      }}
    >
      <header>
        <div className="heading">
          <h1>{concept.name}</h1>
          {concept.otherNames && concept.otherNames.length > 0 && (
            <p className="other-names">
              Also called {concept.otherNames.join(", ")}
            </p>
          )}
        </div>
        {/* Text that is there to read says so itself. */}
        <span className={reading ? "unseen" : "status"} role="status">
          {!reading && concept.error ? "Not written" : concept.status}
        </span>
        <div className="card-tools">
          {actions.tall !== undefined && (
            <button
              className="icon-button"
              aria-label={actions.tall ? "Shorter panel" : "Full height"}
              data-tip={actions.tall ? "Shorter panel" : "Full height"}
              onClick={actions.toggleTall}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path
                  d={
                    actions.tall
                      ? "M8 1.5v4.7M5.6 4L8 6.4 10.4 4M8 14.5V9.8M5.6 12L8 9.6l2.4 2.4"
                      : "M8 6.4V1.8M5.6 4L8 1.6 10.4 4M8 9.6v4.6M5.6 12L8 14.4l2.4-2.4"
                  }
                />
              </svg>
            </button>
          )}
          {reading && !actions.isPublic && <TopicMenu concept={concept} />}
          <CloseButton
            onClose={actions.showWholeMap}
            label="Close and show the whole map"
          />
        </div>
      </header>

      {reading && (
        <div
          className="card-tabs"
          role="tablist"
          aria-label="Parts of this Concept"
          onKeyDown={(e) => {
            const at = tabs.findIndex((t) => t.id === tab);
            const to = {
              ArrowLeft: at - 1,
              ArrowRight: at + 1,
              Home: 0,
              End: tabs.length - 1,
            }[e.key];
            if (to === undefined) return;
            // The map would go to the next stone.
            e.nativeEvent.stopPropagation();
            e.preventDefault();
            const all = [...e.currentTarget.children] as HTMLElement[];
            const next = (to + tabs.length) % tabs.length;
            actions.showPanel(concept.id, tabs[next].id);
            all[next].focus();
          }}
        >
          {tabs.map((t) => (
            <button
              key={t.id}
              id={`${panelId}-${t.id}-tab`}
              role="tab"
              aria-selected={t.id === tab}
              aria-controls={`${panelId}-${t.id}`}
              tabIndex={t.id === tab ? 0 : -1}
              onClick={() => actions.showPanel(concept.id, t.id)}
            >
              {t.name}
              {counts[t.id] > 0 && (
                <span className="count">{counts[t.id]}</span>
              )}
            </button>
          ))}
        </div>
      )}

      <div
        className="text"
        ref={body}
        id={`${panelId}-read`}
        role={reading ? "tabpanel" : undefined}
        aria-labelledby={reading ? `${panelId}-read-tab` : undefined}
        hidden={tab !== "read"}
        tabIndex={0}
        data-stone={isOpen && tab === "read" ? concept.id : undefined}
        onFocus={() => actions.setCursor(concept.id)}
        onScroll={(e) =>
          scrollMemory.set(concept.id, e.currentTarget.scrollTop)
        }
        onWheel={() => (follow.current = null)}
        onPointerDown={() => (follow.current = null)}
        data-rewriting={concept.rewriting ? true : undefined}
      >
        {actions.staleDiagram === concept.id && (
          <div role="alert" className="stale-diagram">
            The Section changed. Nothing was saved. Choose the Diagram again.
            <button onClick={actions.dismissStaleDiagram}>Dismiss</button>
          </div>
        )}
        {actions.merged?.conceptId === concept.id && (
          <p className="notice good" role="status">
            “{actions.merged.name}” is merged into this Concept.
            {actions.merged.nothingToAdd &&
              " It brought no new links to explored Concepts, so there was no Section to add."}
          </p>
        )}
        {concept.busy === "tieTogether" && (
          <p className="rewriting" role="status">
            Adding a Section on its new links, at the end…
          </p>
        )}
        {concept.rewriting && (
          <p className="rewriting" role="status">
            Writing afresh: part {concept.rewriting.part + 1} of{" "}
            {concept.rewriting.of}… The text below stays until the new one is
            whole.
          </p>
        )}
        {!sections.length && !concept.error && (
          <div className="gathering">
            <span aria-hidden="true">
              <i /> <i /> <i />
            </span>
            {(usesWikipedia || usesZotero) && loading && (
              <span className="reading-sources">
                Reading{" "}
                {[usesWikipedia && "Wikipedia", usesZotero && "your library"]
                  .filter(Boolean)
                  .join(" and ")}
                …
              </span>
            )}
          </div>
        )}
        {startingImage && (
          <button
            type="button"
            className="starting-image"
            onClick={() => showPanel(concept.id, "assets")}
            aria-label={`View ${startingImage.title} in Assets`}
          >
            <img
              src={startingImage.url}
              alt={startingImage.title}
              draggable={false}
            />
          </button>
        )}
        <FoldsAway onGone={illustrationsGone}>
          {sections[0]?.asset && (
            <Picture key={sections[0].asset.url} asset={sections[0].asset} />
          )}
        </FoldsAway>
        <FoldsAway onGone={illustrationsGone}>
          {sections[0]?.media && sections[0].media.length > 0 && (
            <Media media={sections[0].media} />
          )}
        </FoldsAway>
        {sections.map((section, i) => {
          const last = i === sections.length - 1;
          return (
            <Section
              key={i}
              section={section}
              offset={offsets[i]}
              settled={settled}
              showing={tab === "read"}
              arriving={last && (loading || addsText(concept.busy))}
              onReadWhole={readWhole}
              // The first is what the Concept itself is about.
              onOwnTopic={
                i > 0 && reading && (actions.canEdit || section.topic)
                  ? ownTopic
                  : undefined
              }
              position={i}
              busy={!!concept.busy}
              conceptId={concept.id}
              readerId={readerId}
            />
          );
        })}
        {isOpen && reading && actions.canEdit && (
          <HighlightButton
            key={concept.id}
            conceptId={concept.id}
            body={body}
            busy={!!concept.busy}
          />
        )}
        {concept.error && (
          <div className="failure" role="alert">
            <p>
              <strong>
                {concept.unwritten
                  ? "The Concepts are merged, but the AI’s writing failed."
                  : reading
                    ? "That didn't work."
                    : "This couldn't be written."}
              </strong>{" "}
              {whyFailed(concept, capped)}
            </p>
            {((!reading && !capped) ||
              (concept.unwritten && !capped) ||
              concept.outOfQuota) && (
              <div className="failure-actions">
                {concept.unwritten && !capped && actions.canEdit && (
                  <button
                    className="button small"
                    disabled={!!concept.busy}
                    onClick={() =>
                      actions.writeMerged(concept.id, concept.unwritten!)
                    }
                  >
                    {concept.unwritten.how === "section"
                      ? "Add the Section again"
                      : "Write it afresh again"}
                  </button>
                )}
                {!reading && !capped && actions.canEdit && (
                  <button
                    className="button small"
                    onClick={() => actions.open(concept.id)}
                  >
                    Try again
                  </button>
                )}
                {concept.outOfQuota && (
                  <button
                    className="button small"
                    onClick={actions.chooseModel}
                  >
                    Choose another model
                  </button>
                )}
              </div>
            )}
          </div>
        )}
        {reading && (
          <footer>
            {topics.length > 0 && (
              <nav className="topics" aria-label="Related topics">
                <h2>Related topics</h2>
                {topics.map((t) => (
                  <div key={t.id}>
                    <button
                      onClick={() => actions.open(t.id)}
                      aria-disabled={
                        (!actions.canEdit && t.status === "Unexplored") ||
                        undefined
                      }
                    >
                      <strong>{t.name}</strong>
                      <span>
                        {actions.askedOf(t.id) ?? aboutTopic(t, !!capped)}
                      </span>
                    </button>
                    {t.status === "Unexplored" && <ForLater concept={t} />}
                  </div>
                ))}
              </nav>
            )}
            {links.length > 0 && (
              <div className="links">
                <h2>Also connected to</h2>
                <ul>
                  {links.map((l) => (
                    <li key={l.id}>
                      {l.outgoing ? (
                        <span>
                          {concept.name} {l.label}{" "}
                        </span>
                      ) : null}
                      <button
                        onClick={() => actions.open(l.otherId)}
                        onPointerEnter={() => actions.pointAtLink(l.id)}
                        onPointerLeave={() => actions.pointAtLink(null)}
                        onFocus={() => actions.pointAtLink(l.id)}
                        onBlur={() => actions.pointAtLink(null)}
                      >
                        {l.otherName}
                      </button>
                      {l.outgoing ? null : (
                        <span>
                          {" "}
                          {l.label} {concept.name}
                        </span>
                      )}
                    </li>
                  ))}
                </ul>
              </div>
            )}
            <JourneyLinks concept={concept} />
            <p className="provenance">
              <span className="source">{sourceLabel(sections)}</span>{" "}
              <span className="written">{writtenLabel(sections)}</span>
            </p>
            {!actions.isPublic && (
              <TextVersions concept={concept} isOpen={isOpen} />
            )}
          </footer>
        )}
      </div>

      {reading && (
        <div
          className="text"
          ref={sourcesPanel}
          id={`${panelId}-sources`}
          role="tabpanel"
          aria-labelledby={`${panelId}-sources-tab`}
          hidden={tab !== "sources"}
          tabIndex={0}
          data-stone={isOpen && tab === "sources" ? concept.id : undefined}
          onFocus={(e) => {
            inSources.current = e.target;
            actions.setCursor(concept.id);
          }}
          onBlur={(e) => {
            // It keeps the keyboard while another window is used.
            if (document.activeElement !== e.target) inSources.current = null;
          }}
        >
          <div className="card-panel">
            {!!concept.pages?.length && (
              <LinkedPages conceptId={concept.id} pages={concept.pages} />
            )}
            {articles.length > 0 ? (
              <SourceList articles={articles} onShowInText={backToText} />
            ) : (
              <p>Nothing is cited in the text yet. {sourceLabel(sections)}</p>
            )}
          </div>
        </div>
      )}
      {reading && assetsAsked && (
        <div
          className="text"
          id={`${panelId}-assets`}
          role="tabpanel"
          aria-labelledby={`${panelId}-assets-tab`}
          hidden={tab !== "assets"}
          tabIndex={0}
          data-stone={isOpen && tab === "assets" ? concept.id : undefined}
          onFocus={() => actions.setCursor(concept.id)}
        >
          <div className="card-panel">
            <JourneyAssets
              key={assetsAsked.opened}
              concept={concept}
              showing={tab === "assets"}
              savedId={assetsAsked.savedId}
              selectedId={assetsAsked.selectedId}
              whole={assetsAsked.whole}
              place={assetsAsked.place}
              onBackToText={() => {
                flushSync(() => showPanel(concept.id, "read"));
                body.current!.focus({ preventScroll: true });
              }}
            />
          </div>
        </div>
      )}

      {actions.canEdit && tab === "read" && (actions.withAgent || waiting) && (
        <div className="agent-follow-up">
          <span role="status">
            {followUp ? (
              <>
                {askName(followUp, concept.name)} · {askLine(followUp)}
              </>
            ) : (
              "Your agent will answer here."
            )}
          </span>
          {waiting && (
            <button onClick={() => actions.cancelAsk(followUp.id)}>
              Cancel
            </button>
          )}
        </div>
      )}
      {actions.canEdit ? (
        // Kept while another tab shows, with a question half typed in it.
        <div className="asks" hidden={tab !== "read"}>
          {!actions.withAgent &&
            capped &&
            !(concept.error && concept.dailyCap) && (
              <p className="capped" role="status">
                {dailyCapMessage(capped)}
              </p>
            )}
          <QuestionBox
            asking={concept.busy === "question"}
            failed={concept.error !== null}
            disabled={disabled}
            conceptId={concept.id}
            onAsk={(question, documents) => {
              follow.current = sections.length;
              return askHere(concept.id, "question", {
                question,
                ...(documents.length > 0 && { documents }),
              });
            }}
          />
          <button
            disabled={disabled}
            onClick={() => {
              follow.current = sections.length;
              void askHere(concept.id, "tellMeMore");
            }}
          >
            {concept.busy === "tellMeMore" ? "Adding more…" : "Tell me more"}
          </button>
          <button
            disabled={disabled}
            onClick={() => void askHere(concept.id, "moreTopics")}
          >
            {concept.busy === "moreTopics" ? "Finding topics…" : "More topics"}
          </button>
          {actions.canChat && <ChatButton disabled={!reading} />}
        </div>
      ) : (
        <div className="asks read-only" hidden={tab !== "read"}>
          <p>
            {actions.isPublic
              ? actions.fromList
                ? "On the Public list, to read."
                : "Shared by its link, to read."
              : actions.lockedBy
                ? `${actions.lockedBy} locked it for editing, so it can’t be added to until it is unlocked.`
                : "Shared with you to read, so it can’t be added to."}
          </p>
          {actions.canChat && capped && (
            <p className="capped" role="status">
              {dailyCapMessage(capped)}
            </p>
          )}
          {actions.canChat && <ChatButton disabled={!reading} />}
        </div>
      )}

      <div className="title-from-afar" aria-hidden="true">
        {concept.name}
      </div>
    </article>
  );
}

/** How many journeys were started at a Concept, and the link back, when this journey was started from another. */
function journeysAt(links: JourneyLinkView[], conceptId: string) {
  let out = 0;
  let back: JourneyLinkView | undefined;
  for (const l of links) {
    if (l.concept !== conceptId) continue;
    if (l.way === "started") out++;
    else back = l;
  }
  return { out, in: back };
}

/** What can be done with the whole Concept, apart from reading it and asking for more. */
function TopicMenu({ concept }: { concept: Concept }) {
  const actions = useContext(StoneActionsContext);
  const { startJourneyFrom, bridgeFrom } = actions;
  const busy = !!concept.busy;
  const items: MenuItem[] = [];
  if (startJourneyFrom)
    items.push({
      label: "Start a journey from here…",
      onSelect: () => startJourneyFrom(concept.id),
    });
  if (bridgeFrom)
    items.push({
      label: "Another way to…",
      note: "Finds a way to another Concept that the map doesn’t show.",
      onSelect: () => bridgeFrom(concept.id),
    });
  if (actions.canEdit)
    items.push({
      label: "Write afresh",
      note: "The text it has now is kept, to bring back.",
      disabled: busy,
      onSelect: () => {
        actions.showPanel(concept.id, "read");
        actions.refresh(concept.id);
      },
    });
  const { mergeConcept } = actions;
  const undoable = items.length;
  if (mergeConcept)
    items.push({
      label: "Merge with another Concept…",
      apart: undoable > 0,
      danger: true,
      disabled: busy,
      onSelect: () => mergeConcept(concept.id),
    });
  // The starting Concept goes only with the whole journey.
  if (actions.isOwner && concept.parentId !== null)
    items.push({
      label: "Delete…",
      apart: undoable > 0 && !mergeConcept,
      danger: true,
      disabled: busy,
      onSelect: () => actions.deleteConcept(concept.id),
    });
  if (!items.length) return null;
  return (
    <Menu label="More for this Concept" className="topic-menu" items={items}>
      <Dots />
    </Menu>
  );
}

/** The journeys started from a Chat at this Concept, and the one this journey was started from, at its Start. */
function JourneyLinks({ concept }: { concept: Concept }) {
  const actions = useContext(StoneActionsContext);
  const here = actions.journeyLinks.filter((l) => l.concept === concept.id);
  const from = here.find((l) => l.way === "startedFrom");
  const started = here.filter((l) => l.way === "started");
  if (!from && started.length === 0) return null;
  const open = (l: JourneyLinkView) =>
    actions.openJourney(l.journey, l.journeyConcept);
  return (
    <div className="journey-links">
      {from && (
        <p>
          Started from{" "}
          <button className="link" onClick={() => open(from)}>
            {from.name}
          </button>
          {from.journeyName && from.journeyName !== from.name
            ? `, in ${from.journeyName}`
            : null}
        </p>
      )}
      {started.length > 0 && (
        <>
          <h2>Journeys started here</h2>
          <ul>
            {started.map((l) => (
              <li key={l.journey}>
                <button className="link" onClick={() => open(l)}>
                  {l.name}
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}

const timeOf = (date: string) =>
  new Date(date).toLocaleTimeString("en", {
    hour: "numeric",
    minute: "2-digit",
  });

/** The texts it had before, and bringing one back. */
function TextVersions({
  concept,
  isOpen,
}: {
  concept: Concept;
  isOpen: boolean;
}) {
  const actions = useContext(StoneActionsContext);
  const [versions, setVersions] = useState<VersionView[] | null>(null);
  const [showing, setShowing] = useState(false);
  const busy = !!concept.busy;
  // Asked again whenever the text changes.
  const written = concept.sections?.map((s) => s.writtenAt).join() ?? "";

  useEffect(() => {
    if (!isOpen || busy) return;
    let gone = false;
    actions
      .versionsOf(concept.id)
      .then((v) => !gone && setVersions(v), console.warn);
    return () => {
      gone = true;
    };
  }, [actions, busy, concept.id, concept.version, isOpen, written]);

  const earlier = versions?.filter((v) => !v.current).length ?? 0;
  if (earlier === 0) return null;
  return (
    <div className="versions">
      <button
        className="button plain small"
        aria-expanded={showing}
        onClick={() => setShowing((s) => !s)}
      >
        {showing
          ? "Hide earlier versions"
          : earlier === 1
            ? "An earlier version"
            : `${earlier} earlier versions`}
      </button>
      {showing && versions && (
        <ol aria-label="Versions of the text">
          {versions.map((v) => (
            <li key={v.version}>
              <span>
                {dayOf(v.writtenAt)}, {timeOf(v.writtenAt)}, by{" "}
                {v.writers
                  .map((w) => writerLabel(w.model, w.provider))
                  .join(" and ")}
              </span>
              {v.current ? (
                <em>Showing now</em>
              ) : !actions.canEdit ? null : (
                <button
                  className="button plain small"
                  disabled={busy}
                  onClick={() => actions.restore(concept.id, v.version)}
                >
                  Bring back
                </button>
              )}
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}

/**
 * Holds the picture beside the text, or its sounds, films and documents. They go with the last citation of their
 * article, maybe while someone reads below them: they then fold away, rather than have the text jump up. Scrolled past,
 * they go at once, and the browser keeps the text in its place. So does a picture the text runs beside, as every line
 * would move again and again.
 */
function FoldsAway({
  children,
  onGone,
}: {
  /** What it holds, or nothing once that goes. */
  children: React.ReactNode;
  onGone: () => void;
}) {
  const [shown, setShown] = useState(children);
  if (children && children !== shown) setShown(children);
  const holder = useRef<HTMLDivElement>(null);
  const isGoing = !children && !!shown;
  useLayoutEffect(() => {
    if (!isGoing) return;
    const what = holder.current!.firstElementChild as HTMLElement | null;
    const text = holder.current!.closest<HTMLElement>(".text")!;
    const gone = () => {
      // The keyboard would be nowhere.
      if (what?.contains(document.activeElement))
        text.focus({ preventScroll: true });
      setShown(null);
      onGone();
    };
    if (
      !what ||
      prefersReducedMotion() ||
      what.getBoundingClientRect().bottom <= text.getBoundingClientRect().top ||
      getComputedStyle(what).float !== "none"
    ) {
      gone();
      return;
    }
    const folding = what.animate(
      [
        { height: `${what.offsetHeight}px`, overflow: "clip" },
        { height: 0, marginBlock: 0, opacity: 0, overflow: "clip" },
      ],
      { duration: 420, easing: "ease-in-out", fill: "forwards" },
    );
    folding.onfinish = gone;
    return () => folding.cancel();
  }, [isGoing, onGone]);
  return (
    <div className="folds-away" ref={holder}>
      {children || shown}
    </div>
  );
}

/** The browser loads the image from Wikimedia, as the app keeps only its address. Nothing shows if it can't. */
function Picture({ asset }: { asset: AssetView }) {
  const [failed, setFailed] = useState(false);
  if (failed) return null;
  return (
    <figure
      className="picture"
      data-tall={asset.height > asset.width || undefined}
      style={{ "--ratio": asset.width / asset.height } as React.CSSProperties}
    >
      <img
        src={asset.url}
        width={asset.width}
        height={asset.height}
        alt={`The main image of Wikipedia's article ${asset.article}`}
        referrerPolicy="no-referrer"
        draggable={false}
        onError={() => setFailed(true)}
      />
      <figcaption>
        <a href={asset.pageUrl} target="_blank" rel="noreferrer">
          Image
        </a>
        {asset.author && ` by ${asset.author}`}, {asset.licence}
      </figcaption>
    </figure>
  );
}

/** A file's name from its address, as Wikimedia Commons names it. */
function fileName(url: string) {
  const last = url.split(/[?#]/)[0].split("/").at(-1) ?? url;
  try {
    return decodeURIComponent(last).replaceAll("_", " ");
  } catch {
    return last;
  }
}

/** What a kind of file is called in its credit line. */
const KIND_WORD = { Audio: "Sound", Video: "Film", Document: "Document" };

/**
 * Sounds, films and documents from the article the text draws on. The browser loads them from Wikimedia only when they
 * are played or opened, as the app keeps only their addresses.
 */
function Media({ media }: { media: AssetView[] }) {
  return (
    <ul className="media" aria-label="Sound, film and documents">
      {media.map((m) => (
        <MediaItem key={m.url} item={m} />
      ))}
    </ul>
  );
}

function MediaItem({ item }: { item: AssetView }) {
  /** The browser can't play it, as Safari can't play Ogg: its page on Wikipedia is offered instead. */
  const [unplayable, setUnplayable] = useState(false);
  const kind = item.kind ?? "Image";
  const name = fileName(item.url);
  const credit = (
    <small>
      <a href={item.pageUrl} target="_blank" rel="noopener noreferrer">
        {KIND_WORD[kind as keyof typeof KIND_WORD] ?? "File"}
      </a>
      {item.author && ` by ${item.author}`}, {item.licence}
    </small>
  );
  if (kind === "Document")
    return (
      <li className="document">
        <a href={item.url} target="_blank" rel="noopener noreferrer">
          {name}
          <span>
            {item.mediaType === "application/pdf" || /\.pdf$/i.test(name)
              ? "PDF"
              : "Document"}
          </span>
        </a>
        {credit}
      </li>
    );
  return (
    <li className={kind === "Video" ? "film" : "sound"}>
      <span className="media-name">{name}</span>
      {unplayable ? (
        <p className="unplayable">
          This browser can’t play it.{" "}
          <a href={item.pageUrl} target="_blank" rel="noopener noreferrer">
            Open it on Wikipedia
          </a>
        </p>
      ) : kind === "Video" ? (
        <video
          controls
          preload="none"
          src={item.url}
          width={item.width || undefined}
          height={item.height || undefined}
          aria-label={name}
          onError={() => setUnplayable(true)}
        />
      ) : (
        <audio
          controls
          preload="none"
          src={item.url}
          aria-label={name}
          onError={() => setUnplayable(true)}
        />
      )}
      {credit}
    </li>
  );
}

/** Opens the reader's own Chat about this Concept beside the map, or closes it. */
function ChatButton({ disabled }: { disabled: boolean }) {
  const actions = useContext(StoneActionsContext);
  return (
    <button
      className="chat-toggle"
      disabled={disabled}
      aria-pressed={actions.chatting}
      onClick={actions.toggleChat}
    >
      Chat
    </button>
  );
}

interface QuestionBoxProps {
  asking: boolean;
  failed: boolean;
  disabled: boolean;
  conceptId: string;
  /** With the PDFs to answer it from, by their Asset ids. */
  onAsk: (
    question: string,
    documents: string[],
  ) => Promise<string | undefined> | void;
}

/** Keeps the question until it is answered, so that a failure does not lose it. */
function QuestionBox({
  asking,
  failed,
  disabled,
  conceptId,
  onAsk,
}: QuestionBoxProps) {
  const { journeyId, assets, followUps } = useContext(StoneActionsContext);
  const pdfs = assets.filter((a) => a.kind === "Document");
  const [picked, setDocuments] = useState<string[]>([]);
  // One may have been deleted from the journey since it was chosen.
  const documents = picked.filter((id) => pdfs.some((a) => a.id === id));
  const [choosing, setChoosing] = useState(false);
  const [question, setQuestion] = useState("");
  // Only a successful answer to this box's submission clears its draft. The reader
  // may switch models while waiting, or ask another Question in another tab.
  const [submitted, setSubmitted] = useState<string>();
  const result = followUps.find((a) => a.id === submitted);
  const pending = submitted === "sending" || !!(result && isOpenAsk(result));
  const wasAsking = useRef(false);
  useEffect(() => {
    if (result && !isOpenAsk(result)) setSubmitted(undefined);
    if (result?.state === "done" || (wasAsking.current && !asking && !failed)) {
      setQuestion("");
      setDocuments([]);
    }
    wasAsking.current = asking;
  }, [asking, failed, result]);
  return (
    <>
      <form
        className="question"
        onSubmit={(e) => {
          e.preventDefault();
          if (disabled || pending || !question.trim()) return;
          // Puts a phone's keyboard away, which would cover the answer.
          if (matchMedia("(pointer: coarse)").matches)
            (document.activeElement as HTMLElement).blur();
          setChoosing(false);
          const sent = onAsk(question, documents);
          if (sent) {
            setSubmitted("sending");
            void sent.then(setSubmitted);
          }
        }}
      >
        <input
          type="text"
          value={question}
          onChange={(e) => setQuestion(e.target.value)}
          readOnly={asking || pending}
          maxLength={LONGEST_QUESTION}
          placeholder="Ask a question"
          aria-label="Ask a question about this"
          autoComplete="off"
          enterKeyHint="send"
        />
        <button
          disabled={disabled || pending || !question.trim()}
          aria-label="Ask"
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M8 13V3.5M3.8 7.5L8 3.2l4.2 4.3" />
          </svg>
        </button>
      </form>
      <PdfChoice
        journeyId={journeyId}
        conceptId={conceptId}
        pdfs={pdfs}
        chosen={documents}
        onChange={setDocuments}
        open={choosing}
        onOpen={setChoosing}
        disabled={disabled}
      />
    </>
  );
}

interface SectionProps {
  section: SectionView;
  position: number;
  /** Something about this Concept is being written already. */
  busy: boolean;
  /** Opens the topic of its own, making it the first time. Left out where it cannot be one. */
  onOwnTopic?: (position: number) => void;
  /** Added to its numbers, so that they run on from the Sections before it. */
  offset: number;
  /** Changes when something beside the text has gone, so that an open note finds its place again. */
  settled: number;
  /** The reader is on the text, rather than on another tab of the card, where nothing in it has a place. */
  showing: boolean;
  arriving: boolean;
  onReadWhole: (number: number) => void;
  conceptId: string;
  /** The reader's own Person, to tell their own agent from someone else's. */
  readerId?: string | null;
}

const Section = memo(function Section({
  section,
  position,
  busy,
  offset,
  settled,
  showing,
  arriving,
  onReadWhole,
  onOwnTopic,
  conceptId,
  readerId,
}: SectionProps) {
  const actions = useContext(StoneActionsContext);
  const personal = section.visibility === "personal";
  // A topic it has already may still be opened.
  const ownersTopics = !actions.isOwner && isPersonalFromPdf(section);
  // The owner marks what a public link leaves out. A Section being written has no id yet.
  const sectionId = section.id;
  const canMark = actions.isOwner && sectionId !== undefined && !arriving;
  const [marking, setMarking] = useState(false);
  const [markProblem, setMarkProblem] = useState<string | null>(null);
  /** The reader has just made the whole Section personal, which leaves Diagrams kept from it as they were. */
  const [hidden, setHidden] = useState(false);
  const mark = useCallback(
    async (visibility: Visibility, passage?: number) => {
      setMarking(true);
      setMarkProblem(null);
      setHidden(false);
      const problem = await actions.setVisibility(
        conceptId,
        sectionId!,
        visibility,
        passage,
      );
      setMarking(false);
      setMarkProblem(problem);
      setHidden(!problem && passage === undefined && visibility === "personal");
      return problem;
    },
    [actions, conceptId, sectionId],
  );
  // Whose agent it was, where that isn't the reader's own. A public link names nobody.
  const agent = section.agent;
  const agentOf =
    agent && !actions.isPublic && agent.readerId && agent.readerId !== readerId
      ? agent.reader
      : null;
  const [naming, setNaming] = useState(false);
  useEffect(() => {
    if (!busy) setNaming(false);
  }, [busy]);
  const [noted, setNoted] = useState<Noted | null>(null);
  /** The citation with the keyboard on it. */
  const focused = useRef<Pick<Noted, "number" | "citing" | "button"> | null>(
    null,
  );
  const whole = useRef<HTMLElement>(null);
  const noteId = useId();
  const close = useCallback(() => setNoted(null), []);
  const passage = section.passages.find((p) => p.number === noted?.number);
  // A citation may go from the text, or move in it, while its note is open or the keyboard is on it: the server takes out
  // those that their Passage doesn't support, a little after the text.
  useLayoutEffect(() => {
    // Once the text shows again, this looks again.
    if (!showing || !whole.current!.offsetWidth) return;
    const text = whole.current!.closest<HTMLElement>(".text");
    const find = (was: Pick<Noted, "number" | "citing" | "button">) =>
      sameCitation(whole.current!, offset + was.number, was);
    const toText = () => text?.focus({ preventScroll: true });
    if (noted) {
      const button = find(noted);
      if (button) {
        const now = noteAt(button, noted.number);
        if (
          now.button !== noted.button ||
          Math.abs(now.top - noted.top) > 0.5 ||
          Math.abs(now.left - noted.left) > 0.5
        )
          setNoted({ ...now, citing: noted.citing });
      } else {
        // The focus would be lost with the note.
        const at = document.activeElement;
        if (at === document.body || at?.closest(".note")) toText();
        setNoted(null);
      }
    }
    const was = focused.current;
    const at = document.activeElement;
    if (was && (at === document.body || at === was.button)) {
      const button = find(was);
      if (!button) {
        focused.current = null;
        toText();
      } else if (button !== at) button.focus({ preventScroll: true });
    }
  }, [section.text, section.passages, offset, settled, showing, noted]);
  // Links and images never render from the text, whoever wrote it: only from the server's Passages.
  const highlights = section.highlights;
  const rehypePlugins = useMemo(
    () => [() => rehypeHighlights(highlights ?? [])],
    [highlights],
  );
  return (
    <section
      ref={whole}
      className={arriving ? "arriving" : undefined}
      data-personal={(personal && !actions.isPublic) || undefined}
      data-no-topics={ownersTopics || undefined}
    >
      {(agent || (personal && !actions.isPublic)) && (
        <p className="section-marks">
          {agent && (
            <span className="by-agent">
              <AgentIcon />
              Written by {agent.name}
              {agentOf && `, ${agentOf}’s agent`}
            </span>
          )}
          {personal && !actions.isPublic && (
            <span
              className="personal-mark"
              data-tip="A public link leaves this part out"
            >
              Personal
            </span>
          )}
        </p>
      )}
      <NoteContext.Provider
        value={{
          noted,
          setNoted,
          noteId,
          focused,
          passages: section.passages,
          offset,
        }}
      >
        <CompletedSection.Provider
          value={
            arriving || actions.isPublic
              ? null
              : {
                  markdown: section.text,
                  conceptId,
                  sectionId: actions.canEdit && !busy ? sectionId : undefined,
                }
          }
        >
          <Markdown
            remarkPlugins={[remarkGfm, remarkCitations]}
            rehypePlugins={rehypePlugins}
            disallowedElements={["img", "a"]}
            unwrapDisallowed
            skipHtml
            components={SECTION_PARTS}
          >
            {arriving ? closeOpenMarkup(section.text) : section.text}
          </Markdown>
        </CompletedSection.Provider>
      </NoteContext.Provider>
      {((onOwnTopic && !arriving && (!ownersTopics || section.topic)) ||
        canMark) && (
        <div className="section-tray">
          {onOwnTopic && !arriving && (!ownersTopics || section.topic) && (
            <button
              className={section.topic ? "link" : undefined}
              disabled={busy && !section.topic}
              onClick={() => {
                setNaming(!section.topic);
                onOwnTopic(position);
              }}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <circle cx="4" cy="12" r="2" />
                <path d="M5.5 10.5L12 4M7.5 3.5H12.5V8.5" />
              </svg>
              {section.topic
                ? `Go to ${section.topic.name}`
                : naming
                  ? "Finding its name…"
                  : "Explore this as its own topic"}
            </button>
          )}
          {canMark && (
            <button
              disabled={marking}
              data-tip={
                personal
                  ? "Lets public links, repository exports and agents read this Section."
                  : "Leaves this Section out of public links, repository exports, and agents without access to personal text."
              }
              onClick={() => void mark(personal ? "public" : "personal")}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <rect x="3.5" y="7" width="9" height="6.5" rx="1.5" />
                <path
                  d={
                    personal
                      ? "M5.5 7V4.5a2.5 2.5 0 0 1 4.8-1"
                      : "M5.5 7V5a2.5 2.5 0 0 1 5 0v2"
                  }
                />
              </svg>
              {personal ? "Make public" : "Make personal"}
            </button>
          )}
        </div>
      )}
      {markProblem && (
        <p className="notice problem" role="alert">
          {markProblem}
        </p>
      )}
      {hidden && personal && mayHoldMermaid(section.text) && (
        <p className="notice" role="status">
          This Section is personal now. A Diagram saved from it as an Asset
          keeps its own setting: check it under Assets.
        </p>
      )}
      {noted && passage && (
        <CitationNote
          id={noteId}
          noted={noted}
          shownNumber={offset + passage.number}
          passage={passage}
          onClose={close}
          onVisibility={
            canMark
              ? (visibility) => mark(visibility, passage.number)
              : undefined
          }
          onReadWhole={(number) => {
            close();
            onReadWhole(number);
          }}
        />
      )}
    </section>
  );
});

interface OpenNote {
  noted: Noted | null;
  setNoted: (noted: Noted | null) => void;
  noteId: string;
  focused: React.RefObject<Pick<Noted, "number" | "citing" | "button"> | null>;
  passages: SectionView["passages"];
  offset: number;
}

/** Kept out of the markdown's components: a change there would replace the buttons, and lose the focus. */
const NoteContext = createContext<OpenNote>(null!);

/** What markdown is drawn with, the same for every Section and every time, for the same reason. */
const SECTION_PARTS = {
  pre: SectionCode,
  mark: ({
    children,
    ...props
  }: React.ComponentProps<"mark"> & {
    "data-topic"?: string;
    "data-name"?: string;
  }) => (
    <HighlightLink topicId={props["data-topic"]!} name={props["data-name"]!}>
      {children}
    </HighlightLink>
  ),
  sup: ({
    children,
    ...props
  }: React.ComponentProps<"sup"> & { "data-cite"?: string }) => {
    const number = Number(props["data-cite"]);
    return number ? (
      <Citation number={number} />
    ) : (
      <sup {...props}>{children}</sup>
    );
  },
};

function Citation({ number }: { number: number }) {
  const { noted, setNoted, noteId, focused, passages, offset } =
    useContext(NoteContext);
  const button = useRef<HTMLButtonElement>(null);
  const shown = offset + number;
  const passage = passages.find((p) => p.number === number);
  const isOpen = noted !== null && noted.button === button.current;
  return (
    <sup className="cite">
      {passage ? (
        <button
          ref={button}
          data-citation={shown}
          aria-label={passageLabel(passage, shown)}
          aria-expanded={isOpen}
          aria-controls={isOpen ? noteId : undefined}
          onFocus={(e) =>
            (focused.current = {
              number,
              citing: citingSentence(e.currentTarget),
              button: e.currentTarget,
            })
          }
          // Not heard when the button goes from the page, which leaves what to look for. It keeps the keyboard while
          // another window is used.
          onBlur={(e) => {
            if (document.activeElement !== e.currentTarget)
              focused.current = null;
          }}
          onClick={(e) =>
            setNoted(isOpen ? null : noteAt(e.currentTarget, number))
          }
        >
          {shown}
        </button>
      ) : (
        shown
      )}
    </sup>
  );
}
/** Keeps half-arrived markdown from flashing raw symbols. */
function closeOpenMarkup(text: string): string {
  const start = text.lastIndexOf("\n\n") + 1;
  let block = text.slice(start);
  if (block.trimStart().startsWith("|") && block.trim().split("\n").length < 3)
    return text.slice(0, start);
  block = block.replace(/\n?(#{1,4}|-|>|\d+\.)\s*$/, "").replace(/\*+$/, "");
  const line = block.slice(block.lastIndexOf("\n") + 1);
  const strong = (line.match(/\*\*/g) ?? []).length % 2;
  const emphasis = (line.replace(/\*\*/g, "").match(/\*/g) ?? []).length % 2;
  return text.slice(0, start) + block + "*".repeat(emphasis + strong * 2);
}
