import { useLayoutEffect, useRef, useState } from "react";
import type { Stone } from "./layout";

const STIFFNESS = 8.5; // Critically damped, settles in roughly 0.7 s.
const KEYS = ["x", "y", "w", "h"] as const;
type Velocity = Record<(typeof KEYS)[number], number>;

export const prefersReducedMotion = () =>
  matchMedia("(prefers-reduced-motion: reduce)").matches;

/**
 * Follows the target layout with critically damped springs. Stones and the Connections between them are
 * drawn from the same frame, and a new target mid-flight bends the motion instead of restarting it.
 */
export function useSettling(targets: Map<string, Stone>): Map<string, Stone> {
  const [frame, setFrame] = useState(targets);
  const current = useRef(targets);
  const velocity = useRef(new Map<string, Velocity>());

  useLayoutEffect(() => {
    if (prefersReducedMotion()) {
      current.current = targets;
      setFrame(targets);
      return;
    }
    // Newcomers start from wherever their parent is right now.
    const start = new Map<string, Stone>();
    for (const [id, target] of targets) {
      const parent = target.parentId
        ? current.current.get(target.parentId)
        : undefined;
      start.set(
        id,
        current.current.get(id) ??
          (parent
            ? {
                ...target,
                x: parent.x,
                y: parent.y,
                w: target.w * 0.5,
                h: target.h * 0.5,
              }
            : target),
      );
    }
    current.current = start;

    let handle = 0;
    let last = performance.now();
    const step = (now: number) => {
      const dt = Math.min(1, Math.max(0.001, (now - last) / 1000));
      last = now;
      const decay = Math.exp(-STIFFNESS * dt);
      const next = new Map<string, Stone>();
      let moving = false;
      for (const [id, target] of targets) {
        const from = current.current.get(id)!;
        const v = velocity.current.get(id) ?? { x: 0, y: 0, w: 0, h: 0 };
        const stone = { ...target };
        const nextV = { ...v };
        let resting = true;
        for (const key of KEYS) {
          const offset = from[key] - target[key];
          const push = (v[key] + STIFFNESS * offset) * dt;
          nextV[key] = (v[key] - STIFFNESS * push) * decay;
          stone[key] = target[key] + (offset + push) * decay;
          if (
            Math.abs(stone[key] - target[key]) > 0.3 ||
            Math.abs(nextV[key]) > 4
          )
            resting = false;
        }
        if (resting) {
          velocity.current.delete(id);
          next.set(id, target);
        } else {
          moving = true;
          velocity.current.set(id, nextV);
          next.set(id, stone);
        }
      }
      current.current = next;
      setFrame(next);
      if (moving) handle = requestAnimationFrame(step);
    };
    step(last + 8);
    return () => cancelAnimationFrame(handle);
  }, [targets]);

  return frame;
}
