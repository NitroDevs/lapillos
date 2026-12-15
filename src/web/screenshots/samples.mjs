// The sample journeys in the README's screenshots. The AI writes them, so their text and Related Topics differ each
// time they are built; these say only where to start and how far to go.
//
// Steps, each from the Concept the reader is on:
//   { later: n }        explore its next n Related Topics in the background, without opening them
//   { follow: true }    explore its next Related Topic and open it
//   { back: true }      go back to the Concept it came from
//   { ask: 'question' } ask a question about it
//   { highlight: [...] } highlight the first of these words found in its text, and explore them for later
//   { chat: 'message' } say this in the reader's Chat about it
//
// daysAgo sets when the journey was last added to, counted back from when the screenshots are taken. goal starts the
// journey with that goal, and archived archives it once built.

/** @type {{ concept: string, wikipedia?: boolean, daysAgo: number, goal?: string, archived?: boolean, steps?: object[] }[]} */
export const samples = [
  {
    concept: "Coffee",
    wikipedia: true,
    daysAgo: 0,
    steps: [
      { later: 3 },
      { follow: true },
      { later: 2 },
      { back: true },
      { ask: "Why was coffee banned in some places?" },
      { highlight: ["Yemen", "Ethiopia", "espresso", "roasted"] },
      { chat: "Does a darker roast have more caffeine?" },
    ],
  },
  {
    concept: "Magna Carta",
    wikipedia: true,
    daysAgo: 0.02,
    steps: [{ later: 2 }],
  },
  { concept: "Coral reefs", daysAgo: 0.1, steps: [{ later: 2 }] },
  {
    concept: "Black holes",
    daysAgo: 2,
    steps: [{ later: 1 }, { follow: true }, { back: true }],
  },
  { concept: "Kintsugi", wikipedia: true, daysAgo: 3 },
  {
    concept: "Plate tectonics",
    wikipedia: true,
    daysAgo: 5,
    goal: "Understand why earthquakes happen where they do",
    steps: [{ later: 3 }],
  },
  { concept: "Bloom filters", daysAgo: 12 },
  { concept: "Stoicism", daysAgo: 20, steps: [{ later: 2 }] },
  { concept: "Circadian rhythms", daysAgo: 34, steps: [{ later: 1 }] },
  {
    concept: "Jacquard loom",
    wikipedia: true,
    daysAgo: 60,
    steps: [{ later: 2 }],
  },
  { concept: "Sourdough", daysAgo: 95, archived: true },
  {
    concept: "Bronze Age collapse",
    wikipedia: true,
    daysAgo: 200,
    steps: [{ later: 2 }],
  },
  { concept: "Octopus cognition", daysAgo: 400, steps: [{ later: 1 }] },
];
