// What the Library shows, and the address that says so, so that Back, reload and bookmarks keep it.

import type {
  JourneyAge,
  JourneySort,
  LibraryFilter,
  Subject,
  Whose,
} from "./ai";

export const SUBJECTS: Record<Subject, string> = {
  EarthAndSpace: "Earth and space",
  LivingThings: "Living things",
  PhysicsAndChemistry: "Physics and chemistry",
  MathsAndComputing: "Maths and computing",
  Technology: "Technology",
  MindAndBody: "Mind and body",
  History: "History",
  Society: "Society",
  Arts: "Arts",
  IdeasAndBeliefs: "Ideas and beliefs",
  EverydayLife: "Everyday life",
};

export const AGES: Record<JourneyAge, string> = {
  PastWeek: "Past week",
  PastMonth: "Past month",
  PastYear: "Past year",
  Older: "Over a year ago",
};

export const SORTS: Record<JourneySort, string> = {
  Latest: "Latest first",
  Oldest: "Longest untouched first",
  Largest: "Largest first",
  Name: "By name",
};

export interface LibraryView extends LibraryFilter {
  search: string;
  sort: JourneySort;
  whose: Whose;
  /** The reader's archived journeys, in place of the rest. Their own only. */
  archived: boolean;
}

export const WHOLE_LIBRARY: LibraryView = {
  search: "",
  subject: null,
  age: null,
  sort: "Latest",
  whose: "mine",
  archived: false,
};

/** How the Library shows journeys. It is this browser's choice, and no part of the address. */
export type LibraryLayout = "cards" | "list";

const LAYOUT_KEY = "lapillos.library-layout";

export function keptLayout(): LibraryLayout {
  try {
    return localStorage.getItem(LAYOUT_KEY) === "list" ? "list" : "cards";
  } catch {
    return "cards";
  }
}

export function keepLayout(layout: LibraryLayout) {
  try {
    localStorage.setItem(LAYOUT_KEY, layout);
  } catch {
    // Storage can be disabled. The choice then lasts as long as the page.
  }
}

const oneOf = <K extends string>(
  known: Record<K, string>,
  value: string | null,
) => (value !== null && Object.hasOwn(known, value) ? (value as K) : null);

/** What the address asks the Library to show, or null when it is not the Library's address. */
export function libraryIn(where: {
  pathname: string;
  search: string;
}): LibraryView | null {
  if (!/^\/journeys\/?$/.test(where.pathname)) return null;
  const asked = new URLSearchParams(where.search);
  const whose = asked.get("whose") === "shared" ? "shared" : "mine";
  return {
    search: asked.get("q") ?? "",
    subject: oneOf(SUBJECTS, asked.get("subject")),
    age: oneOf(AGES, asked.get("age")),
    sort: oneOf(SORTS, asked.get("sort")) ?? "Latest",
    whose,
    // Only the reader's own journeys are archived.
    archived: whose === "mine" && asked.get("archived") === "true",
  };
}

export function addressOfLibrary({
  search,
  subject,
  age,
  sort,
  whose,
  archived,
}: LibraryView) {
  const asked = new URLSearchParams();
  if (whose === "shared") asked.set("whose", whose);
  else if (archived) asked.set("archived", "true");
  if (search) asked.set("q", search);
  if (subject) asked.set("subject", subject);
  if (age) asked.set("age", age);
  if (sort !== "Latest") asked.set("sort", sort);
  return `/journeys${asked.size > 0 ? `?${asked}` : ""}`;
}

/** The stretch of time a date falls in: finer for recent dates, whole years for old ones. */
export function periodOf(date: Date, now: Date): string {
  const midnight = (d: Date) =>
    new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const days = Math.round((midnight(now) - midnight(date)) / 86_400_000);
  if (days <= 0) return "Today";
  if (days === 1) return "Yesterday";
  if (days < 7) return "Past week";
  const months =
    (now.getFullYear() - date.getFullYear()) * 12 +
    now.getMonth() -
    date.getMonth();
  if (months === 0) return "Earlier this month";
  if (months < 12)
    return date.toLocaleDateString("en", { month: "long", year: "numeric" });
  return String(date.getFullYear());
}

/** Splits journeys, already sorted by date, into the stretches of time they fall in. */
export function byPeriod<T extends { updatedAt: string }>(
  journeys: T[],
  now: Date,
): { period: string; journeys: T[] }[] {
  const groups: { period: string; journeys: T[] }[] = [];
  for (const journey of journeys) {
    const period = periodOf(new Date(journey.updatedAt), now);
    if (groups.at(-1)?.period === period) groups.at(-1)!.journeys.push(journey);
    else groups.push({ period, journeys: [journey] });
  }
  return groups;
}

const relative = new Intl.RelativeTimeFormat("en", { numeric: "auto" });

export function ago(date: string) {
  const minutes = (Date.now() - Date.parse(date)) / 60_000;
  if (minutes < 1) return "just now";
  if (minutes < 60) return relative.format(-Math.floor(minutes), "minute");
  if (minutes < 60 * 24)
    return relative.format(-Math.floor(minutes / 60), "hour");
  if (minutes < 60 * 24 * 30)
    return relative.format(-Math.floor(minutes / 60 / 24), "day");
  return new Date(date).toLocaleDateString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
  });
}

/** Titles of files, the first few by name, such as "2 files: Lava flow, Field notes". */
export function filesNamed(titles: string[], most = 3): string {
  const more = titles.length - most;
  return `${titles.length === 1 ? "1 file" : `${titles.length} files`}: ${titles.slice(0, most).join(", ")}${more > 0 ? ` and ${more} more` : ""}`;
}

export const conceptCount = (n: number) =>
  `${n} ${n === 1 ? "concept" : "concepts"}`;
