// When a Dated Event happened or an Era ran, from the text it is kept as: a small part of EDTF (ADR 0037). The server
// checks the text as it is saved, in EventDate.cs. Here it becomes a place in time to draw, and words to read.

/** A date in time, in years: noon on 2 July 1841 is about 1841.5, and 1 BCE is 0. */
export interface When {
  start: number;
  /** Just after the last of it. */
  end: number;
  /** Its last day is known, and starts at `end` rather than being over by then. */
  endsOnDay: boolean;
  /** An exact day, something that lasted, or something that fell somewhere between start and end. */
  kind: "day" | "stretch" | "within";
  /** Which of its ends are only "about". How far that reaches isn't said, so it is drawn as a soft edge. */
  about: { start: boolean; end: boolean };
  isDisputed: boolean;
  /** Still going on. */
  isOpen: boolean;
  /** In full, as "4 March 1841 to 4 April 1841". */
  text: string;
  /** Only its years, as "1841 to 1845", or in full where a whole Timeline is within a year. */
  years: string;
  /** How long it lasted, as "31 days", as far as its ends say. */
  lasted: string | null;
}

const MONTHS =
  "January February March April May June July August September October November December".split(
    " ",
  );
const DAYS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

/** The last year a country kept the Julian calendar, in which 1700 had a 29 February, as the server allows. */
const LAST_JULIAN_YEAR = 1923;
const isLeap = (year: number) =>
  year % 4 === 0 &&
  (year <= LAST_JULIAN_YEAR || year % 100 !== 0 || year % 400 === 0);

const dayOfYear = (year: number, month: number, day: number) =>
  DAYS.slice(0, month - 1).reduce((sum, days) => sum + days, 0) +
  (month > 2 && isLeap(year) ? 1 : 0) +
  day -
  1;
/** The start of a day. The day after the last of a month or a year is the first of the next. */
export const inYears = (year: number, month = 1, day = 1) =>
  year + dayOfYear(year, month, day) / (isLeap(year) ? 366 : 365);

export const yearNow = (now = new Date()) =>
  inYears(now.getFullYear(), now.getMonth() + 1, now.getDate());

/** A year as people write it: 44 BCE for -43. Early years say which side of the common era they are on. */
export const nameOfYear = (year: number) =>
  year <= 0 ? `${1 - year} BCE` : year < 1000 ? `${year} CE` : String(year);

const ordinal = (n: number) =>
  `${n}${n % 100 >= 11 && n % 100 <= 13 ? "th" : (["th", "st", "nd", "rd"][n % 10] ?? "th")}`;

interface Side {
  start: number;
  end: number;
  isDay: boolean;
  about: boolean;
  disputed: boolean;
  text: string;
  years: string;
}

function sideOf(side: string): Side | null {
  const match =
    /^(-?)(\d{2}XX|\d{3}X|\d{4})(?:-(\d{2}))?(?:-(\d{2}))?([~?]?)$/.exec(side);
  if (!match) return null;
  const [, sign, digits, month, day, mark] = match;
  // As the server has it: a decade has no month, and there is no year -0.
  if ((month && digits.includes("X")) || (sign && digits === "0000"))
    return null;
  let first = Number(digits.replaceAll("X", "0"));
  let last = Number(digits.replaceAll("X", "9"));
  if (sign) [first, last] = [-last, -first];
  const m = Number(month);
  const d = Number(day);
  const days = DAYS[m - 1] + (m === 2 && isLeap(first) ? 1 : 0);
  if ((month && !DAYS[m - 1]) || (day && (d < 1 || d > days))) return null;

  const words = (name: string) =>
    mark === "~" ? `about ${name}` : mark === "?" ? `${name} (disputed)` : name;
  let years: string;
  if (first === last) years = nameOfYear(first);
  else if (digits.endsWith("XX")) {
    const century = Number(digits.slice(0, 2)) + 1;
    years = `${ordinal(century)} century${sign ? " BCE" : ""}`;
  } else if (!sign && first >= 1000 && first % 100 !== 0) years = `${first}s`;
  // "1700s" could be the decade or the century.
  else years = `${nameOfYear(first)} to ${nameOfYear(last)}`;

  const at = { about: mark === "~", disputed: mark === "?" };
  if (day)
    return {
      ...at,
      start: inYears(first, m, d),
      end: inYears(first, m, d + 1),
      isDay: true,
      text: words(`${d} ${MONTHS[m - 1]} ${years}`),
      years: words(years),
    };
  if (month)
    return {
      ...at,
      start: inYears(first, m),
      end: m === 12 ? first + 1 : inYears(first, m + 1),
      isDay: false,
      text: words(`${MONTHS[m - 1]} ${years}`),
      years: words(years),
    };
  return {
    ...at,
    start: first,
    end: last + 1,
    isDay: false,
    text: words(years),
    years: words(years),
  };
}

const howLong = (from: Side, to: Side) => {
  if (from.isDay && to.isDay) {
    const days = Math.round((to.start - from.start) * 365.2425);
    if (days < 1) return null;
    if (days < 60) return days === 1 ? "1 day" : `${days} days`;
    if (days < 730) return `${Math.round(days / 30.44)} months`;
    return `${Math.round((to.start - from.start) * 10) / 10} years`;
  }
  const years = Math.floor(to.start) - Math.floor(from.start);
  return years > 1 ? `about ${years} years` : null;
};

/** Where a date is in time, or null when it can't be read: then a newer server allows more than this page knows. */
export function whenOf(date: string, now = yearNow()): When | null {
  const [first, second, ...more] = date.split("/");
  const from = sideOf(first);
  if (!from || more.length) return null;
  if (second === undefined)
    return {
      start: from.start,
      end: from.end,
      endsOnDay: false,
      kind: from.isDay ? "day" : "within",
      about: { start: from.about, end: from.about },
      isDisputed: from.disputed,
      isOpen: false,
      text: from.text,
      years: from.years,
      lasted: null,
    };
  if (second === "..")
    return {
      start: from.start,
      end: Math.max(from.end, now),
      endsOnDay: false,
      kind: "stretch",
      about: { start: from.about, end: false },
      isDisputed: from.disputed,
      isOpen: true,
      text: `${from.text} to now`,
      years: `${from.years} to now`,
      lasted: null,
    };
  const to = sideOf(second);
  // It ends no earlier than it starts, as far as the two say.
  if (!to || to.end <= from.start) return null;
  return {
    start: from.start,
    // Its last day ends it. A last month or year is part of it.
    end: Math.max(to.isDay ? to.start : to.end, from.start),
    endsOnDay: to.isDay,
    kind: "stretch",
    about: { start: from.about, end: to.about },
    isDisputed: from.disputed || to.disputed,
    isOpen: false,
    text: `${from.text} to ${to.text}`,
    years:
      from.years === to.years ? from.years : `${from.years} to ${to.years}`,
    lasted: howLong(from, to),
  };
}
