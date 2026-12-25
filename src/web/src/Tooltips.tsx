import { useEffect, useRef } from "react";

const ID = "tip";
/** Long enough that passing over a control doesn't show one. */
const WAIT = 450;
/** Time to move onto the tooltip itself, to read or select it. */
const LINGER = 150;

/**
 * One tooltip for the page, for whatever has a `data-tip`, in place of the browser's own, which are small, slow and never
 * shown for the keyboard. A `data-key` follows the words in a box of its own: the key that does the same. It shows on
 * hover and on keyboard focus, over any dialog. Nothing may be said only in one, as a touch screen shows none.
 */
export function Tooltips() {
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const tip = box.current!;
    let target: HTMLElement | null = null;
    /** What the reader's focus lands on: a tip on a label is about its checkbox or radio. */
    const controlOf = (on: HTMLElement) =>
      (on instanceof HTMLLabelElement && on.control) || on;
    let timer = 0;
    let lastKey = "";

    const hide = () => {
      clearTimeout(timer);
      const described = target && controlOf(target);
      if (described?.getAttribute("aria-describedby") === ID)
        described.removeAttribute("aria-describedby");
      target = null;
      if (tip.matches(":popover-open")) tip.hidePopover();
    };
    const place = (on: HTMLElement) => {
      const at = on.getBoundingClientRect();
      const { width, height } = tip.getBoundingClientRect();
      const below = at.bottom + 8 + height <= innerHeight - 8;
      tip.style.left = `${Math.max(8, Math.min(innerWidth - width - 8, at.left + at.width / 2 - width / 2))}px`;
      tip.style.top = `${below ? at.bottom + 8 : Math.max(8, at.top - height - 8)}px`;
    };
    const show = (on: HTMLElement) => {
      const text = on.dataset.tip;
      if (!text || !on.isConnected) return;
      target = on;
      tip.textContent = text;
      if (on.dataset.key) {
        const key = document.createElement("kbd");
        key.textContent = on.dataset.key;
        tip.append(" ", key);
      }
      // Again each time, so that it is above a dialog opened since.
      tip.showPopover();
      place(on);
      // Its name may be the same words, which needn't be read twice.
      const control = controlOf(on);
      if (
        !control.hasAttribute("aria-describedby") &&
        control.getAttribute("aria-label") !== text
      )
        control.setAttribute("aria-describedby", ID);
    };
    const tipped = (e: Event) =>
      e.target instanceof Element
        ? e.target.closest<HTMLElement>("[data-tip]")
        : null;

    const onOver = (e: PointerEvent) => {
      if (e.pointerType === "touch") return;
      if (tip.contains(e.target as Node)) return clearTimeout(timer);
      const on = tipped(e);
      if (on && on === target) return clearTimeout(timer);
      clearTimeout(timer);
      timer = window.setTimeout(
        () => {
          hide();
          if (on) show(on);
        },
        on ? WAIT : LINGER,
      );
    };
    const onFocus = (e: FocusEvent) => {
      hide();
      const on = tipped(e);
      // Only as the reader goes from one thing to the next: not when a dialog opens or a menu closes on it.
      if (!/^(Tab|Arrow|Home|End)/.test(lastKey)) return;
      if (!on) return;
      const control = controlOf(on);
      if (control === e.target && control.matches(":focus-visible")) show(on);
    };
    const onKey = (e: KeyboardEvent) => {
      lastKey = e.key;
      if (e.key === "Escape" || e.key === "Enter" || e.key === " ") hide();
    };

    /** Follows its control, as focus may have scrolled it into view, until it is scrolled out of sight. */
    const onScroll = (e: Event) => {
      if (!target || !(e.target as Node).contains(target)) return;
      const at = target.getBoundingClientRect();
      const seen =
        e.target instanceof Element
          ? e.target.getBoundingClientRect()
          : { top: 0, bottom: innerHeight };
      if (at.bottom <= seen.top || at.top >= seen.bottom) hide();
      else place(target);
    };

    // Captured, as the map and the dialogs stop some of these.
    const listening = new AbortController();
    const how = { capture: true, signal: listening.signal };
    document.addEventListener("pointerover", onOver, how);
    document.addEventListener("focusin", onFocus, how);
    document.addEventListener("focusout", hide, how);
    document.addEventListener("keydown", onKey, how);
    document.addEventListener("pointerdown", hide, how);
    document.addEventListener("wheel", hide, { ...how, passive: true });
    document.addEventListener("scroll", onScroll, { ...how, passive: true });
    return () => {
      hide();
      listening.abort();
    };
  }, []);
  return (
    <div ref={box} id={ID} className="tip" role="tooltip" popover="manual" />
  );
}
