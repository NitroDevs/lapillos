import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import {
  MiniMap,
  ReactFlow,
  ReactFlowProvider,
  useReactFlow,
  useViewportStore,
  type MiniMapNodeProps,
} from "@xyflow/react";
import {
  StoneActionsContext,
  type CardPanel,
  type StoneActions,
} from "./actions";
import {
  archiveJourney,
  bridgeBetween,
  bridgeTo,
  ConceptError,
  fetchMyCosts,
  journeyAssets,
  RefusedError,
  removePage,
  exportUrl,
  lockJourney,
  onLockedOut,
  ownerName,
  removeBridge,
  nameOwners,
  unlockJourney,
  type AskView,
  type BridgeReach,
  type BridgeView,
  type ConceptDeletion,
  type ConceptMerge,
  type ConceptView,
  type CrossLink as CrossLinkView,
  type Details,
  type JourneyAsset,
  type JourneyLinkView,
  type JourneyLock,
  type JourneyView,
  type LooseTopicView,
  type Sharing,
} from "./ai";
import {
  askedBridges,
  BridgeBar,
  BuildBridge,
  sameAsk,
  spentSoFar,
  type BridgeAsk,
  type Bridging,
} from "./Bridges";
import { ShareJourney } from "./ShareJourney";
import { ChatPanel } from "./Chat";
import { AskPanel } from "./AskPanel";
import {
  ALREADY_TOPIC,
  askedAt,
  askedTopics,
  askLine,
  exploreTarget,
  isOpenAsk,
  useAgentAsks,
} from "./agentAsks";
import { Logo } from "./Logo";
import { Connections } from "./Connections";
import { DeleteConcept } from "./DeleteConcept";
import { DeleteJourney } from "./DeleteJourney";
import { FindDates } from "./FindDates";
import { datesLabel, useFindDates } from "./findingDates";
import { foregroundOf, hasCrossLinks, useHover } from "./focus";
import { Ground } from "./Ground";
import { JourneyGoal } from "./JourneyGoal";
import { TopicJourney } from "./TopicJourney";
import { goTo, overviewAddressOf } from "./address";
import { Masthead } from "./Masthead";
import { MergeConcepts, type MergedText } from "./MergeConcepts";
import {
  branchOf,
  bridgesGoingWith,
  onOpenBridge,
  openBridges,
  childrenOf,
  standing,
  useJourney,
  type Concept,
  type CrossLink,
  type MergeWriting,
} from "./journey";
import { boundsOf, GHOST, layOut, type Stone } from "./layout";
import { MapOptions } from "./MapOptions";
import { longRuns } from "./runs";
import {
  branchSizes,
  hiddenBehind,
  initialCollapse,
  revealing,
} from "./collapse";
import { JourneyCosts } from "./Costs";
import { Shortcuts } from "./Shortcuts";
import { ModelsDialog, type RanOut } from "./Models";
import { prefersReducedMotion, useSettling } from "./motion";
import { PUBLIC_LIST } from "./PublicList";
import { ReplayBar, useReplay } from "./Replay";
import { useJourneyFiles } from "./journeyFiles";
import { filesNamed } from "./shelf";
import {
  StoneNode,
  type CardEvent,
  type CardLink,
  type StoneNodeType,
} from "./StoneNode";
import {
  EraBar,
  eraColor,
  Timeline,
  ViewSwitch,
  type TimelinePlace,
} from "./Timeline";
import {
  conceptsByEra,
  useTimeline,
  type DatedEvent,
  type Era,
} from "./timelines";
import { WriteJourney } from "./WriteJourney";

const nodeTypes = { stone: StoneNode };
const NO_LINKS: CardLink[] = [];
const NO_EVENTS: CardEvent[] = [];
const NO_TOPICS: Concept[] = [];
const NO_JOURNEY_LINKS: JourneyLinkView[] = [];
const NO_LOOSE_TOPICS: LooseTopicView[] = [];
const NO_BRIDGES: BridgeView[] = [];
/** How long each stone of a new Bridge takes to appear after the one before. */
const HOP_PACE = 560;
/** Why nothing was asked for, as the reader chose their agent and it would go to the in-app model otherwise. */
const NOT_KNOWN =
  "The server hasn’t said yet whether your agent is on. Try again in a moment.";
const ignoreJourney = () => {};
/** Also of a topic just made, which isn't on the map yet. */
const isUnexplored = (concepts: Record<string, Concept>, id: string) =>
  ((concepts[id] as Concept | undefined)?.status ?? "Unexplored") ===
  "Unexplored";
let openings = 0;
/** Tells one opening of the card's Assets from the next. */
const opening = () => ++openings;
/** Says under an export which files it can't hold, and whether it is too large to import again. */
const exportNote = (missing: JourneyAsset[] | null, tooLarge = false) =>
  [
    !missing
      ? "Couldn't check whether any of its files are missing"
      : missing.length > 0
        ? `Without ${filesNamed(missing.map((a) => a.title))}, missing from the server`
        : "",
    tooLarge ? "Over 20 MB, so Lapillos can't import it again" : "",
  ]
    .filter(Boolean)
    .join(". ") || undefined;

/** A screen with no room for anything beside the card, such as a phone's: the card fills it. */
const isSmall = () => innerWidth < 720 || innerHeight < 500;
/** How wide the Chat panel is beside the map. On a small screen it covers the whole of it instead. */
const CHAT_WIDTH = 400;
/** What the Chat panel takes of the screen's width now: the map centres the card in what is left. */
let aside = 0;
/** The width the map has to show the card in, beside the Chat panel when it is open. */
const mapWidth = () => innerWidth - aside;
/** The open card is as tall as the window, by the reader’s choice. */
let full = false;
const TALL_KEY = "lapillos.tallCard";
const wasTall = () => {
  try {
    return localStorage.getItem(TALL_KEY) === "true";
  } catch {
    return false;
  }
};
const keepTall = (tall: boolean) => {
  try {
    localStorage.setItem(TALL_KEY, String(tall));
  } catch {
    // Storage can be disabled. It then lasts until the page is left.
  }
};
/** The map stacks long runs of stones downward, by the reader’s choice, on every journey. */
const NONE_HIDDEN: ReadonlyMap<string, string> = new Map();
const COMPACT_KEY = "lapillos.compactMap";
const wasCompact = () => {
  try {
    return localStorage.getItem(COMPACT_KEY) === "true";
  } catch {
    return false;
  }
};
const keepCompact = (compact: boolean) => {
  try {
    localStorage.setItem(COMPACT_KEY, String(compact));
  } catch {
    // Storage can be disabled. It then lasts until the page is left.
  }
};
/** How high the toolbar is, along the bottom of the window. */
const TOOLBAR = 50;
/** Space left above and below the card, so that the topics beside the open one stay in sight. */
const margins = () =>
  isSmall()
    ? { top: 48, bottom: TOOLBAR + 8 }
    : full
      ? {
          top: (mapWidth() - cardWidth().w) / 2 < MASTHEAD_ROOM ? 62 : 14,
          bottom: TOOLBAR + 6,
        }
      : { top: 62, bottom: 70 };
/** At full height the card still leaves the masthead in sight, unless it is clear of it on both sides. */
const MASTHEAD_ROOM = 320;
/** The furthest out the map still reads on a small screen, which shows a part of it rather than all of it. */
const SMALL_MAP_ZOOM = 0.5;
/** How much more room the Replay's controls take than the toolbar they stand in for. */
const REPLAY_ROOM = 56;
/** What the bar for an Era takes of the map, above the toolbar's room. A long name makes it higher on a phone. */
const eraRoom = () => {
  const bar = document.querySelector(".era-bar")?.getBoundingClientRect();
  return bar ? Math.max(0, innerHeight - margins().bottom - bar.top + 8) : 0;
};

/** A map narrower than this has no room for a full card with whole stones on both sides of it. */
const NARROW_MAP = 1240;
/** What the Map | Timeline switch takes of the toolbar, on a journey with dates. */
const SWITCH_ROOM = 180;
/** Where the map is clear of the journey's name and Goal. */
const BELOW_NAME = 110;
/** The narrowest card that still reads well. */
const NARROWEST_CARD = 460;

/** The card, and how far from it the stones beside it stay. */
const cardSize = () => {
  const { top, bottom } = margins();
  const room = innerHeight - top - bottom;
  return isSmall()
    ? {
        small: true,
        narrow: false,
        gap: 54,
        w: Math.min(700, innerWidth - 16),
        h: room,
      }
    : {
        small: false,
        ...cardWidth(),
        // Shorter than the window by default, so that full height is worth having.
        h: Math.max(
          380,
          full ? room : Math.min(room, Math.round(innerHeight * 0.84), 1000),
        ),
      };
};
/** On a narrow map the card gives up width, and the stones beside it come closer, so that they stay in sight. */
const cardWidth = () => {
  const room = mapWidth();
  if (room >= NARROW_MAP)
    return { narrow: false, gap: 54, w: room < 1400 ? 620 : 700 };
  const gap = 24;
  const beside = room - 2 * (gap + GHOST.w);
  const w = Math.max(NARROWEST_CARD, Math.min(620, beside));
  return { narrow: w < 560, gap, w: Math.min(room - 32, w) };
};
const viewportOn = (s: { x: number; y: number }, zoom = 1, below = 0) => {
  const { top, bottom } = margins();
  return {
    x: Math.round(mapWidth() / 2 - s.x * zoom),
    y: Math.round(top + (innerHeight - top - bottom - below) / 2 - s.y * zoom),
    zoom,
  };
};
const glide = (t: number) => 1 - (1 - t) ** 3;

interface CanvasProps {
  saved: JourneyView;
  /** The Concept to open at. Otherwise the journey opens where the reader left off. */
  startAt?: string | null;
  /** The reader came to go on with a press of Find dates that was left. */
  goesOnWithDates?: boolean;
  /** On a public link, the reader came from the Public list, which it leads back to. */
  fromList?: boolean;
  onLeave: () => void;
  /** Called once the journey has been deleted. */
  onDeleted: () => void;
  /** Opens another journey at one of its Concepts. A public link has none to open. */
  onOpenJourney?: (journeyId: string, conceptId: string) => void;
}

export function Canvas(props: CanvasProps) {
  return (
    <ReactFlowProvider>
      <JourneyMap {...props} />
    </ReactFlowProvider>
  );
}

function JourneyMap({
  saved,
  startAt,
  goesOnWithDates = false,
  fromList = false,
  onLeave,
  onDeleted,
  onOpenJourney = ignoreJourney,
}: CanvasProps) {
  /** Shown to anyone through its public link: read only, with nothing of the People who read it. */
  const isPublic = !!saved.publicToken;
  /** The AI models dialog, when open: true when the reader opened it, or why writing ran out of credit. */
  const [models, setModels] = useState<RanOut | true | null>(null);
  const [showingCosts, setShowingCosts] = useState(false);

  const [showingShortcuts, setShowingShortcuts] = useState(false);
  const [showingShare, setShowingShare] = useState(false);
  const [sharing, setSharing] = useState<Sharing>(saved.sharing ?? "private");
  const [publicLink, setPublicLink] = useState(saved.publicLink ?? null);
  /** On the Public list, where any visitor can read it: said to everyone who may open it. */
  const [listed, setListed] = useState(!!saved.listed);
  /** Has a public link, as far as somebody who isn't its owner is told. */
  const [linked, setLinked] = useState(!!saved.public);
  /** Takes in who else may see it now, as its owner may have changed that in another tab. */
  const takeInPublic = useCallback((view: JourneyView) => {
    setListed(!!view.listed);
    setLinked(!!view.public);
    setPublicLink(view.publicLink ?? null);
    setArchived(!!view.archivedAt);
  }, []);
  const [archived, setArchived] = useState(!!saved.archivedAt);
  const [archiveError, setArchiveError] = useState<string | null>(null);
  const [goal, setGoal] = useState(saved.goal ?? null);
  const [renaming, setRenaming] = useState(false);
  const [changingGoal, setChangingGoal] = useState(false);
  const [staleDiagram, setStaleDiagram] = useState<string | null>(null);
  const [panel, setPanel] = useState<CardPanel | null>(null);
  const usesSources =
    (saved.sources?.length ?? 0) > 0 || saved.useWikipedia || !!saved.useZotero;
  const {
    assets,
    missing: missingFiles,
    look: lookForAssets,
    tooLarge,
    measure: measureExports,
  } = useJourneyFiles(saved.id, saved.publicToken);
  const { timeline: dated, look: lookForDates } = useTimeline(
    saved.id,
    saved.publicToken,
  );
  /** Goes up whenever text was written, here or elsewhere, which Find dates may have to read. */
  const [textChanges, setTextChanges] = useState(0);
  /** The Concept whose deletion is being asked about. */
  const [deletingId, setDeletingId] = useState<string | null>(null);
  /** The Concept being merged with another, as it was: it may be the one that goes. */
  const [merging, setMerging] = useState<Concept | null>(null);
  /** The merge just done, until the reader goes elsewhere. */
  const [merged, setMerged] = useState<StoneActions["merged"]>(null);
  /** The topic a journey of the reader's own is being started from. */
  const [startingFromId, setStartingFromId] = useState<string | null>(null);
  const access = saved.access ?? "owner";
  const isOwner = access === "owner";
  const hasPublicLink = isOwner ? !!publicLink : linked;
  /** Who locked the journey for editing, while it holds. */
  const [lock, setLock] = useState<JourneyLock | null>(saved.lock ?? null);
  const [journeyLinks, setJourneyLinks] = useState<JourneyLinkView[]>(
    saved.journeys ?? NO_JOURNEY_LINKS,
  );
  /** The tray: Loose topics not on the map yet. */
  const [looseTopics, setLooseTopics] = useState<LooseTopicView[]>(
    saved.looseTopics ?? NO_LOOSE_TOPICS,
  );
  const [bridges, setBridges] = useState<BridgeView[]>(
    saved.bridges ?? NO_BRIDGES,
  );
  /** The Bridge being asked for now, or what became of the last one that made none. */
  const [bridging, setBridging] = useState<Bridging | null>(null);
  /** The Bridge whose bar is showing while it is being replaced, when the cursor has moved on. */
  const [barBridgeId, setBarBridgeId] = useState<string | null>(null);
  /** The Bridge whose bar the reader closed, until the cursor leaves it. */
  const [closedBarId, setClosedBarId] = useState<string | null>(null);
  const [lockError, setLockError] = useState<string | null>(null);
  const [confirmingUnlock, setConfirmingUnlock] = useState(false);
  const holdsLock = !!lock && lock.by.id === saved.readerId;
  /** While someone else holds the lock, the journey is read as if it were shared to read. */
  const lockedByOther = !!lock && !holdsLock;
  /** A lock means something only where others may add to the journey too. */
  const canLock =
    !isPublic && (access === "edit" || (isOwner && sharing === "edit"));
  /** Shared to read, or locked by someone else, a journey is only read: nothing in it can be explored, asked or written again. */
  const canEdit = access !== "read" && !lockedByOther;
  // Says before the reader asks for writing whether a Daily cap has been reached. Without an answer, asking still says so.
  useEffect(() => {
    // Someone who may only read can still chat, which counts too.
    if (!isPublic) fetchMyCosts().catch(console.warn);
  }, [isPublic]);
  const {
    journey,
    explore: exploreHere,
    ask,
    refresh,
    restore,
    versionsOf,
    markOpened,
    loadText,
    readAllAgain,
    drop,
    add,
    catchUp,
    followLive,
    outdate,
    writeBridge,
    takeMerge,
    writeMerged: writeMergedHere,
    noteUnwritten,
  } = useJourney(
    saved,
    (e, conceptId) =>
      setModels({ provider: e.provider, message: e.message, conceptId }),
    (view) => {
      setLooseTopics(view.looseTopics ?? NO_LOOSE_TOPICS);
      setBridges(view.bridges ?? NO_BRIDGES);
      setJourneyLinks(view.journeys ?? NO_JOURNEY_LINKS);
      takeInPublic(view);
      lookForAssets();
      void lookForDates();
      setTextChanges((n) => n + 1);
    },
  );
  /** Explore left to the reader's own agent, where the server offers it and they chose it. */
  const agent = useAgentAsks(
    saved.id,
    canEdit && !isPublic,
    () => void followLive().catch(console.warn),
    lookForDates,
  );
  const {
    withAgent,
    isKnown,
    ask: askOwnAgent,
    askForBridge,
    askToWrite,
    stopAsking,
  } = agent;
  /** The journey's plan is being written here, as the reader chose to go on with it before the dates. */
  const [writingPlan, setWritingPlan] = useState(false);
  const dates = useFindDates({
    journeyId: saved.id,
    isEditor: canEdit && !isPublic,
    changes: textChanges,
    dated,
    onFound: lookForDates,
    onPlan: () => setWritingPlan(true),
  });
  const { press: findWithModel, close: closeDates } = dates;
  /** Only the owner's money pays for the in-app model here. */
  const mayFindWithModel = isOwner && canEdit && !isPublic;
  /** Find dates was pressed before it is known who answers. */
  const [datesHeld, setDatesHeld] = useState(false);
  const findDatesNow = useCallback(() => {
    if (!isKnown) return setDatesHeld(true);
    if (!withAgent) return void findWithModel();
    closeDates();
    void askOwnAgent(null);
  }, [isKnown, withAgent, findWithModel, closeDates, askOwnAgent]);
  useEffect(() => {
    if (!isKnown || !datesHeld) return;
    setDatesHeld(false);
    if (canEdit) findDatesNow();
  }, [isKnown, datesHeld, canEdit, findDatesNow]);
  /** Asks for a Bridge whose end the reader has read and closed. */
  const [readAskIds, setReadAskIds] = useState<string[]>([]);
  const bridgesAsked = useMemo(
    () =>
      askedBridges(agent.asks).filter((b) => !readAskIds.includes(b.askId!)),
    [agent.asks, readAskIds],
  );
  const mapped = useRef(journey.concepts);
  mapped.current = journey.concepts;
  /** Topics pressed before it is known who explores them, which then are. */
  const [held, setHeld] = useState<string[]>([]);
  /**
   * Explores a topic with the model chosen in the app, or leaves it to the reader's own agent, where it stays Unexplored
   * until the agent has written it. Returns the id of the Concept to show.
   */
  const explore = useCallback(
    (id: string) => {
      const target = exploreTarget(mapped.current, id);
      if (!isUnexplored(mapped.current, target))
        // Where the name is on the map already, the server makes this topic a Cross-link to it, and asks no model.
        return exploreHere(id);
      if (!isKnown) {
        setHeld((all) => (all.includes(id) ? all : [...all, id]));
        return target;
      }
      if (withAgent) {
        void askOwnAgent(target);
        return target;
      }
      // The reader changed their mind, or the two would write it both.
      stopAsking(target);
      return exploreHere(id);
    },
    [withAgent, isKnown, exploreHere, askOwnAgent, stopAsking],
  );
  /** Has the model chosen in the app, or the reader's own agent, write what a merge left to be written. */
  const writeMerged = useCallback(
    async (id: string, writing: MergeWriting) => {
      // Who is to write it isn't known yet, and the in-app model isn't asked in the agent's place.
      if (!isKnown) return noteUnwritten(id, writing);
      if (!withAgent) return writeMergedHere(id, writing);
      noteUnwritten(id, null);
      const asked = await askOwnAgent(
        id,
        writing.how === "section" ? "tieTogether" : "refresh",
        { joined: writing.joined },
      );
      if (!asked) noteUnwritten(id, writing);
    },
    [isKnown, withAgent, writeMergedHere, noteUnwritten, askOwnAgent],
  );
  useEffect(() => {
    if (!isKnown || held.length === 0) return;
    setHeld([]);
    // Someone may have locked the journey, or taken a topic away, meanwhile.
    if (canEdit) for (const id of held) if (id in mapped.current) explore(id);
  }, [isKnown, held, explore, canEdit]);
  /** It isn't being written here, so there is nothing to show of it yet. */
  const isLeft = withAgent || !isKnown;
  // Writing may keep its Diagrams as Assets as it ends.
  const writing = Object.values(journey.concepts).filter(
    (c) => c.status === "Loading" || c.busy || c.writing,
  ).length;
  const wasWriting = useRef(0);
  useEffect(() => {
    if (writing < wasWriting.current) {
      lookForAssets();
      setTextChanges((n) => n + 1);
    }
    wasWriting.current = writing;
  }, [writing, lookForAssets]);
  const flow = useReactFlow();
  const zoom = useViewportStore((s) => s.transform[2]);

  /** Where it was asked to open, or else where the reader left off, unless its text never got written. */
  const [startId] = useState(
    () =>
      [startAt, saved.lastReadId].find((id) =>
        saved.concepts.some((c) => c.id === id && c.status !== "Unexplored"),
      ) ?? saved.rootId,
  );
  /** The Concept last opened. It is either being read, or marks the reader's place on the whole map. */
  const [activeAt, setActiveId] = useState(startId);
  // One of these may be deleted or merged away, here or by another reader: another then stands in for it at once.
  const activeId = standing(journey, activeAt);
  // Only the closed map needs a browser bookmark. The server already keeps the last Concept read.
  const mapKey = isPublic ? null : `lapillos.map.${saved.readerId}.${saved.id}`;
  const [mapStart] = useState(() => {
    if (!mapKey || startAt) return null;
    try {
      const id = localStorage.getItem(mapKey);
      return saved.concepts.some((c) => c.id === id) ? id : null;
    } catch {
      return null;
    }
  });
  const [isOpen, setIsOpen] = useState(mapStart === null);
  const [cursorAt, setCursorId] = useState(mapStart ?? startId);
  const cursorId = standing(journey, cursorAt);
  useEffect(() => {
    if (!mapKey) return;
    try {
      if (isOpen) localStorage.removeItem(mapKey);
      else localStorage.setItem(mapKey, cursorId);
    } catch {
      // Storage can be disabled. Reading and navigating still work.
    }
  }, [mapKey, isOpen, cursorId]);
  const { hoverId, setHover, forgetHover } = useHover();
  const [pointedLinkId, setPointedLink] = useState<string | null>(null);
  /** True once the reader lets go of the focus on the whole map, to see all of it evenly. */
  const [atRest, setAtRest] = useState(false);
  const [steps, setTrail] = useState([startId]);
  const trail = steps
    .map((id) => standing(journey, id))
    .filter((id, i, all) => id !== all[i - 1]);
  const [showCrossLinks, setShowCrossLinks] = useState(true);
  const [showAge, setShowAge] = useState(false);
  const [compact, setCompact] = useState(wasCompact);
  /** The Concepts whose branches are hidden behind them. */
  const [collapsed, setCollapsed] = useState<ReadonlySet<string>>(() =>
    revealing(
      journey.concepts,
      initialCollapse(journey.concepts, activeId),
      cursorId,
    ),
  );
  /** The stone last collapsed or opened up, which stays still as the map closes in or makes room around it. */
  const [anchorId, setAnchorId] = useState<string | null>(null);
  const [card, setCard] = useState(cardSize);
  const [tall, setTall] = useState(wasTall);
  const [cameraMove, setCameraMove] = useState({
    to: "card" as "card" | "map" | "era",
    count: 0,
  });
  /** The reader moved the map away from the open text, and the toolbar has the way back to it. */
  const [strayed, setStrayed] = useState(false);
  /** The open card is where the camera puts it, or close to it. */
  const [isInPlace, setIsInPlace] = useState(true);
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  /** The reader's own Chat about the open Concept, beside the map. Never on a public link. */
  const [chatting, setChatting] = useState(false);
  /** Whether that is their Chat about the whole journey instead. */
  const [chatWhole, setChatWhole] = useState(false);
  /** An Unexplored Concept to find on the map, from its name in a Chat. */
  const [finding, setFinding] = useState<string | null>(null);
  /** Build a bridge is open beside the map, where the Chat would be: one at a time. */
  const [building, setBuilding] = useState(false);
  /** The Timeline is asked for in place of the map, which stays as it is underneath. */
  const [timing, setTiming] = useState(false);
  const [eventId, setEventId] = useState<number | null>(null);
  /** The Concept of the Event chosen since the Timeline was opened, which the map shows afterwards. Until then it stays. */
  const [pickedId, setPickedId] = useState<string | null>(null);
  /** The Era whose Concepts are lit up on the map. A card or a Replay sets it aside while it shows. */
  const [eraId, setEraId] = useState<number | null>(null);
  /** The Era's bar is to have the focus once the map is back, and not a stone. */
  const toEraBar = useRef(false);
  const timelinePlace = useRef<TimelinePlace>({
    stretch: null,
    year: null,
    isListHidden: false,
    focusOn: null,
  });
  /** The Concept pointed to when the reader last left the Timeline. While it still is, the Timeline is as they left it. */
  const leftTimelineAt = useRef<string | null>(null);
  /** The Loose topic Build a bridge opens on, ready to bridge, when it was kept from a Chat. */
  const [choosingLoose, setChoosingLoose] = useState<string | null>(null);
  /** The Concept Build a bridge opens on Between two from: "Another way to…" on a stone. */
  const [betweenFrom, setBetweenFrom] = useState<string | null>(null);
  /** Whether a Bridge is being asked for now: set at once, before the state that shows it. */
  const asking = useRef(false);

  // ---- Layout -------------------------------------------------------------------------------------

  const { concepts, crossLinks } = journey;
  // Merging can give the journey another start, whose name it goes by.
  const startName = concepts[journey.rootId].name;
  useEffect(() => {
    document.title = `${startName} · Lapillos`;
  }, [startName]);
  const replay = useReplay(journey, (id) => bringIntoView(stones.get(id)!));
  const isReplaying = !!replay.asItWas;
  const active = concepts[activeId];
  const openId = isOpen ? activeId : null;
  const previous = useRef(new Map<string, Stone>());
  // Streaming text changes the journey many times a second, but only these changes affect the layout.
  const shape = Object.values(concepts)
    .map(
      (c) =>
        `${c.id}${c.status === "Unexplored" ? "?" : ""}<${c.parentId}${c.side}`,
    )
    .join();
  /** What the Timeline shows: a Concept may have been deleted since its Events were looked up. */
  const timeline = useMemo(
    () => ({
      ...dated,
      events: dated.events.filter((e) => concepts[e.conceptId]),
    }),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [dated, shape],
  );
  const hasTimeline = timeline.events.length > 0;
  const inTimeline = timing && hasTimeline;
  const picked = pickedId !== null && concepts[pickedId] ? pickedId : null;
  const duringEra = useMemo(() => conceptsByEra(timeline), [timeline]);
  const erasToShow = timeline.eras.filter((e) => duringEra.get(e.id)!.size);
  // Gone, when an agent has divided the journey's time afresh.
  const era =
    (!isOpen && !isReplaying && erasToShow.find((e) => e.id === eraId)) || null;
  // Another device may have moved the reading position away from this bookmarked topic.
  const focusedParent =
    !isOpen && concepts[cursorId]?.status === "Unexplored"
      ? concepts[cursorId].parentId
      : null;
  // What is collapsed lasts while the map is open, and nothing of it is saved with the journey.
  const hidden = useMemo(
    () => (isReplaying ? NONE_HIDDEN : hiddenBehind(concepts, collapsed)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [shape, collapsed, isReplaying],
  );
  const branches = useMemo(
    () => branchSizes(concepts),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [shape],
  );
  const stones = useMemo(() => {
    // A Replay has every stone in its final place from the start, so that the map fills in and nothing moves aside.
    const unfolded = new Set(
      isReplaying
        ? []
        : [activeId, concepts[activeId].parentId, focusedParent].filter(
            (id) => id !== null,
          ),
    );
    previous.current = layOut(journey, {
      openId,
      card,
      unfolded,
      anchorId: anchorId ?? activeId,
      previous: previous.current,
      compact,
      hidden,
    });
    return previous.current;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [
    shape,
    openId,
    activeId,
    focusedParent,
    card,
    isReplaying,
    compact,
    hidden,
  ]);
  /** Whether Compact would change anything on this map. */
  const canCompact = useMemo(
    () => longRuns(Object.values(concepts), journey.rootId).size > 0,
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [shape],
  );
  // The bookmarked stone may disappear later when a branch or Bridge is removed.
  const [initialViewport] = useState(() =>
    viewportOn(stones.get(mapStart ?? startId)!),
  );
  /** What the map shows: all of the journey, or what there was of it at one step of a Replay. */
  const shown = replay.asItWas ?? journey;
  const shownStones = useMemo(
    () =>
      isReplaying
        ? new Map([...stones].filter(([id]) => shown.concepts[id]))
        : stones,
    // The text of a Concept can change without any change to the map.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [stones, isReplaying, replay.step],
  );
  const frame = useSettling(shownStones);
  /** The stone that is seen for a Concept: its own, or the one it is collapsed or folded away behind. */
  const seenAs = (id: string) => {
    let at = hidden.get(id) ?? id;
    for (let up; stones.get(at)?.folded && (up = concepts[at].parentId);)
      at = up;
    return at;
  };
  // The same object each time, or every stone of it would be drawn again.
  const litColor = useMemo(
    () => era && eraColor(timeline.eras.indexOf(era)),
    [era, timeline],
  );
  const eraStones = useMemo(
    () => era && new Set([...duringEra.get(era.id)!].map(seenAs)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [era, duringEra, stones, hidden],
  );
  /** The Concept the reader is at, or was at that step. */
  const placeId = replay.moment?.placeId ?? activeId;

  // ---- Focus --------------------------------------------------------------------------------------

  // Pointing at a Concept without Cross-links leaves the focus where it was, as there is nothing to show.
  const focusId = isReplaying
    ? null
    : // An Era stays lit until the reader points at something.
      ((era ? [hoverId] : [hoverId, atRest ? null : cursorId, openId]).find(
        (id) => id && showCrossLinks && hasCrossLinks(journey, id),
      ) ?? null);
  const foreground = useMemo(
    () =>
      focusId
        ? foregroundOf(journey, focusId, openId, pointedLinkId)
        : eraStones && { concepts: eraStones, crossLinks: new Set<string>() },
    [journey, focusId, openId, pointedLinkId, eraStones],
  );

  // ---- Camera -------------------------------------------------------------------------------------

  // Before the camera moves, which aims for the middle of the room there is.
  const fullHeight = isOpen && tall;
  useLayoutEffect(() => {
    full = fullHeight;
    setCard(cardSize());
    return () => {
      full = false;
    };
  }, [fullHeight]);

  const moveCamera = useCallback(
    (to: "card" | "map" | "era") =>
      setCameraMove((m) => ({ to, count: m.count + 1 })),
    [],
  );

  useLayoutEffect(() => {
    if (!cameraMove.count) return;
    const still = prefersReducedMotion();
    if (cameraMove.to === "card") {
      void flow.setViewport(viewportOn(stones.get(activeId)!), {
        duration: still ? 0 : 850,
        ease: glide,
      });
    } else {
      // A small screen shows a part of the map, which had better be the Era's.
      const those =
        eraStones && (cameraMove.to === "era" || isSmall())
          ? [...eraStones].map((id) => stones.get(id)!)
          : null;
      const b = boundsOf(those ?? stones.values());
      const { top, bottom } = margins();
      const below = isReplaying ? REPLAY_ROOM : era ? eraRoom() : 0;
      const height = innerHeight - top - bottom - below - 60;
      const fit = Math.min(
        1,
        (mapWidth() - (those && isSmall() ? 40 : 120)) / (b.x1 - b.x0),
        height / (b.y1 - b.y0),
      );
      const middle = { x: (b.x0 + b.x1) / 2, y: (b.y0 + b.y1) / 2 };
      const view =
        isSmall() && fit < SMALL_MAP_ZOOM && !those
          ? viewportOn(stones.get(placeId)!, SMALL_MAP_ZOOM, below)
          : viewportOn(middle, Math.max(MIN_ZOOM, fit), below);
      void flow.setViewport(view, { duration: still ? 0 : 850, ease: glide });
    }
    setStrayed(false);
    setIsInPlace(true);
    // Runs once per request, with the layout that request produced.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cameraMove]);

  const latest = useRef({ isOpen, activeId });
  latest.current = { isOpen, activeId };
  const isEraLit = useRef(false);
  isEraLit.current = !!era;
  /** Where the camera goes when the room for the map changes: to what the reader was looking at. */
  const refit = useCallback(
    () =>
      moveCamera(
        latest.current.isOpen ? "card" : isEraLit.current ? "era" : "map",
      ),
    [moveCamera],
  );
  // The open Concept went, deleted or merged away elsewhere: the one that stands in for it may be out of sight.
  const isStandingIn = activeId !== activeAt;
  useEffect(() => {
    if (!isStandingIn) return;
    setActiveId(activeId);
    if (latest.current.isOpen) moveCamera("card");
  }, [isStandingIn, activeId, moveCamera]);

  // The map gives way to the Chat panel, or Build a bridge, so that the open card stays in sight beside it.
  const besidePanel = chatting || building;
  const hadPanel = useRef(false);
  useLayoutEffect(() => {
    aside = besidePanel && !isSmall() ? CHAT_WIDTH : 0;
    setCard(cardSize());
    if (besidePanel !== hadPanel.current) {
      hadPanel.current = besidePanel;
      refit();
    }
    return () => {
      aside = 0;
    };
  }, [besidePanel, refit]);
  const closeChat = () => {
    setChatting(false);
    focusStone(activeId);
  };
  const closeBuilding = () => {
    setBuilding(false);
    setChoosingLoose(null);
    setBetweenFrom(null);
    focusStone(cursorId);
  };

  useEffect(() => {
    const onResize = () => {
      setCard(cardSize());
      refit();
    };
    addEventListener("resize", onResize);
    return () => removeEventListener("resize", onResize);
  }, [refit]);

  const bringIntoView = (s: Stone, highest = 20) => {
    const { x, y, zoom: z } = flow.getViewport();
    const lowest =
      innerHeight -
      margins().bottom -
      (isReplaying ? REPLAY_ROOM : era ? eraRoom() : 0);
    const [left, right] = [(s.x - s.w / 2) * z + x, (s.x + s.w / 2) * z + x];
    const [top, bottom] = [(s.y - s.h / 2) * z + y, (s.y + s.h / 2) * z + y];
    const dx =
      left < 30
        ? 30 - left
        : right > mapWidth() - 30
          ? mapWidth() - 30 - right
          : 0;
    const dy =
      top < highest ? highest - top : bottom > lowest ? lowest - bottom : 0;
    if (dx || dy) {
      void flow.setViewport(
        { x: Math.round(x + dx), y: Math.round(y + dy), zoom: z },
        { duration: prefersReducedMotion() ? 0 : 380, ease: glide },
      );
    }
  };

  // ---- Moving between Concepts --------------------------------------------------------------------

  const started = useRef(false);
  useEffect(() => {
    if (mapStart !== null || !isKnown || started.current) return;
    started.current = true;
    explore(startId);
    if (withAgent && isUnexplored(mapped.current, startId)) setIsOpen(false);
    else markOpened(startId);
  }, [explore, markOpened, startId, mapStart, isKnown, withAgent]);

  const needsText =
    isOpen && active.status === "Reading" && active.sections === null;
  useEffect(() => {
    if (needsText) void loadText(activeId);
  }, [needsText, activeId, loadText]);

  const conceptsNow = useRef(concepts);
  conceptsNow.current = concepts;
  /** Points to a Concept, wherever it is: a branch that hides it is shown again. */
  const setCursor = useCallback((id: string) => {
    setCursorId(id);
    setCollapsed((c) => revealing(conceptsNow.current, c, id));
    setAtRest(false);
  }, []);
  /** Collapses a Concept's branch, or shows it again. The reader's place may be in it: it is kept, and shown on return. */
  const toggleBranch = (id: string) => {
    if (id === journey.rootId || !branches.get(id)) return;
    const next = new Set(collapsed);
    if (!next.delete(id)) next.add(id);
    const nowHidden = hiddenBehind(concepts, next);
    setCollapsed(next);
    setAnchorId(id);
    if (nowHidden.has(activeId)) {
      setIsOpen(false);
      setPointedLink(null);
    }
    if (nowHidden.has(cursorId)) setCursor(id);
    forgetHover();
  };
  const show = (id: string) => {
    // Leave room for the Related Topics beside the open card.
    setCollapsed((c) =>
      c.has(id) ? new Set([...c].filter((branch) => branch !== id)) : c,
    );
    setActiveId(id);
    setAnchorId(null);
    setCursor(id);
    setPointedLink(null);
    setPanel(null);
    setMerged(null);
    setTiming(false);
    setIsOpen(true);
    moveCamera("card");
  };
  const open = (id: string) => {
    if (!canEdit && concepts[id]?.status === "Unexplored") return;
    const target = explore(id); // May be an existing Concept with the same name.
    // There is nothing to read until the agent has written it. The reader stays where they are meanwhile.
    if (isLeft && isUnexplored(concepts, target)) return setCursor(target);
    markOpened(target);
    replay.stop();
    setTrail((t) => (t.at(-1) === target ? t : [...t, target]));
    show(target);
  };
  const back = () => {
    if (!isOpen) return open(activeId);
    if (trail.length < 2) return;
    setTrail(trail.slice(0, -1));
    markOpened(trail.at(-2)!);
    show(trail.at(-2)!);
  };
  const showWholeMap = () => {
    setIsOpen(false);
    setPointedLink(null);
    forgetHover();
    moveCamera("map");
  };

  /** Takes a deleted branch off the map, and opens the Concept it grew from. */
  const deleted = (
    { deleted: gone, openId: parentId, returned }: ConceptDeletion,
    /** A removed Bridge leaves the reader on the map, at the stone it started from. */
    stayOnMap = false,
  ) => {
    setDeletingId(null);
    // Loose topics at the end of a Bridge in what went are back in the tray, and a Bridge that ended on what went is gone
    // with it, or kept with nowhere to end.
    if (
      returned?.length ||
      bridges.some(
        (b) => gone.includes(b.fromId) || (!!b.toId && gone.includes(b.toId)),
      )
    )
      void reload();
    const left = new Set(gone);
    forgetHover();
    drop(gone);
    setTrail((t) => {
      const kept = t.filter((id) => !left.has(id));
      return kept.at(-1) === parentId ? kept : [...kept, parentId];
    });
    if (stayOnMap) {
      setActiveId(parentId);
      setCursor(parentId);
      moveCamera("map");
      return;
    }
    markOpened(parentId);
    show(parentId);
  };

  /** Takes in what the journey has beside its Concepts. */
  const takeIn = useCallback(
    (view: JourneyView) => {
      setLock(view.lock ?? null);
      takeInPublic(view);
      setJourneyLinks(view.journeys ?? NO_JOURNEY_LINKS);
      setLooseTopics(view.looseTopics ?? NO_LOOSE_TOPICS);
      setBridges(view.bridges ?? NO_BRIDGES);
    },
    [takeInPublic],
  );

  /** Loads the journey again, for a lock taken or let go elsewhere, and what was written meanwhile. */
  const reload = useCallback(async () => {
    try {
      takeIn(await catchUp());
    } catch {
      // It is loaded again on the next look, or the next refusal.
    }
  }, [catchUp, takeIn]);

  /** Shows the Concept that stayed, then has the AI write what the reader chose. */
  const showMerge = async (
    merge: ConceptMerge,
    name: string,
    text: MergedText,
  ) => {
    const { conceptId, joined } = merge;
    takeIn(await takeMerge(merge));
    setMerging(null);
    forgetHover();
    lookForAssets();
    markOpened(conceptId);
    setTrail((t) => [...t, conceptId]);
    show(conceptId);
    const nothingToAdd = text === "section" && joined.length === 0;
    setMerged({ conceptId, name, nothingToAdd });
    // Its card may have been open already, and then doesn't take the focus by itself.
    requestAnimationFrame(() => focusStone(conceptId));
    if (text !== "keep" && !nothingToAdd)
      await writeMerged(conceptId, { how: text, joined });
  };

  // ---- Bridges ------------------------------------------------------------------------------------

  /**
   * Puts a new Bridge on the map one stone at a time, from the stone it starts at, the map widening as it grows. A Bridge
   * between two Concepts closes with its Cross-link to where it ends, once its last stone is down.
   */
  const reveal = async (
    views: ConceptView[],
    closing: CrossLinkView | null = null,
  ) => {
    setIsOpen(false);
    setEraId(null);
    setPointedLink(null);
    forgetHover();
    const links = closing ? [closing] : [];
    if (prefersReducedMotion()) {
      add(views, links);
    } else {
      for (const [i, view] of views.entries()) {
        add([view], i === views.length - 1 ? links : []);
        moveCamera("map");
        await new Promise((done) => setTimeout(done, HOP_PACE));
      }
    }
    moveCamera("map");
    const end = views.at(-1);
    if (end) setCursor(end.id);
  };

  /**
   * Asks for a Bridge to a Loose topic or between two Concepts, or for another in place of one, and shows what comes of
   * it. `from` is where a Bridge to a Loose topic starts, or null for the model to pick. With `more`, one more try after
   * the first reached its cap, with the same choices.
   */
  const bridge = async (
    ask: BridgeAsk,
    reach: BridgeReach,
    from: string | null,
    replacing?: BridgeView,
    more = false,
  ) => {
    // One at a time: the progress shown is one ask's, whichever tab or bar asks.
    if (asking.current) return;
    const bridgeId = replacing?.id;
    // One more try goes on from what the in-app model found, and says what it may cost.
    if (!more && (withAgent || !isKnown)) {
      setBridging(null);
      try {
        // Not taken for a no: the Bridge would go to the in-app model, which the reader chose against.
        if (!isKnown) throw new ConceptError(NOT_KNOWN);
        await askForBridge({
          ...(ask.kind === "loose"
            ? { looseTopic: ask.looseId, from: from ?? undefined }
            : {
                from: ask.from,
                to: ask.to,
                why: ask.why.trim() || undefined,
              }),
          reach,
          replacing: bridgeId,
        });
      } catch (e) {
        if (e instanceof RefusedError && e.code === "bridgeCemented")
          void reload();
        setBridging({
          ask,
          bridgeId,
          error:
            e instanceof ConceptError
              ? e.message
              : "Your agent couldn’t be asked.",
        });
      }
      return;
    }
    asking.current = true;
    setBridging({ ask, bridgeId, steps: [], spent: 0, reach });
    if (replacing) setBarBridgeId(replacing.id);
    try {
      const signal = new AbortController().signal;
      const events =
        ask.kind === "loose"
          ? bridgeTo(
              saved.id,
              ask.looseId,
              { reach, from: from ?? undefined, replacing: replacing?.id },
              signal,
              more,
            )
          : bridgeBetween(
              saved.id,
              {
                from: ask.from,
                to: ask.to,
                reach,
                why: ask.why,
                replacing: replacing?.id,
              },
              signal,
              more,
            );
      // Shown once the request is over, as what it offers next is refused until then.
      let answer: Bridging | null = null;
      for await (const e of events) {
        if (e.type === "step")
          setBridging((b) =>
            b && "steps" in b
              ? { ...b, steps: [...b.steps, e.text], spent: e.spent ?? 0 }
              : b,
          );
        else if (e.type === "noBridge")
          answer = { ask, bridgeId, noBridge: e.reason, from, reach };
        else if (e.type === "capReached")
          answer = {
            bridgeId,
            ask,
            capReached: { spent: e.spent, more: e.more },
            from,
            reach,
            replacing,
          };
        else {
          setBridging(null);
          setBarBridgeId(null);
          if (e.replaced && replacing) {
            // The reader may have moved into the branch while the replacement was being planned.
            const gone = new Set(e.deleted);
            const start = replacing.fromId;
            const surviving = (id: string) => (gone.has(id) ? start : id);
            setActiveId(surviving);
            setCursor(surviving(cursorId));
            setTrail((trail) => {
              const kept = trail.filter((id) => !gone.has(id));
              return gone.has(trail.at(-1)!) && kept.at(-1) !== start
                ? [...kept, start]
                : kept;
            });
            drop(e.deleted);
          }
          if (ask.kind === "loose")
            setLooseTopics((all) => all.filter((l) => l.id !== ask.looseId));
          // The Bridge has the whole map to grow across.
          setBuilding(false);
          setBetweenFrom(null);
          await reveal(e.concepts, e.closing ?? null);
          void reload();
        }
      }
      if (answer) setBridging(answer);
    } catch (e) {
      // Another reader explored it first: catch up, and the bar stays to say why.
      if (e instanceof RefusedError && e.code === "bridgeCemented")
        void reload();
      setBridging({
        ask,
        bridgeId,
        error:
          e instanceof ConceptError
            ? e.message
            : "The bridge couldn't be made.",
      });
    } finally {
      asking.current = false;
    }
  };

  /** A Bridge's stones in order, from the one after its start to its Loose topic. */
  const stonesOf = (b: BridgeView) => {
    const on = Object.values(concepts).filter((c) => c.bridgeId === b.id);
    const ordered: Concept[] = [];
    for (let at = b.fromId; ;) {
      const next = on.find((c) => c.parentId === at);
      if (!next) break;
      ordered.push(next);
      at = next.id;
    }
    return ordered;
  };
  /** What a Bridge was asked for, to ask for another the same way. */
  const askOf = (b: BridgeView): BridgeAsk | null => {
    if (b.toId)
      return { kind: "between", from: b.fromId, to: b.toId, why: b.why ?? "" };
    const looseId = stonesOf(b).at(-1)?.looseTopicId;
    return looseId ? { kind: "loose", looseId } : null;
  };
  // The bar is for the Bridge being replaced, or the one the reader is at while that stone is unexplored: once explored,
  // a Bridge's stones are Related Topics like any other. Closed, it stays away until the reader leaves that Bridge.
  const atBridge = concepts[cursorId];
  const openBridgeIds = useMemo(() => openBridges(concepts), [concepts]);
  // A cemented Bridge keeps its bar while any stone is still to write, for Write the bridge.
  const unwrittenIds = useMemo(
    () =>
      new Set(
        Object.values(concepts)
          .filter((c) => c.bridgeId && c.status === "Unexplored")
          .map((c) => c.bridgeId!),
      ),
    [concepts],
  );
  const atId =
    atBridge &&
    (onOpenBridge(atBridge, openBridgeIds) ||
      unwrittenIds.has(atBridge.bridgeId ?? ""))
      ? atBridge.bridgeId
      : null;
  if (closedBarId && concepts[cursorId]?.bridgeId !== closedBarId)
    setClosedBarId(null);
  const barBridge =
    bridges.find(
      (b) => b.id === (barBridgeId ?? (atId !== closedBarId ? atId : null)),
    ) ?? null;
  const barStones = barBridge ? stonesOf(barBridge) : [];
  // Cemented once any stone is explored, here or by another reader: then it is part of the map.
  const barCemented =
    !!barBridge && (!!barBridge.cemented || !openBridgeIds.has(barBridge.id));
  const barGrown = barStones.length
    ? branchOf(journey, barStones[0].id).length - barStones.length
    : 0;
  // The Owner may always remove one; whoever asked for it, while nothing is explored on it or grown from it.
  const mayRemove =
    !!barBridge &&
    !barCemented &&
    !isPublic &&
    !lockedByOther &&
    (isOwner ||
      (barBridge.readerId === saved.readerId &&
        barGrown === 0 &&
        barStones.every((s) => s.status === "Unexplored")));
  const barAsk = barBridge ? askOf(barBridge) : null;
  const barBusy =
    (barBridge &&
      barAsk &&
      [bridging, ...bridgesAsked].find(
        (b) => b?.bridgeId === barBridge.id && sameAsk(b.ask, barAsk),
      )) ||
    null;

  /** The Bridge this reader is writing now, and what stopped the last one written, if anything did. */
  const [writingBridgeId, setWritingBridgeId] = useState<string | null>(null);
  const [writeProblem, setWriteProblem] = useState<{
    bridgeId: string;
    message: string;
  } | null>(null);
  const barWriting =
    !!barBridge && (writingBridgeId === barBridge.id || !!barBridge.writing);
  /** The reader's own agent was last asked to write it, until they have read how that ended. */
  const barWriteAsk =
    (barBridge &&
      agent.asks.findLast(
        (a) => a.kind === "writeBridge" && a.bridge?.bridgeId === barBridge.id,
      )) ||
    null;
  const barAsksAgent = !!barWriteAsk && isOpenAsk(barWriteAsk);
  const barUnwritten =
    barWriteAsk &&
    ["declined", "failed", "expired"].includes(barWriteAsk.state) &&
    !readAskIds.includes(barWriteAsk.id)
      ? barWriteAsk
      : null;
  /** Something was asked of it, and its bar says how that goes: this comes before an Era's bar. */
  const isBridgeAtWork =
    !!barBridge &&
    (!!barBusy ||
      barWriting ||
      barAsksAgent ||
      !!barUnwritten ||
      writeProblem?.bridgeId === barBridge.id);
  const mayWrite =
    !!barBridge &&
    canEdit &&
    !isPublic &&
    barStones.some((s) => s.status === "Unexplored");

  /** The reader has read how the last look for another way ended, so the bar can say something newer. */
  const readBarBusy = () => {
    if (!barBusy || "steps" in barBusy || "waiting" in barBusy) return;
    const { askId } = barBusy;
    if (askId) setReadAskIds((ids) => [...ids, askId]);
    else setBridging(null);
  };

  /** Write the bridge: its Unexplored stones explored in order, its bar staying while they are. */
  const writeAcross = async (b: BridgeView) => {
    setWriteProblem(null);
    readBarBusy();
    if (withAgent || !isKnown) {
      try {
        // Not taken for a no, as for a Bridge to build.
        if (!isKnown) throw new ConceptError(NOT_KNOWN);
        await askToWrite(b.id);
      } catch (e) {
        setWriteProblem({
          bridgeId: b.id,
          message:
            e instanceof ConceptError
              ? e.message
              : "Your agent couldn’t be asked.",
        });
      }
      return;
    }
    setWritingBridgeId(b.id);
    setBarBridgeId(b.id);
    setBridges((all) =>
      all.map((x) => (x.id === b.id ? { ...x, writing: true } : x)),
    );
    try {
      await writeBridge(b.id);
      setBarBridgeId(null);
    } catch (e) {
      // The bar stays, to say why.
      setWriteProblem({
        bridgeId: b.id,
        message:
          e instanceof ConceptError
            ? e.message
            : "The bridge couldn't be written.",
      });
    } finally {
      setWritingBridgeId(null);
      void reload();
    }
  };

  const takeAway = async (b: BridgeView) => {
    try {
      deleted(await removeBridge(saved.id, b.id), true);
      setBarBridgeId(null);
      void reload();
    } catch (e) {
      if (e instanceof RefusedError && e.code === "bridgeCemented") {
        setBarBridgeId(b.id);
        void reload();
      }
      setBridging({
        ask: askOf(b) ?? { kind: "loose", looseId: "" },
        bridgeId: b.id,
        error:
          e instanceof ConceptError
            ? e.message
            : "The bridge couldn't be removed.",
      });
    }
  };

  // A refusal because of a lock, and coming back to the page, both may mean the lock changed elsewhere.
  useEffect(() => {
    if (isPublic) return;
    const onLook = () => {
      if (document.visibilityState === "visible") void reload();
    };
    document.addEventListener("visibilitychange", onLook);
    const stop = onLockedOut(() => void reload());
    return () => {
      document.removeEventListener("visibilitychange", onLook);
      stop();
    };
  }, [isPublic, reload]);

  // A lock runs out by itself: look again then, as its holder may have renewed it.
  useEffect(() => {
    if (!lock) return;
    const wait = Date.parse(lock.until) - Date.now();
    const timer = setTimeout(() => void reload(), Math.max(wait, 0) + 1000);
    return () => clearTimeout(timer);
  }, [lock, reload]);

  const takeLock = async () => {
    setLockError(null);
    try {
      setLock(await lockJourney(journey.id));
    } catch (e) {
      setLockError(
        e instanceof ConceptError ? e.message : "It couldn't be locked.",
      );
    }
  };
  const letGo = async () => {
    setLockError(null);
    setConfirmingUnlock(false);
    try {
      await unlockJourney(journey.id);
      setLock(null);
    } catch (e) {
      setLockError(
        e instanceof ConceptError ? e.message : "It couldn't be unlocked.",
      );
    }
  };

  const archive = async (on: boolean) => {
    setArchiveError(null);
    try {
      await archiveJourney(journey.id, on);
      // An answer on its way from before would undo what follows.
      outdate();
      setArchived(on);
      // Archiving took it off the list, and bringing it back doesn't put it there again.
      setListed(false);
    } catch (e) {
      setArchiveError(
        e instanceof ConceptError ? e.message : "Something went wrong.",
      );
    }
  };

  /**
   * Shows the Timeline, at the Concept pointed to if it has an Event. The start of the map is where nobody has chosen
   * anything yet, so all of time shows evenly. The map stays as it is underneath.
   * @param event The one to show, chosen on its Concept's card.
   */
  const showTimeline = (event?: DatedEvent) => {
    replay.stop();
    setChatting(false);
    closeBuilding();
    void lookForDates();
    timelinePlace.current.focusOn = event?.id ?? null;
    if (event) {
      timelinePlace.current.year = null;
      // What was asked for is in the list, so it comes back if it was put away.
      timelinePlace.current.isListHidden = false;
      setEventId(event.id);
      // The way back leads to its card, wherever the reader had pointed to beside it.
      setCursor(event.conceptId);
    } else if (leftTimelineAt.current !== cursorId) {
      timelinePlace.current.year = null;
      setEventId(
        cursorId === journey.rootId
          ? null
          : (timeline.events.find((e) => e.conceptId === cursorId)?.id ?? null),
      );
    }
    setPickedId(null);
    setTiming(true);
  };
  /** Back to the map as it was, or at the Concept of the Event chosen since. */
  const showMap = (at = picked) => {
    leftTimelineAt.current = at ?? cursorId;
    setTiming(false);
    if (at === null) return whenBack(() => focusStone(cursorId));
    setEraId(null);
    if (at === openId) return whenBack(() => point(at));
    setIsOpen(false);
    setCursor(at);
    setFinding(at);
  };
  /** Lights up an Era's Concepts on the map. */
  const lightEra = ({ id }: Era) => {
    setEraId(id);
    setIsOpen(false);
    setPointedLink(null);
    forgetHover();
    moveCamera("era");
  };
  /** From the Timeline, which the focus leaves for the Era's bar. */
  const showEra = (shown: Era) => {
    leftTimelineAt.current = cursorId;
    setTiming(false);
    lightEra(shown);
    toEraBar.current = true;
  };
  const closeEra = () => {
    setEraId(null);
    focusStone(cursorId);
    // The whole map is lit again, and not only what the Concept pointed to is linked to.
    setAtRest(true);
    const at = stones.get(cursorId);
    if (at && !at.folded) bringIntoView(at);
  };
  /** Once the map can take the focus again. */
  const whenBack = (then: () => void) => {
    requestAnimationFrame(then);
  };

  const startReplay = async () => {
    if (await replay.start()) moveCamera("map");
  };
  const stopReplay = () => {
    replay.stop();
    moveCamera("map");
  };

  const focusStone = (id: string) =>
    document
      .querySelector<HTMLElement>(`[data-stone="${id}"]`)
      ?.focus({ preventScroll: true });

  const point = (id: string, highest?: number) => {
    setCursor(id);
    forgetHover();
    focusStone(id);
    if (id === openId) moveCamera("card");
    else bringIntoView(stones.get(id)!, highest);
  };

  // Once the card is closed and the stone unfolded, which its place depends on.
  const isFound =
    finding !== null &&
    !isOpen &&
    !inTimeline &&
    stones.get(finding)?.folded === false;
  useEffect(() => {
    if (!isFound) return;
    // It comes from out of sight, so clear of the journey's name and Goal too.
    point(finding, BELOW_NAME);
    setFinding(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isFound]);

  /** Follows a topic's name in a Chat. On a phone the Chat covers the map, so it closes. */
  const follow = (id: string, wayTo: "open" | "find") => {
    if (isSmall()) setChatting(false);
    if (wayTo === "open" || concepts[id]?.status !== "Unexplored") {
      handlers.current.open(id);
      return;
    }
    setIsOpen(false);
    setCursor(id);
    setFinding(id);
  };

  const neighbour = (dx: number, dy: number): string | undefined => {
    const here = stones.get(cursorId);
    const concept = concepts[cursorId];
    if (!here || !concept) return;
    const nearest = (ids: string[]) =>
      ids
        .flatMap((id) => {
          const s = stones.get(id);
          if (!s || s.folded || id === cursorId) return [];
          const ahead = (s.x - here.x) * dx + (s.y - here.y) * dy;
          const aside =
            Math.abs((s.x - here.x) * dy) + Math.abs((s.y - here.y) * dx);
          return ahead > 8 ? [{ id, cost: ahead + aside * 2, aside }] : [];
        })
        .toSorted((a, b) => a.cost - b.cost);
    const all = Object.values(concepts);
    if (dx) {
      const onPath = all
        .filter((c) => c.parentId === cursorId || c.id === concept.parentId)
        .map((c) => c.id);
      const linked = showCrossLinks
        ? crossLinks.flatMap((l) =>
            l.from === cursorId ? [l.to] : l.to === cursorId ? [l.from] : [],
          )
        : [];
      return (nearest(onPath)[0] ?? nearest(linked)[0])?.id;
    }
    // Up and down a stack of a compact map comes before the stones beside it.
    const stack = all
      .filter(
        (c) =>
          (c.parentId === cursorId && stones.get(c.id)?.below) ||
          (c.id === concept.parentId && here.below),
      )
      .map((c) => c.id);
    const siblings = all
      .filter((c) => c.parentId === concept.parentId && c.side === concept.side)
      .map((c) => c.id);
    return (
      nearest(stack)[0] ??
      nearest(siblings)[0] ??
      nearest(all.map((c) => c.id)).find((n) => n.aside < 260)
    )?.id;
  };

  const onKey = (e: KeyboardEvent) => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    // Leave Escape to the browser while a Hop explanation is open.
    if (document.querySelector("dialog[open], .hop-detail:popover-open"))
      return;
    // Letters, arrows and Backspace belong to whatever is being typed. From the question box, Escape goes back to the
    // text.
    if (
      (e.target as HTMLElement).closest?.(
        "input:is(:not([type]), [type=text], [type=search], [type=email], [type=number], [type=url], [type=tel], [type=password]), textarea, select, [contenteditable]",
      )
    ) {
      if (e.key === "Escape") focusStone(activeId);
      return;
    }
    if (e.key === "?") return setShowingShortcuts(true);
    if (inTimeline) {
      if (e.key === "Escape" || e.key === "t" || e.key === "T") {
        e.preventDefault();
        showMap();
      }
      return;
    }
    if ((e.key === "t" || e.key === "T") && hasTimeline) return showTimeline();
    if (isReplaying) {
      const step = { ArrowLeft: -1, ArrowRight: 1 }[e.key];
      const isOnButton = !!(e.target as HTMLElement).closest?.("button");
      if (e.key === "Escape") stopReplay();
      else if (step) replay.moveTo(replay.step + step);
      else if (e.key === " " && !isOnButton) replay.togglePlaying();
      else return;
      return e.preventDefault();
    }
    const inText = (
      document.activeElement as HTMLElement | null
    )?.classList.contains("text");
    const arrow = {
      ArrowLeft: [-1, 0],
      ArrowRight: [1, 0],
      ArrowUp: [0, -1],
      ArrowDown: [0, 1],
    }[e.key];
    if (arrow) {
      // Leave the arrows to the scrollable list of Asks.
      if ((e.target as HTMLElement).closest?.(".agent-asks")) return;
      // Extends a selection.
      if (e.shiftKey && inText) return;
      if (arrow[1] && cursorId === openId) {
        // Up and down scroll the text while reading.
        if (!inText) focusStone(cursorId);
        return;
      }
      e.preventDefault();
      const next = neighbour(arrow[0], arrow[1]);
      if (next) point(next);
    } else if (e.key === "Escape") {
      const selection = getSelection();
      if (isOpen && selection && !selection.isCollapsed)
        return selection.removeAllRanges();
      if (era) return closeEra();
      if (openId && cursorId !== openId) point(openId);
      else {
        if (!isOpen) setAtRest(true);
        showWholeMap();
      }
    } else if (e.key === "Enter") {
      if (document.activeElement === document.body) open(cursorId);
    } else if (e.key === "Backspace") {
      back();
    } else if (e.key === "f" || e.key === "F") {
      showWholeMap();
    } else if (e.key === "b" || e.key === "B") {
      toggleBranch(cursorId);
    } else if (e.key === "c" || e.key === "C") {
      setShowCrossLinks((v) => !v);
    } else if (e.key === "a" || e.key === "A") {
      setShowAge((v) => !v);
    }
  };
  const keyHandler = useRef(onKey);
  keyHandler.current = onKey;
  useEffect(() => {
    const listener = (e: KeyboardEvent) => keyHandler.current(e);
    addEventListener("keydown", listener);
    return () => removeEventListener("keydown", listener);
  }, []);

  // Closing the card removes the focused element, so hand focus to its pebble.
  // React Flow draws the stones a frame or so later: until then the Concept's id is still on the closing card's text,
  // which would take the focus and then lose it to the page as it hides.
  useEffect(() => {
    if (isOpen || isReplaying || inTimeline) return;
    if (toEraBar.current) {
      toEraBar.current = false;
      // There is none while a Bridge at work has its place.
      const bar = document.querySelector<HTMLElement>(".era-bar");
      if (bar) return bar.focus();
    }
    let wait = 0;
    let tries = 0;
    const focusWhenDrawn = () => {
      const stone = document.querySelector(`[data-stone="${cursorId}"]`);
      if ((!stone || stone.closest(".card")) && ++tries < 30)
        wait = window.setTimeout(focusWhenDrawn, 20);
      else focusStone(cursorId);
    };
    focusWhenDrawn();
    return () => clearTimeout(wait);
  }, [isOpen, cursorId, isReplaying, inTimeline]);

  // ---- Rendering ----------------------------------------------------------------------------------

  /**
   * Makes a topic of a Section or Highlight. The reader's own agent names it and writes it, later, so then there is none
   * to show yet: 'asked', or 'failed'.
   */
  const makeTopic = async (
    id: string,
    kind: "ownTopic" | "highlight",
    details: Details,
  ): Promise<ConceptView | "asked" | "failed"> => {
    if (!isKnown) return "failed";
    if (withAgent) {
      const asked = await askOwnAgent(id, kind, details);
      // One it leads to already is found without asking any model.
      if (asked !== ALREADY_TOPIC) return asked ? "asked" : "failed";
    }
    const [topic] = await ask(id, kind, details);
    return topic ?? "failed";
  };
  const openAsTopic = async (id: string, section: number) => {
    const known = concepts[id].sections?.[section].topic;
    if (known && concepts[known.id]) return open(known.id);
    const topic = await makeTopic(id, "ownTopic", { section });
    if (typeof topic === "string") return;
    // Unless the reader has moved on meanwhile.
    if (latest.current.isOpen && latest.current.activeId === id)
      handlers.current.open(topic.id);
  };
  const openHighlight: StoneActions["openHighlight"] = async (
    id,
    section,
    { words, start },
    inBackground,
  ) => {
    const topic = await makeTopic(id, "highlight", {
      section,
      highlight: words,
      start,
    });
    if (typeof topic === "string") return topic === "asked";
    if (inBackground) explore(topic.id);
    else if (latest.current.isOpen && latest.current.activeId === id)
      handlers.current.open(topic.id);
    return true;
  };
  const showEvent = (id: number) => {
    const event = timeline.events.find((e) => e.id === id);
    if (event) showTimeline(event);
  };
  const mergeConcept = (id: string) => setMerging(concepts[id]);
  const allConcepts = () => Object.values(concepts);
  const hasOthers = Object.keys(concepts).length > 1;
  const handlers = useRef({
    open,
    openAsTopic,
    openHighlight,
    showEvent,
    showWholeMap,
    allConcepts,
    mergeConcept,
    toggleBranch,
  });
  handlers.current = {
    open,
    openAsTopic,
    openHighlight,
    showEvent,
    showWholeMap,
    allConcepts,
    mergeConcept,
    toggleBranch,
  };
  const litBridgeId =
    concepts[hoverId ?? cursorId]?.bridgeId ?? barBridgeId ?? null;
  const asked = useMemo(
    () =>
      new Map([
        ...held.map((id) => [id, "Asking the server…"] as const),
        ...agent.asks
          .filter(isOpenAsk)
          .flatMap((a) =>
            askedTopics(a, (id) => concepts[id]?.status !== "Unexplored"),
          ),
      ]),
    [agent.asks, held, concepts],
  );
  /** Asks the agent, and takes away what an earlier request there failed with. */
  const askAgentHere = useCallback(
    async (...request: Parameters<typeof askOwnAgent>) => {
      const asked = await askOwnAgent(...request);
      if (asked && request[0]) noteUnwritten(request[0], null);
      return asked;
    },
    [askOwnAgent, noteUnwritten],
  );
  /** Asks whose topic isn't on this map: not yet, or deleted since. */
  const offMap = agent.asks
    .filter((a) => a.topicId && !concepts[a.topicId])
    .map((a) => a.id)
    .join();
  const followUps = useMemo(
    () =>
      agent.asks
        .filter((a) => a.kind !== "explore" && askedAt(a))
        .map((a) => (offMap.includes(a.id) ? { ...a, topicId: null } : a)),
    [agent.asks, offMap],
  );
  const actions = useMemo<StoneActions>(
    () => ({
      journeyId: saved.id,
      publicToken: saved.publicToken,
      assets,
      assetsChanged: lookForAssets,
      quotesRenamed: readAllAgain,
      allConcepts: () => handlers.current.allConcepts(),
      panel,
      showPanel: (conceptId, tab) =>
        setPanel(tab === "read" ? null : { conceptId, tab }),
      addPlace: (conceptId, words) =>
        setPanel({ conceptId, tab: "assets", place: words, opened: opening() }),
      usesSources,
      tall: card.small ? undefined : tall,
      toggleTall: () => {
        setTall(!tall);
        keepTall(!tall);
        moveCamera("card");
      },
      canEdit,
      isPublic,
      hasPublicLink,
      fromList,
      isOwner: isOwner && !isPublic && !lockedByOther,
      lockedBy: lockedByOther ? lock.by.name || "Someone else" : null,
      canChat: !isPublic,
      chatting: chatting && !chatWhole,
      toggleChat: () => {
        setBuilding(false);
        setBetweenFrom(null);
        setChatting(!chatting || chatWhole);
        setChatWhole(false);
      },
      staleDiagram,
      dismissStaleDiagram: () => setStaleDiagram(null),
      removePage: async (conceptId, pageId) => {
        await removePage(saved.id, conceptId, pageId);
        await catchUp();
      },
      saveDiagram: async (conceptId, occurrence) => {
        setStaleDiagram(null);
        try {
          const asset = await journeyAssets(saved.id).extract(occurrence);
          setPanel({
            conceptId,
            tab: "assets",
            savedId: asset.id,
            opened: opening(),
          });
          lookForAssets();
        } catch (error) {
          if (
            error instanceof RefusedError &&
            (error.code === "diagramStale" || error.code === "sectionNotFound")
          ) {
            // The reload may replace the entire Section, including its Save button.
            setStaleDiagram(conceptId);
            return loadText(conceptId);
          }
          throw error;
        }
      },
      deleteConcept: (id) => {
        if (isOwner && id !== journey.rootId) setDeletingId(id);
      },
      mergeConcept:
        isOwner && !isPublic && !lockedByOther && hasOthers
          ? (id) => handlers.current.mergeConcept(id)
          : undefined,
      merged,
      writeMerged: (id, writing_) => void writeMerged(id, writing_),
      open: (id) => handlers.current.open(id),
      showEvent: (id) => handlers.current.showEvent(id),
      askedOf: (id) => asked.get(id),
      exploreInBackground: (id) => {
        if (canEdit) explore(id);
      },
      setCursor,
      setHover,
      pointAtLink: setPointedLink,
      agentReady: isKnown,
      withAgent,
      followUps,
      cancelAsk: agent.cancel,
      ask: (id, kind, details) => {
        if (!isKnown) return;
        if (withAgent) return askAgentHere(id, kind, details);
        void ask(id, kind, details);
      },
      openAsTopic: (id, section) =>
        void handlers.current.openAsTopic(id, section),
      openHighlight: (...highlight) =>
        handlers.current.openHighlight(...highlight),
      showWholeMap: () => handlers.current.showWholeMap(),
      chooseModel: () => setModels(true),
      refresh: (id) => {
        if (!isKnown) return;
        void (withAgent ? askAgentHere(id, "refresh") : refresh(id));
      },
      restore: (id, version) => void restore(id, version),
      versionsOf,
      journeyLinks,
      openJourney: onOpenJourney,
      startJourneyFrom: isPublic ? undefined : setStartingFromId,
      bridgeFrom:
        canEdit && !isPublic
          ? (id) => {
              setChatting(false);
              setChoosingLoose(null);
              setBetweenFrom(id);
              setBuilding(true);
            }
          : undefined,
      toggleBranch: (id) => handlers.current.toggleBranch(id),
      litBridgeId,
      openBridges: openBridgeIds,
    }),
    [
      ask,
      followUps,
      agent.cancel,
      askAgentHere,
      isKnown,
      withAgent,
      asked,
      saved.publicToken,
      assets,
      lookForAssets,
      usesSources,
      panel,
      tall,
      card.small,
      moveCamera,
      staleDiagram,
      canEdit,
      catchUp,
      chatting,
      chatWhole,
      isPublic,
      hasPublicLink,
      fromList,
      isOwner,
      lockedByOther,
      lock,
      journey.rootId,
      hasOthers,
      merged,
      writeMerged,
      explore,
      refresh,
      restore,
      versionsOf,
      setCursor,
      setHover,
      journeyLinks,
      onOpenJourney,
      litBridgeId,
      openBridgeIds,
      saved.id,
      loadText,
      readAllAgain,
    ],
  );

  const activeLinks = useCardLinks(
    crossLinks,
    activeId,
    (id) => concepts[id].name,
  );
  const activeEvents = useCardEvents(timeline.events, activeId);
  // The topics beside the card are out of sight on a small screen, so the card lists them.
  const cardTopics = useMemo(
    () => (card.small ? childrenOf(journey, activeId) : NO_TOPICS),
    [card.small, journey, activeId],
  );
  const all = Object.values(shown.concepts);
  const ownerOf = useMemo(
    () => nameOwners(Object.values(shown.concepts)),
    [shown.concepts],
  );
  // A collapsed stone stands for what it hides.
  const lit =
    foreground &&
    new Set([...foreground.concepts].map((id) => hidden.get(id) ?? id));
  const nodes: StoneNodeType[] = [...frame.entries()].flatMap(([id, s]) => {
    const concept = shown.concepts[id];
    if (!concept) return [];
    const isTopic = concept.status === "Unexplored";
    return [
      {
        id,
        type: "stone" as const,
        position: { x: s.x - s.w / 2, y: s.y - s.h / 2 },
        width: s.w,
        height: s.h,
        zIndex: id === openId ? 20 : s.folded ? 0 : isTopic ? 2 : 4,
        className: s.folded ? "folded" : undefined,
        data: {
          concept,
          isOpen: id === openId,
          isCursor: id === (isReplaying ? placeId : cursorId),
          folded: s.folded,
          unexplored: isTopic
            ? 0
            : all.filter(
                (c) =>
                  c.parentId === id &&
                  c.status === "Unexplored" &&
                  stones.get(c.id)?.folded,
              ).length,
          beyond:
            isReplaying || id === journey.rootId ? 0 : (branches.get(id) ?? 0),
          collapsed: collapsed.has(id),
          alreadyOnMap: isTopic && (ownerOf(concept.name)?.id ?? id) !== id,
          links: id === activeId ? activeLinks : NO_LINKS,
          events: id === activeId ? activeEvents : NO_EVENTS,
          topics: id === activeId ? cardTopics : NO_TOPICS,
          crossLinks: showCrossLinks
            ? shown.crossLinks.filter((l) => l.from === id || l.to === id)
                .length
            : 0,
          showAge: showAge && !isReplaying,
          goal: concept.parentId === null ? goal : null,
          dimmed: !!lit && !lit.has(id),
          era: eraStones?.has(id) ? litColor : null,
          usesWikipedia: saved.useWikipedia,
          usesZotero: !!saved.useZotero,
          reader: saved.reader ?? null,
          readerId: saved.readerId ?? null,
        },
      },
    ];
  });

  const canReplay =
    !isPublic && all.filter((c) => c.status === "Reading").length > 1;
  const previousConcept = isOpen ? concepts[trail.at(-2) ?? ""] : active;

  /** A small screen's toolbar has no room for it: the Timeline is one of the options there. */
  const viewSwitch = hasTimeline && !card.small && (
    <ViewSwitch view="map" onTimeline={() => showTimeline()} />
  );

  /** What a Bridge left to the agent joins, by names that may have gone since. */
  const bridgeName = ({ kind, bridge, conceptIds }: AskView) => {
    if (kind === "writeBridge") {
      const b = bridges.find((b) => b.id === bridge?.bridgeId);
      const end = b && (b.toId ? concepts[b.toId] : stonesOf(b).at(-1));
      return `to ${end?.name ?? "a topic"}`;
    }
    const [from, to] = conceptIds.map((id) => concepts[id]?.name);
    const looseId = bridge?.looseTopicId;
    const end = looseId
      ? (looseTopics.find((l) => l.id === looseId)?.name ??
        Object.values(concepts).find((c) => c.looseTopicId === looseId)?.name)
      : to;
    return `${from ? `from ${from} ` : ""}to ${end ?? "a topic"}`;
  };
  const dateAsks = agent.asks.filter((a) => a.kind === "dates");
  const findingDates = dateAsks.find(isOpenAsk);
  const latestDates = findingDates ?? dateAsks.at(-1);
  /** Somebody else's journey is only dated by the reader's own agent, which they haven't chosen. */
  const needsAgent = !mayFindWithModel && !withAgent;
  const findDates = (agent.isOn || mayFindWithModel) && (
    <button
      className="find-dates-button"
      disabled={
        needsAgent || datesHeld || !!findingDates || dates.phase === "running"
      }
      onClick={() => {
        if (card.small && !inTimeline) showWholeMap();
        findDatesNow();
      }}
    >
      {needsAgent ? "Find dates (tick My agent)" : datesLabel(dates.view)}
    </button>
  );
  const datesPanel = mayFindWithModel && dates.phase !== "closed" && (
    <FindDates dates={dates} />
  );
  const wentOn = useRef(false);
  useEffect(() => {
    if (!goesOnWithDates || !mayFindWithModel || wentOn.current) return;
    wentOn.current = true;
    if (card.small) showWholeMap();
    // It was the in-app model's, whatever is chosen for what is asked next.
    void findWithModel();
    // Once, as the journey opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  /** What the toolbar offers beside going back and out: a small screen has them behind one button. */
  const options = (
    <>
      {hasTimeline && card.small && (
        <button onClick={() => showTimeline()}>Timeline</button>
      )}
      {!isOpen && canReplay && (
        <button
          onClick={() => void startReplay()}
          data-tip="See how this map grew"
        >
          Replay
        </button>
      )}
      {!isPublic && (
        <button
          aria-label="Chat about the whole journey"
          aria-pressed={chatting && chatWhole}
          onClick={() => {
            setBuilding(false);
            setBetweenFrom(null);
            setChatting(!chatting || !chatWhole);
            setChatWhole(true);
          }}
          data-tip="Chat about the whole journey"
        >
          Chat
        </button>
      )}
      {canEdit && !isPublic && (
        <button
          aria-pressed={building}
          onClick={() => {
            setChatting(false);
            setBuilding((on) => !on);
          }}
          data-tip="Find a way from the map to a topic that isn't on it"
        >
          Build a bridge
          {looseTopics.length > 0 && (
            <span className="count">{looseTopics.length}</span>
          )}
        </button>
      )}
      <label data-tip="Show or hide Cross-links" data-key="C">
        <input
          type="checkbox"
          aria-keyshortcuts="C"
          checked={showCrossLinks}
          onChange={(e) => setShowCrossLinks(e.target.checked)}
        />
        Cross-links{crossLinks.length > 0 && ` (${crossLinks.length})`}
      </label>
      <label
        data-tip="Show how long ago each Concept was explored"
        data-key="A"
      >
        <input
          type="checkbox"
          aria-keyshortcuts="A"
          checked={showAge}
          onChange={(e) => setShowAge(e.target.checked)}
        />
        Age
      </label>
      {findDates}
      {agent.isOn && (
        <label
          className="agent-choice"
          data-tip="Leave Explore, Questions, Bridges, Find dates and what else you ask of a topic to your agent"
        >
          <input
            type="checkbox"
            checked={withAgent}
            onChange={(e) => agent.choose(e.target.checked)}
          />
          My agent
        </label>
      )}
      {canCompact && (
        <label data-tip="Stack long runs of Concepts, for a narrower map">
          <input
            type="checkbox"
            checked={compact}
            onChange={(e) => {
              setCompact(e.target.checked);
              keepCompact(e.target.checked);
              if (!isOpen) refit();
            }}
          />
          Compact
        </label>
      )}
    </>
  );

  return (
    <StoneActionsContext value={actions}>
      <div
        className="canvas"
        data-reading={isOpen || undefined}
        data-chatting={besidePanel || undefined}
        data-small={card.small || undefined}
        data-timeline={inTimeline || undefined}
        data-narrow={card.narrow || undefined}
        data-full={
          (fullHeight && !card.small && isInPlace && !inTimeline) || undefined
        }
        style={
          {
            "--zoom": zoom,
            "--card-w": `${card.w}px`,
            "--card-h": `${card.h}px`,
          } as React.CSSProperties
        }
      >
        {/* Under the Timeline, neither the keyboard nor a screen reader finds the map. */}
        <div className="map" inert={inTimeline}>
          <ReactFlow
            nodes={nodes}
            nodeTypes={nodeTypes}
            forceColorMode="light"
            defaultViewport={initialViewport}
            minZoom={MIN_ZOOM}
            maxZoom={1.6}
            nodesDraggable={false}
            nodesConnectable={false}
            nodesFocusable={false}
            elementsSelectable={false}
            zoomOnDoubleClick={false}
            disableKeyboardA11y
            deleteKeyCode={null}
            selectionKeyCode={null}
            onPaneClick={() => !isOpen && setAtRest(true)}
            onMoveEnd={(_, view) => {
              const s = stones.get(activeId);
              if (!s || !isOpen) return setStrayed(false);
              const home = viewportOn(s);
              setIsInPlace(
                Math.abs(view.zoom - home.zoom) < 0.05 &&
                  Math.abs(view.x - home.x) < 40 &&
                  Math.abs(view.y - home.y) < 40,
              );
              const [cx, cy] = [
                s.x * view.zoom + view.x,
                s.y * view.zoom + view.y,
              ];
              setStrayed(
                view.zoom < 0.75 ||
                  view.zoom > 1.25 ||
                  cx < 0 ||
                  cx > mapWidth() ||
                  cy < 0 ||
                  cy > innerHeight,
              );
            }}
          >
            <Ground />
            <Connections
              journey={shown}
              stones={frame}
              settled={shownStones}
              foreground={foreground}
              focusId={focusId}
              openId={openId}
              activeId={placeId}
              showCrossLinks={showCrossLinks}
              hidden={hidden}
              bridges={bridges}
              zoom={zoom}
            />
            {isOpen && !card.small && all.length > 5 && (
              <MiniMap
                pannable
                zoomable
                // A click goes there, as a drag does.
                onClick={(_, at) =>
                  void flow.setCenter(at.x, at.y, {
                    zoom: flow.getZoom(),
                    duration: prefersReducedMotion() ? 0 : 380,
                  })
                }
                nodeComponent={MiniStone}
                nodeClassName={(n) => {
                  const {
                    concept,
                    isOpen: open_,
                    folded,
                  } = (n as StoneNodeType).data;
                  return folded
                    ? "mini-folded"
                    : open_
                      ? "mini-open"
                      : `mini-${concept.status.toLowerCase()}`;
                }}
                maskColor="rgb(206 210 203 / 0.55)"
                ariaLabel="Overview of the Knowledge Journey"
              />
            )}
          </ReactFlow>
        </div>

        {isPublic ? (
          <div className="masthead" role="banner">
            <span className="brand">
              <Logo />
              <strong>Lapillos</strong>
            </span>
            <p className="whose-journey">
              {fromList ? (
                <a href={PUBLIC_LIST}>All public journeys</a>
              ) : (
                "A journey shared by its link, to read"
              )}
            </p>
            {goal && <GoalLine goal={goal} />}
          </div>
        ) : (
          <Masthead
            onHome={onLeave}
            onMenu={() => {
              lookForAssets();
              if (isOwner) measureExports();
            }}
            note={
              [
                // First, as a phone may have room for no more.
                listed
                  ? "On the Public list"
                  : hasPublicLink && "Anyone with its link can read it",
                isOwner
                  ? sharing !== "private" &&
                    `Shared with everyone${sharing === "read" ? " to read" : " to add to"}`
                  : `${ownerName(saved.owner)}’s journey${canEdit ? ", shared to add to" : ", shared to read"}`,
              ]
                .filter(Boolean)
                .join(". ") || null
            }
            onShortcuts={() => setShowingShortcuts(true)}
            journey={{
              name: concepts[journey.rootId].name,
              items: [
                {
                  label: "Journey overview",
                  title:
                    "How it began and was set up, what it has become, and how you have read it",
                  to: overviewAddressOf(journey.id),
                  onSelect: () =>
                    goTo(
                      overviewAddressOf(journey.id),
                      concepts[journey.rootId].name,
                    ),
                },
                ...(assets.length > 0
                  ? [
                      {
                        label: `Assets (${assets.length})`,
                        onSelect: () => {
                          const id =
                            active.status === "Reading"
                              ? active.id
                              : journey.rootId;
                          show(id);
                          setPanel({
                            conceptId: id,
                            tab: "assets",
                            whole: true,
                            opened: opening(),
                          });
                        },
                      },
                    ]
                  : []),
                ...(isOwner
                  ? [
                      {
                        label: "Share…",
                        onSelect: () => setShowingShare(true),
                      },
                      ...(lockedByOther
                        ? []
                        : [
                            {
                              label: "Rename…",
                              onSelect: () => setRenaming(true),
                            },
                            {
                              label: goal ? "Change goal…" : "Set goal…",
                              onSelect: () => setChangingGoal(true),
                            },
                          ]),
                    ]
                  : []),
                ...(canLock && !lock
                  ? [
                      {
                        label: "Lock for editing",
                        title:
                          "Only you can change it until you unlock it. It unlocks by itself after 12 hours without a change.",
                        onSelect: () => void takeLock(),
                      },
                    ]
                  : []),
                ...(holdsLock
                  ? [{ label: "Unlock", onSelect: () => void letGo() }]
                  : lockedByOther && isOwner
                    ? [
                        {
                          label: "Unlock…",
                          onSelect: () => setConfirmingUnlock(true),
                        },
                      ]
                    : []),
                // Only its owner sees what a journey has cost.
                ...(isOwner
                  ? [
                      {
                        label: "Costs of this journey",
                        onSelect: () => setShowingCosts(true),
                      },
                    ]
                  : []),
                // Only its owner takes a journey whole.
                ...(isOwner
                  ? [
                      {
                        label: "Export journey",
                        apart: true,
                        download: exportUrl(journey.id),
                        note: exportNote(missingFiles, tooLarge?.journey),
                        title:
                          "Download it all, text, sources and files included, as one JSON file",
                      },
                      {
                        label: "Export as Markdown",
                        download: `${exportUrl(journey.id)}?for=markdown`,
                        title:
                          "Download all current text with Zotero citation keys and source footnotes",
                      },
                      {
                        label: "Export for a repository",
                        download: `${exportUrl(journey.id)}?for=commit`,
                        note: exportNote(missingFiles, tooLarge?.repository),
                        title:
                          "A file to commit beside the code: all of it too, but nothing about who read it",
                      },
                    ]
                  : []),
                ...(isOwner
                  ? [
                      archived
                        ? {
                            label: "Bring back",
                            title: "Put it in the library's main list again",
                            onSelect: () => void archive(false),
                          }
                        : {
                            label: "Archive journey",
                            title:
                              "Take it out of the library's main list. Nothing in it changes.",
                            note: listed
                              ? "Takes it off the Public list too. Bringing it back doesn’t list it again."
                              : undefined,
                            onSelect: () => void archive(true),
                          },
                      {
                        label: "Delete journey…",
                        onSelect: () => setConfirmingDelete(true),
                        danger: true,
                        apart: true,
                      },
                    ]
                  : []),
              ],
            }}
          >
            {isOwner && (archived || archiveError) && (
              <p className="journey-note archived-note">
                {archiveError ? (
                  <span role="alert">{archiveError}</span>
                ) : (
                  <>
                    Archived.{" "}
                    <button onClick={() => void archive(false)}>
                      Bring back
                    </button>
                  </>
                )}
              </p>
            )}
            {(lock || lockError) && (
              <LockLine
                lock={lock}
                holdsLock={holdsLock}
                canUnlock={holdsLock || isOwner}
                confirming={confirmingUnlock}
                error={lockError}
                onUnlock={() =>
                  holdsLock ? void letGo() : setConfirmingUnlock(true)
                }
                onConfirm={() => void letGo()}
                onKeep={() => setConfirmingUnlock(false)}
              />
            )}
            {goal && <GoalLine goal={goal} />}
          </Masthead>
        )}
        {showingShare && (
          <ShareJourney
            journeyId={journey.id}
            name={concepts[journey.rootId].name}
            sharing={sharing}
            onShared={setSharing}
            publicLink={publicLink}
            onPublicLink={(link) => {
              outdate();
              setPublicLink(link);
            }}
            listed={listed}
            onListed={(on) => {
              outdate();
              setListed(on);
            }}
            archived={archived}
            hasGoal={!!goal}
            onClose={() => setShowingShare(false)}
          />
        )}
        {renaming && (
          <JourneyGoal
            journeyId={journey.id}
            name={startName}
            goal={null}
            onSaved={() => {
              setRenaming(false);
              void reload();
            }}
            onClose={() => setRenaming(false)}
          />
        )}
        {changingGoal && (
          <JourneyGoal
            journeyId={journey.id}
            goal={goal}
            seenBy={
              listed
                ? "Any visitor to the Public list"
                : publicLink && "Anyone with the public link"
            }
            onSaved={(next) => {
              setGoal(next);
              setChangingGoal(false);
            }}
            onClose={() => setChangingGoal(false)}
          />
        )}
        {startingFromId && concepts[startingFromId] && (
          <TopicJourney
            journeyId={journey.id}
            conceptId={startingFromId}
            started={journeyLinks.filter(
              (l) => l.way === "started" && l.concept === startingFromId,
            )}
            onStarted={(link) =>
              setJourneyLinks((all) =>
                all.some(
                  (l) => l.way === link.way && l.journey === link.journey,
                )
                  ? all
                  : [...all, link],
              )
            }
            onOpenJourney={(id, conceptId) => {
              setStartingFromId(null);
              onOpenJourney(id, conceptId);
            }}
            onClose={() => setStartingFromId(null)}
          />
        )}
        {deletingId && concepts[deletingId] && (
          <DeleteConcept
            journeyId={journey.id}
            branch={branchOf(journey, deletingId)}
            bridgesEnding={bridgesGoingWith(
              journey,
              deletingId,
              bridges,
              openBridgeIds,
            )}
            onDeleted={deleted}
            onCancel={() => setDeletingId(null)}
          />
        )}
        {merging && (
          <MergeConcepts
            journeyId={journey.id}
            concept={merging}
            others={Object.values(concepts).filter((c) => c.id !== merging.id)}
            onMerged={showMerge}
            onCancel={() => setMerging(null)}
          />
        )}
        {showingShortcuts && (
          <Shortcuts onClose={() => setShowingShortcuts(false)} />
        )}

        {showingCosts && (
          <JourneyCosts
            id={journey.id}
            name={concepts[journey.rootId].name}
            nameOf={(id) => concepts[id]?.name}
            onClose={() => setShowingCosts(false)}
          />
        )}
        {models && (
          <ModelsDialog
            ranOut={models === true ? null : models}
            onClose={() => setModels(null)}
            // A Concept that never got its text can be written again as it was asked for. Other requests are asked again
            // on the card, where their words are.
            onTryAgain={
              models !== true &&
              concepts[models.conceptId]?.status === "Unexplored"
                ? () => handlers.current.open(models.conceptId)
                : undefined
            }
          />
        )}
        {confirmingDelete && (
          <DeleteJourney
            journeyId={journey.id}
            name={concepts[journey.rootId].name}
            explored={
              Object.values(concepts).filter((c) => c.status !== "Unexplored")
                .length
            }
            onDeleted={onDeleted}
            onCancel={() => setConfirmingDelete(false)}
          />
        )}

        {chatting && !isPublic && !isReplaying && (
          <ChatPanel
            journeyId={journey.id}
            concept={active}
            start={concepts[journey.rootId]}
            concepts={concepts}
            whole={chatWhole}
            onWhole={setChatWhole}
            // Each Concept that goes may have been merged into this one, and its Chat with it.
            changes={Object.keys(journey.heirs).length}
            hasSources={usesSources}
            canAdd={canEdit}
            onAdded={async () => {
              await catchUp();
            }}
            onStartedJourney={(link) =>
              setJourneyLinks((all) =>
                all.some(
                  (l) => l.way === link.way && l.journey === link.journey,
                )
                  ? all
                  : [...all, link],
              )
            }
            onOpenJourney={onOpenJourney}
            onAddedPage={async () => {
              await catchUp();
            }}
            onShowAsset={(savedId, conceptId) => {
              if (!isOpen || active.id !== conceptId) show(conceptId);
              setPanel({
                conceptId,
                tab: "assets",
                savedId,
                opened: opening(),
              });
              lookForAssets();
            }}
            onKeptLoose={(loose) =>
              setLooseTopics((all) =>
                all.some((l) => l.id === loose.id) ? all : [...all, loose],
              )
            }
            onBridgeLoose={(id) => {
              setChatting(false);
              setBetweenFrom(null);
              setChoosingLoose(id);
              setBuilding(true);
            }}
            onOpen={(id) => follow(id, "open")}
            onShow={(id) => follow(id, "find")}
            onClose={closeChat}
          />
        )}
        {building && canEdit && !isPublic && !isReplaying && (
          <BuildBridge
            key={choosingLoose ?? betweenFrom ?? "build"}
            choose={choosingLoose}
            betweenFrom={betweenFrom}
            journeyId={saved.id}
            looseTopics={looseTopics}
            at={active.status === "Reading" ? active : null}
            explored={Object.values(concepts).filter(
              (c) => c.status === "Reading",
            )}
            readerId={saved.readerId ?? null}
            isOwner={isOwner}
            bridging={bridging}
            asked={bridgesAsked}
            withAgent={withAgent}
            onCancelAsk={(id) => void agent.cancel(id)}
            onBridge={(loose, reach, from) =>
              void bridge({ kind: "loose", looseId: loose.id }, reach, from)
            }
            onBridgeBetween={(from, to, reach, why) =>
              void bridge({ kind: "between", from, to, why }, reach, null)
            }
            onMore={() => {
              if (bridging && "capReached" in bridging)
                void bridge(
                  bridging.ask,
                  bridging.reach,
                  bridging.from,
                  bridging.replacing,
                  true,
                );
            }}
            onNoMore={() => setBridging(null)}
            onChanged={setLooseTopics}
            onOnMap={(id) => handlers.current.open(id)}
            onClose={closeBuilding}
          />
        )}
        {inTimeline && (
          <Timeline
            dates={
              findDates && (
                <div className="find-dates">
                  {findDates}
                  {latestDates && <p role="status">{askLine(latestDates)}</p>}
                  {findingDates && (
                    <button onClick={() => void agent.cancel(findingDates.id)}>
                      Cancel
                    </button>
                  )}
                  {agent.error && <p role="alert">{agent.error}</p>}
                  {datesPanel}
                </div>
              )
            }
            timeline={timeline}
            concepts={concepts}
            chosenId={eventId}
            onChoose={(event) => {
              setEventId(event?.id ?? null);
              setPickedId(event?.conceptId ?? null);
            }}
            place={timelinePlace}
            editing={
              canEdit && !isPublic
                ? {
                    journeyId: saved.id,
                    readerId: saved.readerId ?? null,
                    isOwner,
                    onChanged: lookForDates,
                  }
                : null
            }
            onMap={() => showMap()}
            wayBack={
              !card.small
                ? null
                : isOpen && (picked === null ? !strayed : picked === activeId)
                  ? "Back to the text"
                  : "Map"
            }
            onRead={(id) => {
              leftTimelineAt.current = id;
              setEraId(null);
              // A card that was open already doesn't take the focus by itself.
              if (id === openId) whenBack(() => focusStone(id));
              open(id);
            }}
            onShow={showMap}
            onShowEra={showEra}
          />
        )}
        {era && !inTimeline && !isBridgeAtWork && (
          <EraBar
            era={era}
            eras={erasToShow}
            color={litColor!}
            concepts={duringEra.get(era.id)!.size}
            hidden={
              [...duringEra.get(era.id)!].filter((id) => seenAs(id) !== id)
                .length
            }
            onEra={lightEra}
            onClose={closeEra}
          />
        )}
        {barBridge &&
          !isReplaying &&
          !inTimeline &&
          (!era || isBridgeAtWork) && (
            <BridgeBar
              key={barBridge.id}
              bridge={barBridge}
              stones={barStones}
              from={concepts[barBridge.fromId]}
              to={barBridge.toId ? concepts[barBridge.toId] : undefined}
              readerId={saved.readerId ?? null}
              grown={barGrown}
              canRemove={mayRemove}
              canAsk={mayRemove && canEdit}
              working={
                (!!barBusy && ("steps" in barBusy || "waiting" in barBusy)) ||
                barWriting ||
                barAsksAgent
              }
              withAgent={withAgent}
              onCancelAsk={
                barBusy && "waiting" in barBusy
                  ? () => void agent.cancel(barBusy.askId!)
                  : barAsksAgent
                    ? () => void agent.cancel(barWriteAsk.id)
                    : null
              }
              canWrite={mayWrite}
              writing={barWriting || barWriteAsk?.state === "taken"}
              onWrite={() => void writeAcross(barBridge)}
              more={
                barBusy && "capReached" in barBusy ? barBusy.capReached : null
              }
              onMore={() => {
                if (barBusy && "capReached" in barBusy)
                  void bridge(
                    barBusy.ask,
                    barBusy.reach,
                    barBusy.from,
                    barBusy.replacing,
                    true,
                  );
              }}
              onNoMore={() => setBridging(null)}
              status={
                writeProblem?.bridgeId === barBridge.id
                  ? writeProblem.message
                  : barWriting
                    ? "Its topics appear as each is written."
                    : barAsksAgent
                      ? askLine(barWriteAsk)
                      : !barBusy
                        ? barUnwritten && askLine(barUnwritten)
                        : "steps" in barBusy
                          ? (barBusy.steps.at(-1) ?? "Finding another way…") +
                            spentSoFar(barBusy.spent)
                          : "waiting" in barBusy
                            ? barBusy.waiting
                            : "noBridge" in barBusy
                              ? barBusy.noBridge
                              : "error" in barBusy
                                ? barBusy.error
                                : null
              }
              onTryAnother={(reach) => {
                if (barAsk)
                  void bridge(barAsk, reach, barBridge.fromId, barBridge);
              }}
              onRemove={() => void takeAway(barBridge)}
              onClose={() => {
                setClosedBarId(barBridge.id);
                setBarBridgeId(null);
                setWriteProblem(null);
                if (barUnwritten)
                  setReadAskIds((ids) => [...ids, barUnwritten.id]);
                readBarBusy();
              }}
            />
          )}
        {!isReplaying && !inTimeline && (
          <div className="map-panels">
            {!(card.small && isOpen && !dates.problem) && datesPanel}
            {agent.follows && !(card.small && isOpen && !agent.error) && (
              <AskPanel
                asks={agent.asks}
                withAgent={withAgent}
                listening={agent.listening}
                isAtWork={agent.isAtWork}
                error={agent.error}
                nameOf={(id) => concepts[id]?.name}
                bridgeName={bridgeName}
                bridgeEnd={(ask) => {
                  const made = bridges.find(
                    (b) => b.id === ask.bridge?.bridgeId,
                  );
                  return made && stonesOf(made).at(-1)?.id;
                }}
                onShow={(id) => follow(id, "find")}
                onCancel={(id) => void agent.cancel(id)}
                onOpen={(id) => handlers.current.open(id)}
              />
            )}
          </div>
        )}
        {writingPlan && (
          <WriteJourney
            id={saved.id}
            onOpen={() => {}}
            onClose={() => {
              setWritingPlan(false);
              void reload();
              void lookForDates();
              void dates.look().catch(console.warn);
            }}
          />
        )}
        {isReplaying && <ReplayBar replay={replay} onDone={stopReplay} />}
        <nav
          className="toolbar"
          aria-label="Map"
          hidden={isReplaying || inTimeline}
        >
          {viewSwitch}
          <button
            onClick={back}
            disabled={!previousConcept}
            data-tip="Back to the Concept read before"
            data-key="Backspace"
            aria-keyshortcuts="Backspace"
          >
            {/* A small screen's toolbar has no room for the name once the map is showing. */}
            <span>
              {previousConcept && (isOpen || !card.small)
                ? `Back to ${previousConcept.name}`
                : "Back"}
            </span>
          </button>
          {strayed ? (
            <button onClick={() => moveCamera("card")}>
              Return to the text
            </button>
          ) : (
            // A small screen's toolbar has no room for it once the map is showing.
            (isOpen || !card.small) && (
              <button
                onClick={showWholeMap}
                data-tip="Show the whole map"
                data-key="F"
                aria-keyshortcuts="F"
              >
                {card.small ? "Map" : "Whole map"}
              </button>
            )
          )}
          {card.small ||
          mapWidth() <= NARROW_MAP + (hasTimeline ? SWITCH_ROOM : 0) ? (
            <MapOptions
              on={[
                showAge && "Age",
                compact && canCompact && "Compact",
                withAgent && "My agent",
              ].filter((o) => o !== false)}
              onSwitch={() => isOpen && showWholeMap()}
            >
              {options}
            </MapOptions>
          ) : (
            options
          )}
          {replay.error && <p role="alert">{replay.error}</p>}
        </nav>

        <aside
          className="keys"
          aria-label="Keys"
          hidden={isReplaying || inTimeline}
        >
          <kbd>←</kbd> <kbd>→</kbd> <kbd>↑</kbd> <kbd>↓</kbd> point,{" "}
          <kbd>Enter</kbd> opens, <kbd>Esc</kbd> steps back,{" "}
          <button
            type="button"
            className="button inline"
            onClick={() => setShowingShortcuts(true)}
            aria-keyshortcuts="?"
          >
            <kbd>?</kbd> more
          </button>
        </aside>
      </div>
    </StoneActionsContext>
  );
}

/**
 * How far out the map zooms. Stones are shapes without words by then, but a journey of 100 Concepts still fits whole on
 * a laptop's screen: at 0.2, one of about 55 just did.
 */
const MIN_ZOOM = 0.1;

function useCardLinks(
  crossLinks: CrossLink[],
  id: string,
  nameOf: (id: string) => string,
): CardLink[] {
  return useMemo(
    () =>
      crossLinks.flatMap((l) => {
        if (l.from !== id && l.to !== id) return [];
        const outgoing = l.from === id;
        const otherId = outgoing ? l.to : l.from;
        return [
          {
            id: l.id,
            otherId,
            otherName: nameOf(otherId),
            label: l.label,
            outgoing,
          },
        ];
      }),
    // Names never change once a Concept exists.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [crossLinks, id],
  );
}

/** A Concept's Events for its card: the same list until one of them changes, as any of the journey's may. */
function useCardEvents(events: DatedEvent[], id: string): CardEvent[] {
  const now = useMemo(
    () =>
      JSON.stringify(
        events
          .filter((e) => e.conceptId === id)
          .map((e): CardEvent => ({
            id: e.id,
            name: e.name,
            years: e.when.years,
          })),
      ),
    [events, id],
  );
  return useMemo(() => JSON.parse(now) as CardEvent[], [now]);
}

/** The journey's goal, quietly, under the masthead. */
function GoalLine({ goal }: { goal: string }) {
  return (
    <p className="journey-note goal-line" data-tip={goal}>
      Goal: {goal}
    </p>
  );
}

function MiniStone({ x, y, width, height, className }: MiniMapNodeProps) {
  return (
    <rect
      className={className}
      x={x}
      y={y}
      width={width}
      height={height}
      rx={Math.min(width, height) * 0.45}
    />
  );
}

const timeOf = (date: string) =>
  new Date(date).toLocaleTimeString([], {
    hour: "numeric",
    minute: "2-digit",
  });

/** Who holds the journey's lock, under the masthead, and the way to let go of it. */
function LockLine({
  lock,
  holdsLock,
  canUnlock,
  confirming,
  error,
  onUnlock,
  onConfirm,
  onKeep,
}: {
  lock: JourneyLock | null;
  holdsLock: boolean;
  canUnlock: boolean;
  confirming: boolean;
  error: string | null;
  onUnlock: () => void;
  onConfirm: () => void;
  onKeep: () => void;
}) {
  const who = lock?.by.name || "Someone else";
  return (
    <p className="journey-note lock-note">
      {lock && (
        <>
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <rect x="3.5" y="7" width="9" height="6.5" rx="1.5" />
            <path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2" />
          </svg>
          {confirming ? (
            <>
              {who} is working on this journey. Unlock it anyway?{" "}
              <button onClick={onConfirm}>Unlock</button>{" "}
              <button onClick={onKeep}>Keep it</button>
            </>
          ) : (
            <>
              {holdsLock
                ? "Locked by you"
                : `Locked by ${who} until ${timeOf(lock.until)}`}
              {canUnlock && (
                <>
                  {" "}
                  <button onClick={onUnlock}>Unlock</button>
                </>
              )}
            </>
          )}
        </>
      )}
      {error && <span role="alert"> {error}</span>}
    </p>
  );
}
