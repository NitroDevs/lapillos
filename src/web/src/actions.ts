import { createContext } from 'react';
import type { Details, HighlightView } from './ai';
import type { Asking } from './journey';

// In its own file so that hot reloading a component doesn't replace the context.
export interface StoneActions {
  open(id: string): void;
  exploreInBackground(id: string): void;
  setCursor(id: string): void;
  setHover(id: string | null): void;
  /** Singles out one of the open Concept's Cross-links. */
  pointAtLink(id: string | null): void;
  ask(id: string, kind: Asking, details?: Details): void;
  /** Opens the topic made from one Section, making it the first time. */
  openAsTopic(id: string, section: number): void;
  /** Makes a topic of words highlighted in the text, and opens it, or explores it while the reader reads on. False if it failed. */
  openHighlight(id: string, section: number, highlight: Omit<HighlightView, 'topic'>, inBackground: boolean): Promise<boolean>;
  showWholeMap(): void;
  /** Opens the list of AI models, to switch to another. */
  chooseModel(): void;
}
export const StoneActionsContext = createContext<StoneActions>(null!);
