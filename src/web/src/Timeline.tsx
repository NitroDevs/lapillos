import {
  memo,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type RefObject,
  type ReactNode,
} from "react";
import {
  EditEvent,
  mayChange,
  NOT_SHOWN,
  RemoveEvent,
  type EventEditing,
} from "./EditEvent";
import type { Concept } from "./journey";
import { prefersReducedMotion } from "./motion";
import {
  between,
  drawTimeline,
  extentOf,
  longestFitting,
  mostPerYear,
  nearestTo,
  pathAlong,
  pitchFor,
  reachOf,
  spotAt,
  type Mark,
  type Measure,
  type Ribbon,
} from "./ribbon";
import {
  byEra,
  type DatedEvent,
  type Era,
  type JourneyTimeline,
} from "./timelines";

/** How the reader has the Timeline, kept while they are at the map. */
export interface TimelinePlace {
  /** Pixels a year, or null while all of it fits. */
  stretch: number | null;
  /** The one in the middle. */
  year: number | null;
  /** Whether the list is put away, on a small screen, to leave the ribbon all of it. */
  isListHidden: boolean;
  /** The Event to open on with the focus, when one was chosen on its Concept's card. */
  focusOn: number | null;
}

interface Props {
  dates: ReactNode;
  timeline: JourneyTimeline;
  concepts: Record<string, Concept>;
  chosenId: number | null;
  onChoose: (event: DatedEvent | null) => void;
  place: RefObject<TimelinePlace>;
  /** For changing Events by hand. Null where the journey is only read. */
  editing: EventEditing | null;
  onMap: () => void;
  /** What the way back is called on a small screen, which has no room for the switch. */
  wayBack: string | null;
  /** Goes to the map with the Concept's card open. */
  onRead: (conceptId: string) => void;
  /** Goes to the map with the Concept pointed to, and nothing opened: for one that opening would write. */
  onShow: (conceptId: string) => void;
  /** Goes to the map with an Era's Concepts lit up. */
  onShowEra: (era: Era) => void;
}

/** What the masthead covers above the ribbon. */
const ABOVE = 50;
/** The room left under the ribbon, before the toolbar. */
const BELOW = 16;
/** How much further each press stretches time. */
const STEP = 1.6;
/** How wide a very short Event is, close up. */
const CLOSE = 90;
/** The soft edge of a date that is only "about", from the inside out. Its width says nothing, as nobody knows it. */
const SOFT = [0.7, 0.45, 0.2];
const SOFT_STEP = 6;

const LINE = { strong: 17, plain: 15 };
const pen = document.createElement("canvas").getContext("2d")!;
const measured = new Map<string, { w: number; h: number }>();
const measure: Measure = (words, strong, most) => {
  const key = `${strong}${most} ${words}`;
  const known = measured.get(key);
  if (known) return known;
  pen.font = strong
    ? "600 13px 'Schibsted Grotesk Variable'"
    : "400 12px 'Schibsted Grotesk Variable'";
  let [row, rows, widest] = ["", 1, 0];
  for (const word of words.split(" ")) {
    const longer = row ? `${row} ${word}` : word;
    if (row && pen.measureText(longer).width > most) {
      rows++;
      row = word;
    } else row = longer;
    widest = Math.max(widest, pen.measureText(row).width);
  }
  const size = {
    // A single long word breaks, on one more line.
    w: Math.ceil(Math.min(widest, most)) + 1,
    h: (rows + (widest > most ? 1 : 0)) * (strong ? LINE.strong : LINE.plain),
  };
  measured.set(key, size);
  return size;
};

/** The Map | Timeline switch in the toolbar. */
export function ViewSwitch({
  view,
  onMap,
  onTimeline,
}: {
  view: "map" | "timeline";
  onMap?: () => void;
  onTimeline?: () => void;
}) {
  const now = useRef<HTMLButtonElement>(null);
  // Each view has a toolbar of its own, so the press that led to this one left the focus on nothing.
  useEffect(() => {
    if (view === "timeline") now.current?.focus();
  }, [view]);
  return (
    <div className="view-switch" role="group" aria-label="View">
      <button aria-pressed={view === "map"} onClick={onMap}>
        Map
      </button>
      <button
        ref={now}
        aria-pressed={view === "timeline"}
        onClick={onTimeline}
        data-tip={view === "map" ? "Show when it all happened" : undefined}
        data-key={view === "map" ? "T" : undefined}
        aria-keyshortcuts="T"
      >
        Timeline
      </button>
    </div>
  );
}

/** On a small screen, in place of the switch. It takes the focus from the option that led here. */
function WayBack({
  onBack,
  children,
}: {
  onBack: () => void;
  children: string;
}) {
  const button = useRef<HTMLButtonElement>(null);
  useEffect(() => button.current?.focus(), []);
  return (
    <button ref={button} onClick={onBack} aria-keyshortcuts="T">
      {children}
    </button>
  );
}

/** Which Era the map has lit up, and the ways to the ones before and after it. */
export function EraBar({
  era,
  eras,
  color,
  concepts,
  hidden,
  onEra,
  onClose,
}: {
  era: Era;
  /** Those with any Concepts to light up. */
  eras: Era[];
  color: CSSProperties;
  /** How many Concepts it has. */
  concepts: number;
  /** How many of them are folded away behind another stone, which is lit up for them. */
  hidden: number;
  onEra: (era: Era) => void;
  onClose: () => void;
}) {
  const i = eras.indexOf(era);
  const step = (to: Era | undefined, way: string, line: string) => (
    <button
      className="step"
      // Kept at the first and the last, where a button that went would take the focus with it.
      aria-disabled={!to}
      onClick={() => to && onEra(to)}
      aria-label={to ? `${way} era: ${to.name}` : `${way} era`}
      data-tip={to?.name}
    >
      <svg viewBox="0 0 16 16" aria-hidden="true">
        <path d={line} />
      </svg>
    </button>
  );
  return (
    <div
      className="bridge-bar era-bar"
      style={color}
      role="region"
      aria-label={`Era: ${era.name}`}
      aria-describedby="era-about"
      tabIndex={-1}
    >
      {step(eras[i - 1], "Previous", "M10 3L5 8l5 5")}
      <p role="status">
        <strong>{era.name}</strong>
        <span id="era-about">
          {era.when.years} ·{" "}
          {concepts === 1 ? "1 Concept" : `${concepts} Concepts`}
          {hidden > 0 && `, ${hidden} folded away`}
        </span>
      </p>
      {step(eras[i + 1], "Next", "M6 3l5 5-5 5")}
      <button
        className="close"
        onClick={onClose}
        aria-label="Stop showing the era"
        data-tip="Light the whole map again"
        data-key="Esc"
      >
        <svg viewBox="0 0 16 16" aria-hidden="true">
          <path d="M3.5 3.5l9 9m0-9l-9 9" />
        </svg>
      </button>
    </div>
  );
}

/** A journey's dated Events along a winding ribbon of time, beside a list of every one of them, by Era. */
export function Timeline({
  timeline,
  concepts,
  chosenId,
  onChoose,
  place,
  editing,
  onMap,
  wayBack,
  dates,
  onRead,
  onShow,
  onShowEra,
}: Props) {
  const { events, eras } = timeline;
  const scroller = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 0, h: 0 });
  const [stretch, setStretch] = useState(place.current.stretch);
  /** How far down the reader is, in steps of half a screen: what is drawn changes no more often. */
  const [seen, setSeen] = useState(0);
  /** The year to bring to the middle once the ribbon is drawn. */
  const wanted = useRef<number | null>(place.current.year);
  /** Coming back from the map to where the reader was, which the chosen Event may be out of sight of. */
  const isBack = useRef(place.current.year !== null);
  /** Where the last choice was made: the other side follows. */
  const from = useRef<"list" | "ribbon">("list");
  const list = useRef<HTMLDivElement>(null);
  const [isListHidden, setIsListHidden] = useState(place.current.isListHidden);
  const toggleList = () => {
    place.current.isListHidden = !isListHidden;
    setIsListHidden(!isListHidden);
  };
  // The chosen Event may have changed on the ribbon while its row was out of sight.
  useLayoutEffect(() => {
    if (!isListHidden)
      list.current
        ?.querySelector('[data-event][aria-expanded="true"]')
        ?.parentElement?.scrollIntoView({ block: "nearest" });
  }, [isListHidden]);

  // Labels are sized by their words, which another font would get wrong.
  const [fontsReady, setFontsReady] = useState(false);
  useEffect(() => {
    const load = (weight: number) =>
      document.fonts.load(`${weight} 13px 'Schibsted Grotesk Variable'`);
    let left = false;
    void Promise.allSettled([load(400), load(600)]).then(() => {
      if (left) return;
      measured.clear();
      setFontsReady(true);
    });
    return () => {
      left = true;
    };
  }, []);

  const years = useMemo(() => {
    const { first, last } = extentOf([...events, ...eras]);
    return last - first;
  }, [events, eras]);
  const fit = size.w
    ? longestFitting(size.w, size.h - ABOVE - BELOW) / years
    : 0;
  const most = mostPerYear(years, fit);
  const perYear =
    stretch === null ? fit : Math.min(Math.max(stretch, fit), most);
  const drawing = useMemo(
    () =>
      perYear > 0 && fontsReady
        ? drawTimeline(
            events,
            eras,
            perYear,
            size.w,
            pitchFor(size.w, size.h - ABOVE - BELOW),
            measure,
          )
        : null,
    [events, eras, perYear, size, fontsReady],
  );
  const chosen = events.find((e) => e.id === chosenId) ?? null;
  const mark = drawing?.marks.find((m) => m.event === chosen);

  const middleYear = () => {
    const box = scroller.current;
    if (!drawing || !box) return null;
    return drawing.yearAt(
      nearestTo(drawing.ribbon, {
        x: box.clientWidth / 2,
        y: box.scrollTop + (box.clientHeight - ABOVE - BELOW) / 2,
      }),
    );
  };
  const middleNow = useRef(middleYear);
  middleNow.current = middleYear;

  useLayoutEffect(() => {
    const box = scroller.current!;
    let [w, h] = [0, 0];
    const look = () => {
      if (box.clientWidth === w && box.clientHeight === h) return;
      [w, h] = [box.clientWidth, box.clientHeight];
      // The same time stays in the middle as the window changes.
      wanted.current ??= middleNow.current();
      setSize({ w, h });
    };
    look();
    const watch = new ResizeObserver(look);
    watch.observe(box);
    return () => watch.disconnect();
  }, []);
  useEffect(() => {
    place.current.stretch = stretch;
  }, [place, stretch]);

  const isInView = (m: Mark<DatedEvent>) => {
    const box = scroller.current!;
    const y = spotAt(drawing!.ribbon, m.middle).y + ABOVE - box.scrollTop;
    return y > ABOVE + 30 && y < box.clientHeight - BELOW - 30;
  };
  const stretchTo = (next: number, year?: number) => {
    const held = mark && isInView(mark) ? drawing!.yearAt(mark.middle) : null;
    wanted.current = year ?? held ?? middleYear();
    setStretch(next <= fit * 1.01 ? null : Math.min(next, most));
  };

  useLayoutEffect(() => {
    const box = scroller.current;
    if (!box || !drawing || wanted.current === null) return;
    const spot = spotAt(drawing.ribbon, drawing.placeOf(wanted.current));
    box.scrollTop = spot.y - (box.clientHeight - ABOVE - BELOW) / 2;
    wanted.current = null;
    place.current.year = middleNow.current();
  }, [drawing, place]);

  // Choosing on one side brings it into view on the other.
  useEffect(() => {
    if (!drawing) return;
    const stays = isBack.current;
    isBack.current = false;
    if (chosenId === null) return;
    const item = list.current?.querySelector<HTMLElement>(
      `[data-event="${chosenId}"]`,
    );
    item?.parentElement?.scrollIntoView({ block: "nearest" });
    if (from.current === "ribbon") {
      item?.focus({ preventScroll: true });
      from.current = "list";
      return;
    }
    if (stays) return;
    const at = drawing.marks.find((m) => m.event.id === chosenId);
    const box = scroller.current!;
    if (at && !isInView(at))
      box.scrollTo({
        top:
          spotAt(drawing.ribbon, at.middle).y -
          (box.clientHeight - ABOVE - BELOW) / 2,
        behavior: prefersReducedMotion() ? "auto" : "smooth",
      });
    // Only for a new choice: stretching time keeps its own place.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [chosenId, drawing === null]);

  /** An Event's row, to have the focus once the list is as it is after a change. */
  const [toFocus, setToFocus] = useState(
    place.current.focusOn === null ? null : { id: place.current.focusOn },
  );
  useEffect(() => {
    if (!toFocus) return;
    const item = list.current?.querySelector<HTMLElement>(
      `[data-event="${toFocus.id}"]`,
    );
    item?.focus({ preventScroll: true });
    item?.parentElement?.scrollIntoView({ block: "nearest" });
  }, [toFocus]);
  const afterRemoving = async (event: DatedEvent) => {
    const i = events.indexOf(event);
    const next = events[i + 1] ?? events[i - 1];
    // Without an Event there is no Timeline.
    if (!next) onMap();
    if (!(await editing?.onChanged())) throw new Error(NOT_SHOWN);
    if (!next) return;
    onChoose(null);
    setToFocus({ id: next.id });
  };

  const chooseOnRibbon = (event: DatedEvent) => {
    // Chosen already, nothing changes and nothing follows: the next choice may be the list's.
    if (event.id !== chosenId) from.current = "ribbon";
    onChoose(event);
  };
  const closeUp =
    chosen && mark?.isDot && chosen.when.kind === "stretch"
      ? Math.min(CLOSE / (chosen.when.end - chosen.when.start), most)
      : 0;

  return (
    <section
      className="timeline"
      aria-label="Timeline"
      data-list-hidden={isListHidden || undefined}
    >
      <div
        ref={scroller}
        className="timeline-scroll"
        // With the keyboard, the arrows then scroll it. What it shows is all in the list.
        tabIndex={0}
        role="group"
        aria-label="Ribbon of time. The list beside it has every Event."
        onScroll={(e) => {
          const box = e.currentTarget;
          setSeen(Math.round((box.scrollTop / box.clientHeight) * 2));
          // Kept for when the reader comes back from the map.
          place.current.year = middleYear();
        }}
      >
        {drawing && (
          <div
            className="timeline-ground"
            aria-hidden="true"
            style={{
              width: drawing.ribbon.width,
              height: drawing.ribbon.height + BELOW,
              marginTop: ABOVE,
            }}
          >
            <Ground
              drawing={drawing}
              top={((seen - 2) * size.h) / 2}
              bottom={((seen + 4) * size.h) / 2}
              chosen={chosen}
              onChoose={chooseOnRibbon}
            />
          </div>
        )}
      </div>

      <div className="timeline-side" id="timeline-list">
        <div className="timeline-list" ref={list}>
          {dates}
          <EventList
            timeline={timeline}
            concepts={concepts}
            chosen={chosen}
            onChoose={onChoose}
            onRead={onRead}
            onShow={onShow}
            onShowEra={onShowEra}
            editing={editing}
            onSaved={(event) => setToFocus({ id: event.id })}
            onRemoved={afterRemoving}
            onCloseUp={
              chosen && closeUp > perYear * 1.05
                ? () =>
                    stretchTo(
                      closeUp,
                      (chosen.when.start + chosen.when.end) / 2,
                    )
                : null
            }
          />
        </div>
      </div>

      <nav className="toolbar" aria-label="Timeline">
        {wayBack ? (
          <WayBack onBack={onMap}>{wayBack}</WayBack>
        ) : (
          <ViewSwitch view="timeline" onMap={onMap} />
        )}
        <button
          onClick={() => stretchTo(perYear / STEP)}
          disabled={stretch === null}
          aria-label="Squeeze time"
          data-tip="Squeeze time, to see more of it"
        >
          −
        </button>
        <button
          onClick={() => {
            wanted.current = null;
            setStretch(null);
          }}
          aria-pressed={stretch === null}
          data-tip="Show all of it"
        >
          Fit
        </button>
        <button
          onClick={() => stretchTo(perYear * STEP)}
          disabled={perYear >= most}
          aria-label="Stretch time"
          data-tip="Stretch time, to see it closer"
        >
          +
        </button>
        {/* Only where the screen is small: elsewhere the list leaves the ribbon room enough. */}
        <button
          className="list-toggle"
          onClick={toggleList}
          aria-expanded={!isListHidden}
          aria-controls="timeline-list"
          aria-label="List of Events"
          data-tip={isListHidden ? "Show the list" : "Hide the list"}
        >
          <svg viewBox="0 0 16 16" aria-hidden="true">
            <path d="M2.5 4h.01M2.5 8h.01M2.5 12h.01M6 4h7.5M6 8h7.5M6 12h7.5" />
          </svg>
        </button>
      </nav>
    </section>
  );
}

export const eraColor = (i: number) =>
  ({ "--era": `var(--era-${(i % 8) + 1})` }) as CSSProperties;

type Drawn = ReturnType<typeof drawTimeline<DatedEvent, Era>>;

/** The part of the ribbon near what the reader sees, with its marks and labels. */
const Ground = memo(function Ground({
  drawing: { ribbon, marks, labels, eras, ticks },
  top,
  bottom,
  chosen,
  onChoose,
}: {
  drawing: Drawn;
  top: number;
  bottom: number;
  chosen: DatedEvent | null;
  onChoose: (event: DatedEvent) => void;
}) {
  const { width, half } = ribbon;
  const reach = useMemo(() => reachOf(ribbon, marks), [ribbon, marks]);
  const from = Math.max(0, top);
  const to = Math.min(ribbon.height, Math.max(bottom, 0));
  const range = between(ribbon, from, to);
  const within = (y: number) => y > from - 60 && y < to + 60;
  const clip = (a: number, b: number) =>
    b < range.from || a > range.to
      ? null
      : ([Math.max(a, range.from), Math.min(b, range.to)] as const);
  const along = (a: number, b: number, aside = 0) => {
    const part = clip(a, b);
    return part ? pathAlong(ribbon, part[0], part[1], aside) : undefined;
  };
  // The chosen one last, over any it shares a lane with.
  const shown = marks
    .filter((m) => clip(m.from - 20, m.to + 20))
    .toSorted(
      (a, b) => Number(a.event === chosen) - Number(b.event === chosen),
    );
  const alone =
    chosen && !labels.some((l) => l.event === chosen)
      ? marks.find((m) => m.event === chosen)
      : undefined;
  const callout = alone && spotAt(ribbon, alone.middle);

  return (
    <>
      <svg
        style={{ top: from }}
        width={width}
        height={Math.max(0, to - from)}
        viewBox={`0 ${from} ${width} ${Math.max(1, to - from)}`}
      >
        <path
          className="under"
          d={along(0, ribbon.length)}
          strokeWidth={half * 2 + 5}
        />
        {eras.map(({ era, from: a, to: b }, i) => (
          <path
            key={era.id}
            className="era"
            style={eraColor(i)}
            d={along(a, b)}
            strokeWidth={half * 2}
          />
        ))}
        {ticks.map(({ s, text }) => {
          const p = spotAt(ribbon, s);
          return (
            within(p.y) && (
              <path
                key={`${s} ${text}`}
                className="tick"
                d={`M${p.x - p.nx * half} ${p.y - p.ny * half}L${p.x + p.nx * half} ${p.y + p.ny * half}`}
              />
            )
          );
        })}
        <Arrows ribbon={ribbon} from={range.from} to={range.to} />
        {labels.map(
          (l) =>
            (within(l.y) || within(l.to.y)) && (
              <path
                key={l.event.id}
                className="leader"
                data-on={l.event === chosen || undefined}
                d={`M${l.to.x} ${l.to.y}L${l.from.x} ${l.from.y}`}
              />
            ),
        )}
        {/* Easier to press than what is drawn, and under all of it. */}
        {reach.map(
          ({ event, y, area }) =>
            within(y) && (
              <polygon
                key={event.id}
                className="reach"
                points={area.map((p) => `${p.x},${p.y}`).join(" ")}
                data-tip={`${event.name}, ${event.when.text}`}
                onClick={() => onChoose(event)}
              />
            ),
        )}
        {shown.map((m) => {
          const { event, aside } = m;
          const p = spotAt(ribbon, m.middle);
          const dot = { cx: p.x + p.nx * aside, cy: p.y + p.ny * aside };
          const { start, end } = m.isDot
            ? { start: m.middle - 5, end: m.middle + 5 }
            : { start: m.from, end: m.to };
          return (
            <g
              key={event.id}
              className="mark"
              data-kind={event.when.kind}
              data-disputed={event.when.isDisputed || undefined}
              data-on={event === chosen || undefined}
              data-kin={event.conceptId === chosen?.conceptId || undefined}
              data-tip={`${event.name}, ${event.when.text}`}
              onClick={() => onChoose(event)}
            >
              {SOFT.map((opacity, i) => (
                <g key={opacity} className="soft" opacity={opacity}>
                  {event.when.about.start && (
                    <path
                      d={along(
                        Math.max(0, start - (i + 1) * SOFT_STEP),
                        Math.max(0, start - i * SOFT_STEP),
                        aside,
                      )}
                    />
                  )}
                  {event.when.about.end && (
                    <path
                      d={along(
                        end + i * SOFT_STEP,
                        end + (i + 1) * SOFT_STEP,
                        aside,
                      )}
                    />
                  )}
                </g>
              ))}
              {m.isDot ? (
                <circle
                  r="3.6"
                  data-short={event.when.kind === "stretch" || undefined}
                  {...dot}
                />
              ) : (
                <path d={along(m.from + 1, m.to - 1, aside)} />
              )}
            </g>
          );
        })}
      </svg>
      {ticks.map(
        ({ s, text, at }) =>
          at &&
          within(at.y) && (
            <span
              key={`${s} ${text}`}
              className="year"
              style={{ left: at.x, top: at.y, width: at.w }}
            >
              {text}
            </span>
          ),
      )}
      {eras.map(
        ({ era, at }, i) =>
          at &&
          within(at.y) && (
            <span
              key={era.id}
              className="era-name"
              style={{ ...eraColor(i), left: at.x, top: at.y, width: at.w }}
            >
              {era.name}
            </span>
          ),
      )}
      {labels.map(
        (l) =>
          within(l.y) && (
            <button
              key={l.event.id}
              className="event-label"
              tabIndex={-1}
              data-on={l.event === chosen || undefined}
              data-kin={l.event.conceptId === chosen?.conceptId || undefined}
              style={{ left: l.x, top: l.y, width: l.w, height: l.h }}
              // The focus goes to the Event in the list, which says all this to a screen reader.
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => onChoose(l.event)}
            >
              <b>{l.event.name}</b>
              <span>{l.event.when.years}</span>
            </button>
          ),
      )}
      {callout && within(callout.y) && (
        <span
          className="callout"
          style={{
            left: Math.min(Math.max(callout.x, 98), width - 98),
            top: callout.y - half - 8,
          }}
        >
          <b>{chosen!.name}</b>
          <span>{chosen!.when.years}</span>
        </span>
      )}
    </>
  );
});

/** Which way time runs, as every other row runs backwards. */
function Arrows({
  ribbon,
  from,
  to,
}: {
  ribbon: Ribbon;
  from: number;
  to: number;
}) {
  const every = 230;
  const first = Math.ceil(from / every - 0.5);
  const count = Math.max(0, Math.floor(to / every - 0.5) - first + 1);
  return Array.from({ length: count }, (_, i) => {
    const p = spotAt(ribbon, (first + i + 0.5) * every);
    const turn = (Math.atan2(p.nx, -p.ny) * 180) / Math.PI;
    const out = ribbon.half - 4;
    return (
      <path
        key={first + i}
        className="arrow"
        d="M-3 -4L2 0L-3 4"
        transform={`translate(${p.x + p.nx * out} ${p.y + p.ny * out}) rotate(${turn})`}
      />
    );
  });
}

/**
 * Every Event, by Era: the way in for a keyboard and a screen reader. The Events are one tab stop. Up and Down choose the Event
 * before or after, and Home and End the first and last.
 */
function EventList({
  timeline,
  concepts,
  chosen,
  onChoose,
  onRead,
  onShow,
  onShowEra,
  editing,
  onSaved,
  onRemoved,
  onCloseUp,
}: Pick<
  Props,
  | "timeline"
  | "concepts"
  | "onChoose"
  | "onRead"
  | "onShow"
  | "onShowEra"
  | "editing"
> & {
  onSaved: (event: DatedEvent) => void;
  onRemoved: (event: DatedEvent) => Promise<void>;
  chosen: DatedEvent | null;
  /** Stretches time until a very short Event has some length, where it has none. */
  onCloseUp: (() => void) | null;
}) {
  const { events, eras } = timeline;
  const groups = useMemo(() => byEra(timeline), [timeline]);
  const undated = useMemo(() => {
    const dated = new Set(events.map((e) => e.conceptId));
    return Object.values(concepts).filter(
      (c) => c.status !== "Unexplored" && !dated.has(c.id),
    );
  }, [events, concepts]);
  const all = useRef<HTMLDivElement>(null);

  const onKeyDown = (e: React.KeyboardEvent) => {
    const on = (e.target as HTMLElement).closest<HTMLElement>("[data-event]");
    if (!on || e.ctrlKey || e.metaKey || e.altKey) return;
    const i = events.findIndex((x) => String(x.id) === on.dataset.event);
    const next = {
      ArrowUp: i - 1,
      ArrowDown: i + 1,
      Home: 0,
      End: events.length - 1,
    }[e.key];
    if (next === undefined) return;
    e.preventDefault();
    const event = events[next];
    if (!event) return;
    onChoose(event);
    all.current
      ?.querySelector<HTMLElement>(`[data-event="${event.id}"]`)
      ?.focus({ preventScroll: true });
  };

  return (
    <div ref={all} onKeyDown={onKeyDown}>
      <h2>{events.length === 1 ? "1 Event" : `${events.length} Events`}</h2>
      {groups.map(({ era, events: these }) => (
        <section
          key={these[0].id}
          aria-label={
            era?.name ?? (eras.length ? "Outside the eras" : "Every Event")
          }
        >
          {eras.length > 0 && (
            <h3
              data-era={era ? "" : undefined}
              style={era ? eraColor(eras.indexOf(era)) : undefined}
            >
              {era ? era.name : "Outside the eras"}
              {era && <span>{era.when.years}</span>}
            </h3>
          )}
          {era && (
            <button
              className="link show-era"
              onClick={() => onShowEra(era)}
              aria-label={`Show on the map: ${era.name}`}
              data-tip="Light up its Concepts on the map"
            >
              Show on the map
            </button>
          )}
          <ul>
            {these.map((event) => (
              <li
                key={event.id}
                data-kin={event.conceptId === chosen?.conceptId || undefined}
              >
                <EventRow
                  event={event}
                  isChosen={event === chosen}
                  isStop={event === (chosen ?? events[0])}
                  onChoose={onChoose}
                />
                {event === chosen && (
                  <EventMore
                    event={event}
                    concept={concepts[event.conceptId]}
                    onRead={onRead}
                    onShow={onShow}
                    editing={
                      editing && mayChange(editing, event) ? editing : null
                    }
                    onSaved={() => onSaved(event)}
                    onRemoved={() => onRemoved(event)}
                    onCloseUp={onCloseUp}
                  />
                )}
              </li>
            ))}
          </ul>
        </section>
      ))}
      {undated.length > 0 && (
        <details>
          <summary>Concepts without dates ({undated.length})</summary>
          <ul>
            {undated.map((c) => (
              <li key={c.id}>
                <button className="link" onClick={() => onShow(c.id)}>
                  {c.name}
                </button>
              </li>
            ))}
          </ul>
        </details>
      )}
      <p className="hint">
        A dashed mark, a bar or a dot, fell somewhere within its time, or is
        disputed. A soft edge is only about there. An open dot is too short to
        draw at this scale. “Claim” beside a date means no Passage the Concept
        cites gives that date.
      </p>
    </div>
  );
}

const EventRow = memo(function EventRow({
  event,
  isChosen,
  isStop,
  onChoose,
}: {
  event: DatedEvent;
  isChosen: boolean;
  isStop: boolean;
  onChoose: (event: DatedEvent | null) => void;
}) {
  const { when } = event;
  return (
    <button
      className="event"
      data-event={event.id}
      aria-expanded={isChosen}
      tabIndex={isStop ? 0 : -1}
      onClick={() => onChoose(isChosen ? null : event)}
    >
      <b>{event.name}</b>
      <span>
        {when.text}
        {when.lasted && ` (${when.lasted})`}
        {event.citation === null && (
          <>
            {" "}
            <strong>(claim)</strong>
          </>
        )}
      </span>
    </button>
  );
});

/** What an Event rests on, and the ways to its Concept. */
function EventMore({
  event,
  concept,
  onRead,
  onShow,
  editing,
  onSaved,
  onRemoved,
  onCloseUp,
}: {
  event: DatedEvent;
  concept: Concept;
  /** Null where the reader may not change it. */
  editing: EventEditing | null;
  onSaved: () => void;
  onRemoved: () => Promise<void>;
  onRead: (conceptId: string) => void;
  onShow: (conceptId: string) => void;
  onCloseUp: (() => void) | null;
}) {
  const [changing, setChanging] = useState<"edit" | "remove" | null>(null);
  const edit = useRef<HTMLButtonElement>(null);
  /** The form was put away, and its button is to have the focus back. */
  const wasEditing = useRef(false);
  useEffect(() => {
    if (!wasEditing.current) return;
    wasEditing.current = false;
    edit.current?.focus();
  }, [changing]);
  const by = event.correctedBy;
  const now = editing && changing;
  if (editing && now === "edit")
    return (
      <div className="event-more">
        <EditEvent
          event={event}
          editing={editing}
          onSaved={() => {
            setChanging(null);
            onSaved();
          }}
          onCancel={() => {
            setChanging(null);
            wasEditing.current = true;
          }}
          onGone={onRemoved}
        />
      </div>
    );
  return (
    <div className="event-more">
      {event.quote && <blockquote>{event.quote}</blockquote>}
      <p>
        {event.citation
          ? `Cited from ${event.citation.title}.`
          : event.quote
            ? "No Passage cited now has these words, so this is its writer’s claim."
            : "No cited Passage gives this date. It is its writer’s claim."}
        {event.agent
          ? ` Dated by ${event.agent.name}, an agent.`
          : event.model && !by && ` Dated by ${event.model}.`}
        {by && (by.name ? ` Corrected by ${by.name}.` : " Corrected by hand.")}
      </p>
      <p>
        In <strong>{concept.name}</strong>
      </p>
      <div hidden={!!now}>
        {/* An unexplored one would be written by opening it, which nobody asked for here. */}
        {concept.status === "Unexplored" ? (
          <button className="button small" onClick={() => onShow(concept.id)}>
            Show on the map
          </button>
        ) : (
          <button className="button small" onClick={() => onRead(concept.id)}>
            Read on the map
          </button>
        )}
        {onCloseUp && (
          <button className="button small" onClick={onCloseUp}>
            Close up
          </button>
        )}
        {editing && (
          <>
            <button
              ref={edit}
              className="button small"
              onClick={() => setChanging("edit")}
            >
              Edit
            </button>
            <button
              className="button danger small"
              onClick={() => setChanging("remove")}
            >
              Remove…
            </button>
          </>
        )}
      </div>
      {editing && now === "remove" && (
        <RemoveEvent
          event={event}
          editing={editing}
          onRemoved={onRemoved}
          onKeep={() => setChanging(null)}
        />
      )}
    </div>
  );
}
