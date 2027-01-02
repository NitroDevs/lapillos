import { createContext } from "react";
import type {
  AskView,
  Details,
  DiagramOccurrence,
  HighlightView,
  AssetUse,
  JourneyAsset,
  JourneyLinkView,
  VersionView,
  Visibility,
} from "./ai";
import type { MergeWriting } from "./journey";

// In its own file so that hot reloading a component doesn't replace the context.
export type CardTab = "read" | "sources" | "assets";

export interface CardPanel {
  conceptId: string;
  tab: CardTab;
  /** The Asset just saved, to open on. */
  savedId?: string;
  selectedId?: string;
  /** Opens on the whole journey’s Assets, not only this Concept’s. */
  whole?: boolean;
  /** Words from the text, to add a place of. */
  place?: string;
  /** A new number each time something outside the card opens it, so that Assets starts again where it was asked to. */
  opened?: number;
}

export interface StoneActions {
  journeyId: string;
  /** Set when the journey is shown through its public link. */
  publicToken?: string;
  /** The journey’s Assets, as far as the reader may see them. */
  assets: JourneyAsset[];
  /** Looks the Assets up again, once one has changed. */
  assetsChanged: () => void;
  /** Every Concept of the journey, for an Asset to be linked with. */
  allConcepts: () => AssetUse[];
  /** The tab the open card is on, when not Read. */
  panel: CardPanel | null;
  showPanel: (conceptId: string, tab: CardTab) => void;
  /** Opens Assets on adding a place, filled in with words from the text. */
  addPlace: (conceptId: string, words: string) => void;
  /** The journey is written from Sources, so a Concept without any may still gain some. */
  usesSources: boolean;
  /** The card is as tall as the window. Missing on a small screen, where it is already. */
  tall?: boolean;
  toggleTall: () => void;
  /** False on a journey shared to read: it can be read, but nothing explored, asked or written again. */
  canEdit: boolean;
  /** Read through a public link: no Versions, nothing of the People who read it. */
  isPublic: boolean;
  fromList: boolean;
  /** The journey is the reader's own: only they can delete a Concept from it. */
  isOwner: boolean;
  /** Who locked the journey for editing, while someone other than the reader holds it. */
  lockedBy: string | null;
  /** Anyone signed in may chat, read-only or not. A public link has nobody to chat. */
  canChat: boolean;
  /** Whether the Chat panel is open beside the map. */
  chatting: boolean;
  /** Opens the Chat panel about the open Concept, or closes it. */
  toggleChat: () => void;
  staleDiagram: string | null;
  dismissStaleDiagram: () => void;
  saveDiagram: (
    conceptId: string,
    occurrence: DiagramOccurrence,
  ) => Promise<void>;
  /** Takes a web page a reader added away from a Concept. Throws when it can't. */
  removePage: (conceptId: string, pageId: number) => Promise<void>;
  /** Asks before deleting a Concept and everything that grew from it. */
  deleteConcept: (id: string) => void;
  /** Asks which other Concept is the same topic, and merges the two. Missing where the reader can't, or there is none. */
  mergeConcept?: (id: string) => void;
  /** The merge just done, said on the card of the Concept that stayed. */
  merged: { conceptId: string; name: string; nothingToAdd: boolean } | null;
  /** Asks the AI again for what a merge left to be written. */
  writeMerged: (id: string, writing: MergeWriting) => void;
  open: (id: string) => void;
  /** What the reader's own agent is doing about a topic left to it, while it is. */
  askedOf: (id: string) => string | undefined;
  exploreInBackground: (id: string) => void;
  setCursor: (id: string) => void;
  setHover: (id: string | null) => void;
  /** Singles out one of the open Concept's Cross-links. */
  pointAtLink: (id: string | null) => void;
  ask: (
    id: string,
    kind: Exclude<AskView["kind"], "explore" | "dates">,
    details?: Details,
  ) => Promise<string | undefined> | void;
  agentReady: boolean;
  withAgent: boolean;
  followUps: AskView[];
  cancelAsk: (id: string) => void;
  /** Opens the topic made from one Section, making it the first time. */
  openAsTopic: (id: string, section: number) => void;
  /** Makes a topic of words highlighted in the text, and opens it, or explores it while the reader reads on. False if it failed. */
  openHighlight: (
    id: string,
    section: number,
    highlight: Omit<HighlightView, "topic">,
    inBackground: boolean,
  ) => Promise<boolean>;
  showWholeMap: () => void;
  /** Opens the list of AI models, to switch to another. */
  chooseModel: () => void;
  /** Writes the whole text afresh with the model chosen now, keeping the text it has as an earlier Version. */
  refresh: (id: string) => void;
  /** Brings back an earlier Version of the text. */
  restore: (id: string, version: number) => void;
  /** Every Version of the text, newest first. */
  versionsOf: (id: string) => Promise<VersionView[]>;
  /** Journeys started from a Chat here, and the one this was started from, as far as the reader may read them. */
  journeyLinks: JourneyLinkView[];
  /** Opens another journey at one of its Concepts. */
  openJourney: (journeyId: string, conceptId: string) => void;
  /** Opens the form to start a journey of the reader's own from a topic. Missing on a public link. */
  startJourneyFrom?: (conceptId: string) => void;
  /** Opens Build a bridge on Between two, starting from this topic: "Another way to…". Missing where the reader can't
   * add to the journey. */
  bridgeFrom?: (conceptId: string) => void;
  /** Collapses the branch that grew from a Concept, or shows it again. */
  toggleBranch: (conceptId: string) => void;
  /** The Bridge the reader is pointing at or on, whose stones light up together. */
  litBridgeId: string | null;
  /** The Bridges none of whose stones is explored yet, drawn as a way across the map. */
  openBridges: ReadonlySet<string>;
  /**
   * Marks a Section of a Concept's text, or one of its Passages, personal or public, then reads the text again. The
   * owner's only. Answers what went wrong, or null.
   */
  setVisibility: (
    conceptId: string,
    sectionId: number,
    visibility: Visibility,
    passage?: number,
  ) => Promise<string | null>;
}
export const StoneActionsContext = createContext<StoneActions>(null!);
