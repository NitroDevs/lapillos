import { createContext } from 'react';

// In its own file so that hot reloading a component doesn't replace the context.
export interface StoneActions {
  open(id: string): void;
  exploreInBackground(id: string): void;
  setCursor(id: string): void;
  setHover(id: string | null): void;
  /** Singles out one of the open Concept's Cross-links. */
  pointAtLink(id: string | null): void;
  ask(id: string, kind: 'tellMeMore' | 'moreTopics'): void;
  showWholeMap(): void;
}
export const StoneActionsContext = createContext<StoneActions>(null!);
