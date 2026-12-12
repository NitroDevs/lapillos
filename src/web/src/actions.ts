import { createContext } from 'react';
import type { Details } from './ai';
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
  /** Makes one Section a topic of its own, and opens it. */
  openAsTopic(id: string, section: number): void;
  showWholeMap(): void;
}
export const StoneActionsContext = createContext<StoneActions>(null!);
