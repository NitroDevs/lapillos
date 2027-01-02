# Design language

How Lapillos looks and behaves, and which pattern to use for what. See it drawn in
[design-specimen.html](design-specimen.html): open the file in a browser. Words for things come from
[CONTEXT.md](../CONTEXT.md).

This guide says how the app should be. Much of it isn't built yet: [issue #144](#specification-for-issue-144) comes
first, then [the rest](#where-the-rest-of-the-app-departs).

- [Principles](#principles)
- [Foundations](#foundations)
- [Patterns](#patterns)
- [Where each action lives](#where-each-action-lives)
- [Specification for issue #144](#specification-for-issue-144)
- [Where the rest of the app departs](#where-the-rest-of-the-app-departs)

## Principles

When two choices both seem fine, the earlier principle wins.

1. **The text comes first.** Nothing that can be done sits at the same weight as what is being read.
2. **A thing's actions stay with the thing.** A Section's are under the Section, a Concept's on its card, a journey's in
   its menu, the app's on its pages.
3. **Looks say what happens.** Blue and underlined goes somewhere. A button does something. Red can't be undone. Ember
   is being written.
4. **One layer at a time.** A dialog never opens another. If it needs a second step, it was a page or a tab.
5. **Say it in words.** Show a count where something is kept. Never leave something to be found only by pointing.
6. **Use what is here.** A new look needs a new job. Otherwise choose from this guide.

### What is fixed

Keep these, whatever else changes: the ground of ash with its grit, paper surfaces, basalt for the main tools; Literata
for reading and titles, Schibsted Grotesk for everything else; corners that are never quite even; the stones, their five
tints and their shapes; a map that stays still unless the reader moves it.

## Foundations

Put these in `:root` in `src/web/src/styles.css`. Use a token, not a value. `styles.css` now holds 90 different hex
colours, 54 corner values, about 30 text sizes, 9 weights and breakpoints at 10 widths.

### Colour

Contrast was worked out by the WCAG 2 formula. Text needs 4.5:1, and the edge of a control 3:1.

| Token           | Value     | Its one job                                                  | On paper   | On quiet | On ash | Replaces                                                                       |
| --------------- | --------- | ------------------------------------------------------------ | ---------- | -------- | ------ | ------------------------------------------------------------------------------ |
| `--ash`         | `#ced2cb` | The ground, behind everything                                |            |          |        |                                                                                |
| `--paper`       | `#f8f9f5` | Surfaces that are read or worked on                          |            |          |        | `#fff` in fields                                                               |
| `--quiet`       | `#e6e9e2` | Secondary buttons, chosen rows, tinted boxes                 |            |          |        | `#e3e6df` `#e1e5dc` `#e9ece4` `#ecefe8` `#dde0d9`; ash as a fill on paper      |
| `--quiet-hover` | `#d9dfd4` | Those, pointed at                                            |            |          |        | `#d1d7cb` `#dce2d8`                                                            |
| `--rule`        | `#d5dad2` | Hairlines between rows. Never a control's only edge          |            |          |        | `#d5d9d1` `#e3e7df` `#b7beb3`                                                  |
| `--ink`         | `#252b29` | Text                                                         | 13.6       | 11.8     | 9.4    |                                                                                |
| `--ink-soft`    | `#4d5652` | Second text, placeholders, marks                             | 7.2        | 6.2      | 5.0    | `#626b66` (3.6 on ash) `#56605b` `#6b746f`                                     |
| `--edge`        | `#6d7671` | The edge of a field or a Loose topic                         | 4.4        | 3.8      | 3.1    | `#a9b2ab` (2.1) `--line` on controls (2.9) `--ash` on controls (1.5) `#7d8781` |
| `--line`        | `#8d9690` | Branches on the map only                                     | 2.9        | 2.5      | 2.0    |                                                                                |
| `--basalt`      | `#2b3230` | Primary buttons, pressed toggles, map tools, tooltips, focus | 12.4       | 10.7     | 8.6    |                                                                                |
| `--link`        | `#2c5590` | A place to go. On the map, a Cross-link or a Bridge          | 7.1        | 6.1      | 4.9    |                                                                                |
| `--link-soft`   | `#e2e9f2` | Cross-links' box, good news                                  | ink 11.8   |          |        | `rgb(232 239 248)`                                                             |
| `--ember`       | `#b8461b` | Text being written. The logo. Nothing else                   | 5.1        | 4.4      | 3.5    |                                                                                |
| `--ember-ink`   | `#8f3412` | "Ready to read" on a stone                                   | 7.4        | 6.4      | 5.1    |                                                                                |
| `--danger`      | `#a1341f` | Can't be undone, and errors                                  | 6.6        | 5.7      | 4.5    | ember on Delete and errors, `#9b2c1f` `#9b3520` `#7a3b14`                      |
| `--danger-soft` | `#f3e3da` | Behind a problem or a confirmation in place                  | danger 5.6 |          |        |                                                                                |
| `--ok`          | `#27583a` | Ready, working                                               | 7.8        | 6.7      | 5.4    | `#2f6b45` (4.1 on ash)                                                         |
| `--found`       | `#e8d9a8` | Words that matched a search                                  |            |          |        |                                                                                |

White on `--danger` is 6.9.

On basalt: `--on-basalt` `#f1f3ee` (11.7), `--on-basalt-soft` `#c9d0ca` (8.3), `--link-on-basalt` `#bcd3f2` (8.6),
`--danger-on-basalt` `#f4c7b8` (8.6), and `--basalt-raised` `#444d4a` for what is pointed at. They replace `#c3cac4`,
`#a9c3e8`, `#b9cde8`, `#8fb3e3` and `#434c49`.

Stone tints, Subject colours, the overview's `--series-*` and the Timeline's `--era-*` stay as they are. They are data, not interface.
`--ink-soft` is at least 4.9:1 on every tint.

Colour never says something alone. Put a word, a number or an icon with it.

### Type

| Token         | Size / line         | Used for                                    | Replaces         |
| ------------- | ------------------- | ------------------------------------------- | ---------------- |
| `--text-s`    | 13 / 1.4            | Credits, marks, notes, captions             | 10 to 13.5       |
| `--text-m`    | 15 / 1.4            | Buttons, tabs, menus, rows, labels          | 14 to 15.5       |
| `--text-l`    | 16 / 1.5            | Body, and every field                       | 16 to 17         |
| `--text-read` | 18 / 1.62 serif     | A Concept's text                            | 18, 18.5         |
| `--title-s`   | 20 / 1.25 serif 500 | A journey in a list, a part of a page       | 19, 20           |
| `--title-m`   | 24 / 1.2 serif 500  | A dialog, a side panel, the card on a phone | 22, 24, 26 to 28 |
| `--title-l`   | 33 / 1.12 serif 600 | The card, a page's title                    | 33, 34           |

A small heading in the interface is 16 sans, weight 600. A heading in a Concept's text stays 22 serif. The start page
keeps its large question. A field is never under 16, or an iPhone zooms in. A count or a citation number may be 12:
nothing is smaller.

Weights: 400, 500 for serif titles, 600 for anything strong. Stones keep 680 and 620, as they are read from far away.
Text that grows with the map's zoom keeps its own sizes.

### Space

`--space-1` to `--space-7`: 4, 8, 12, 16, 24, 32, 48. Inside a control 4 or 8, between controls 8 or 12, between parts
24, between sections of a page 32.

The card's gutter is `--gutter`: 54, 34 when narrow, 22 on a phone. Everything in the card lines up on it, so an icon or
a quiet button's own padding is pulled outside it.

### Corners

| Token           | Value                                       | Used for                                 |
| --------------- | ------------------------------------------- | ---------------------------------------- |
| `--round-mark`  | `8px 9px 7px 8px`                           | Counts, Personal                         |
| `--round-s`     | `11px 13px 10px 12px`                       | Tooltips, small fields, menu items       |
| `--round-m`     | `14px 16px 13px 15px`                       | Fields, menus, notices, tiles            |
| `--round-l`     | `20px 24px 18px 22px`                       | Quotes, the citation note, boxes in text |
| `--round-xl`    | `26px 22px 28px 24px`                       | Dialogs, sheets on a page                |
| `--round-panel` | `30px 36px 28px 34px / 34px 28px 36px 30px` | The card                                 |
| `--round-pill`  | `23px 21px 24px 20px`                       | Buttons, the question box                |

Circles (`50%`) are for icon buttons and dots. The stones' own shapes stay as they are.

### Lift

`--lift-1` `0 10px 18px -13px rgb(37 43 41 / 0.7)`: stones. `--lift-2` `0 16px 34px -14px rgb(37 43 41 / 0.6)`: menus,
tooltips, notes. `--lift-3` `0 30px 60px -34px rgb(37 43 41 / 0.65)`: the card and dialogs. Buttons and rows have none.

### Motion

`--fast` 160ms for hover, menus and tooltips. `--base` 240ms for tabs and the card's height. `--slow` 420ms for stones
and the camera. All use `--settle`, `cubic-bezier(0.2, 0.75, 0.25, 1)`.

Motion shows where something came from or went. The only loops are ember, for writing, and the blue pulse of a Bridge
being found. With `prefers-reduced-motion`, everything jumps: the rule at the end of `styles.css` does this for CSS, and
code that scrolls or moves the camera asks `prefersReducedMotion()`.

### Layers

| Token       | Value | What                                                |
| ----------- | ----- | --------------------------------------------------- |
| `--z-tools` | 5     | Masthead, toolbar, Replay, the Bridge bar           |
| `--z-side`  | 30    | Chat, Build a bridge                                |
| `--z-alert` | 100   | "Your sign-in has run out"                          |
| Top layer   |       | Dialogs (`showModal`), then the tooltip (`popover`) |

Inside the card: the citation note 2, the button at a selection 3, its menu 4. The map's own numbers, 1 to 12, stay
inside the map. The top layer beats every number, so an alert can't show over an open dialog by `z-index` alone.

### Sizes

`--control` is 44: buttons, fields and tabs on a touch screen. `--control-s` is 36: icon buttons, and buttons in rows.
The tray under a Section is 32. With `@media (pointer: coarse)` all of them are 44. Nothing is under 24, with its own
space around it, except a citation's number, which has a larger area to press.

### Widths

| Name       | When                              | What changes                                                                                                                   |
| ---------- | --------------------------------- | ------------------------------------------------------------------------------------------------------------------------------ |
| Small      | under 720 wide, or under 500 high | The card, Chat and Build a bridge fill the screen. In CSS `(max-width: 719px), (max-height: 499px)`, on the map `[data-small]` |
| Medium     | under 900                         | Pages have one column                                                                                                          |
| Narrow map | the map has under 1240            | A narrower card, `[data-narrow]`, set by `Canvas.tsx`                                                                          |

Use these three. The others (560, 600, 1000, 1250, 1280, 1400) go as each part is worked on.

### Focus

One ring: `outline: 3px solid var(--basalt); outline-offset: 2px`, and `--link-on-basalt` on basalt. It replaces the
blue ring, and the 2px ones. Show it with `:focus-visible`. Never remove it without putting it on the parent, as the
start page's field does.

## Patterns

This is the whole set. Each has one class or component. Don't restyle one by its parent.

### Buttons

| Kind                          | Looks                                 | When                                                  |
| ----------------------------- | ------------------------------------- | ----------------------------------------------------- |
| Primary `.button.primary`     | Basalt                                | The one thing this view is for. At most one in a view |
| Secondary `.button`           | Quiet fill; paper on ash or on a tint | Everything else worth a button                        |
| Plain `.button.plain`         | No fill until pointed at              | The least of several, such as in rows                 |
| Danger `.button.plain.danger` | Red words                             | Starts something that can't be undone. It asks first  |
| Destroy `.button.destroy`     | Red fill                              | Only inside the question itself                       |
| Inline `.button.inline`       | Quiet fill, as tall as the words, 36 on touch | An action in the middle of a sentence         |

- Add `.small` in rows and trays.
- **Order:** what it does first, then the way out. They start at the left, under what they answer.
- **Words:** a verb and, where it isn't plain, a thing: "Save", "Make public", "Delete journey". Sentence case. End with
  "…" when something more is asked before it happens.
- **Pressed:** a button that stays on, such as Chat, has `aria-pressed` and turns basalt. Its words don't change.
- **Busy:** the button is off and says so: "Saving…". Leave it where it is.
- **Off:** half strength. If the reason isn't in sight, say it next to the button. A tooltip on a disabled button can't
  be reached.
- **Keyboard:** a real `<button>`. Enter and Space press it.

### Icon buttons

A round button with only an icon, `.icon-button`: 16px, a 1.5 stroke, `currentColor`.

Use one only for: close, more (three dots), full height, back, send, swap, remove from a list. Anything else has words.
It always has an `aria-label` and a tooltip with the same words. Use `CloseButton` for every close.

### Links and actions

- A **link** goes somewhere: a Concept, a journey, a page, a site. Blue and underlined. An `<a href>` when it has an
  address, so that it opens in a new tab. A `<button class="link">` only for going to a Concept on this map. One drawn as
  a button, among buttons, looks as they do, visited or not: the Library's Overview.
- An **action** changes or opens something. It is a button. It is never blue or underlined, even in a sentence.
- "Go to Obsidian" is a link. "Explore this as its own topic" is an action. When one becomes the other, its look changes
  too.
- Give `.link` one rule in `styles.css`. Today it has none of its own, so it is plain text wherever a parent forgot it,
  such as "Clear chat…" and "Name one".

### Menus

For actions on one thing when there are more than its surface should show.

- **Not for** choosing a value (a `select`, or segments), or for the most used action.
- **Made of** a button and a list that opens under it, in groups divided by a line. A group may have a small heading. An
  action that can't be undone is last, in red, after a line.
- **A note** of one short line under an item, only where the words can't say enough. It replaces the tooltip, and shows
  on a phone. At most two items in a menu have one.
- **One component** for all: `Menu.tsx`, from the `topic-panel` branch.
- **Keyboard:** the button has `aria-expanded` and `aria-controls`. It isn't `role="menu"`: the items are plain buttons
  and links. Down and Up go between them, Home and End to the ends. Escape closes it and goes back to its button. So
  does choosing, unless the choice moves the focus. Pressing or tabbing outside closes it. Keep these keys from the map.
- **Items that can't be used** are left out, unless they will be soon, as while text is being written. Those are off.
- **Room:** at most the height of what holds it, then it scrolls.

### Tabs

For parts of one thing, where the reader needs one at a time.

- **Not for** steps in an order, filters, or going to another page.
- **Made of** two to four short nouns or verbs, with a count when there is something to count. No count for none.
- **Keyboard:** `role="tablist"`, `tab`, `tabpanel`. One tab stop. Left and Right move and choose, Home and End go to
  the ends. Keep these from the map.
- **Keep** each tab's place and anything typed in it while the thing is open.

### Segments

Two or three ways to see one list: Cards or List, This Concept or Whole journey. A group of buttons with `aria-pressed`,
in one quiet box, the chosen one on paper. `.segments`, from the library's `.layouts`. Never basalt pills: they look
like primary buttons.

### Trays

A row of small buttons under what they act on: `.section-tray`.

- At rest they are an icon and words in `--ink-soft`, with no fill. When the pointer or the focus is in that Section,
  they gain a quiet fill, in `--fast`. On a touch screen the fill is always there.
- Always words. An icon alone can't say whose sight an eye means.
- At most three. A fourth goes in a menu.

The map's **toolbar** is the other tray: basalt, for the map itself, and only for what moves or draws it. It
runs along the bottom of the window at every size, 50px high, and the card stops above it. On a phone it keeps Back and
Map, and `MapOptions.tsx` has the rest behind one button at its end. The Timeline has one of its own in the same place,
and both start with the Map | Timeline switch on a journey with dates. On a phone, Timeline is one of the options, and
the Timeline's toolbar starts with the way back.

### Tooltips

One for the app: `Tooltips.tsx`. Never `title`.

- **For** the name of an icon button, a mark's meaning, or a key. At most one sentence.
- **Never for** something needed to decide. A touch screen shows none, so it goes in the text or a menu's note.
- **Write** `data-tip="Show the whole map" data-key="F"`. The words say what it does, and the key follows in a box. A
  key alone isn't a tooltip.
- **Behaves:** after 450ms on hover, at once on keyboard focus, not on touch. It stays while the pointer is on it.
  Escape, a press or scrolling puts it away. That Escape also does its usual job.
- **Screen readers:** `aria-describedby` while it shows, unless it says the same as the name.
- **Looks:** basalt, 15px, up to 300px wide, below the thing or above it if there is no room.
- **None on the stones themselves.** They are large and close together, so one would follow the pointer across the map.
  Their marks may have one.

### Page, tab, side panel, dialog or popover

Take the first that fits.

1. Does the reader come back to it, manage a list in it, or scroll through it? **A page**, with an address.
2. Is it about the open Concept? **A tab of the card.** Its steps replace each other inside the tab.
3. Is it used along with the map, back and forth? **A side panel**: Chat, Build a bridge. One at a time.
4. Is it one question or one short form that has to be answered before going on? **A dialog.**
5. Does it belong to one control, and go when attention does? **A popover**: a menu, a tooltip, a citation's note.

**Dialog.** `.dialog`, 480 wide, or 620 for a list. A serif title that asks or names. A close button unless the ways out
are buttons. At most five fields. `showModal`, so the focus stays in and Escape closes it, except while something that
can't be stopped is going on. The focus goes back to what opened it. It never opens a dialog. If it scrolls at 720 high,
it should be a page.

**Side panel.** 400 wide at the right, the whole screen when small. The same header for each: title, one line, close.

### Asking before something goes

| What goes                                       | How                                                      |
| ----------------------------------------------- | -------------------------------------------------------- |
| It can be undone                                | Do it. Say so, with the way back: "Archived. Bring back" |
| One row, or one Asset                           | Ask in place, under it, on `--danger-soft`               |
| A Concept, a journey, or something for everyone | A dialog                                                 |

The question names the thing: "Delete “Pumice” for good?" Then what goes with it, and "This can’t be undone." The red
button repeats the verb. The other says "Keep it", or "Keep" for a Person, never "Cancel" or "No". The focus starts on
"Keep it". "Cancel" is for leaving a form.

Danger is for what is lost or shared for good. Sharing with everyone can't be narrowed, so it is red. Signing out isn't.

### Forms

- The label is above the field, 15 and 600. Help goes between them in small text. A placeholder is an example, never the
  label.
- `.field`: 44 high, a 1.5px `--edge` border, `--round-m`, 16px text.
- A problem goes under its field in words, with `aria-invalid` and `aria-describedby`. One about the whole form is a
  notice above the buttons. Never clear what was typed.
- A tick saves at once, if undoing it is as easy. Everything else has a Save.
- Say "(optional)" on what may be left empty. Don't mark what must be filled.
- Check a file before sending it, and say what is allowed next to the button that chooses it.

### Rows

A list of things to manage: People, invites, sessions, passkeys, providers, Assets' links.

- On a sheet of paper, divided by `--rule`. No filled box round each row.
- The name in 600, then one line of facts in small text, divided by " · ". Never more than two lines.
- At the right, the one thing most often done, then three dots for the rest. Rows with one or two actions show them.
- What a row asks or answers opens inside it, under the line.
- When narrow, the actions go under the words.

A **card in the library** and a **tile** of an Asset are for looking, not managing. The whole of it opens it.

### Marks and counts

- A **mark** is an icon and a word or number, 13px, `--ink-soft`: Yours, Agent, Assets. `.mark`. Blue only for
  Cross-links and journeys joined here, as they are places to go.
- A mark that changes who can read something, such as Personal, has a quiet fill.
- A **count** is a number in a small quiet box, `.count`, after a word it counts. Leave out 0.
- Marks on a stone go in this order, and stop when the row is full: Ready to read, Yours or Agent, the dots of
  unexplored topics (5 at most), Cross-links, Assets, journeys.
- Each has words for a screen reader: "2 Assets".

### What is happening

| State         | How                                                                                        |
| ------------- | ------------------------------------------------------------------------------------------ |
| Being written | Ember dots and words: "Reading Wikipedia…"                                                 |
| Loading       | "Loading Assets…", in small text where they will be. After 300ms, so that it doesn't flash |
| Saving        | On the button: "Saving…"                                                                   |
| Done          | Show the result. If there is nothing to see, a notice: "Saved."                            |
| Nothing yet   | One line saying what goes here, then the button that adds the first                        |
| Went wrong    | A notice where it was asked: what happened, what is safe, what to do                       |

Always "Loading…", "Saving…", "Deleting…". Not "Looking…" or "Adding it up…". Use `role="status"` for news and
`role="alert"` for problems, on something already in the page.

### Notices

`.notice`: a box in the flow of what it is about, `--round-m`. Quiet for a fact, `--link-soft` for good news (`.good`),
`--danger-soft` for a problem (`.problem`), whose first words are strong and red. At most one button. No messages that
pop up and go: they are missed.

One exception floats over everything: "Your sign-in has run out."

### Words

- Capitals for the words of CONTEXT.md: Concept, Section, Asset, Cross-link.
- **Concept** for one that is explored. **Topic** for one that isn't yet: a Related Topic or a Loose topic. Avoid the
  word where "here" will do: "Start a journey from here…".
- **Personal** and **public** for who can read something, everywhere: "Make personal", "Make public".
- Say what happens, not how. No "successfully", "please" or "oops".

## Where each action lives

| For                     | Where                               | What                                                                                       |
| ----------------------- | ----------------------------------- | ------------------------------------------------------------------------------------------ |
| A word or a sentence    | At the selection, or the number     | Explore it, Save place; the citation's note                                                |
| A Section               | The tray under it                   | Explore this as its own topic, Make personal                                               |
| A Concept, to read on   | The foot of the card, on Read       | Ask a question, Tell me more, More topics, Chat                                            |
| A Concept, for the rest | The three dots in the card's header | Start a journey from here…, Another way to…, Write afresh, Merge…, Delete…                 |
| An Asset                | Its own view, in the Assets tab     | Link, Make public, Delete…                                                                 |
| The map                 | The toolbar                         | Back, Whole map, Replay, Chat, Build a bridge, Cross-links, Age, Compact                   |
| A journey               | **Journey**, beside Menu            | Overview, Assets, Share…, goal, lock, exports, Costs, Archive, Delete…                     |
| A row on a page         | The row                             | See [Rows](#rows)                                                                          |
| The whole app           | **Menu**, which leads to its pages  | New journey, You, Overview, Costs, People, AI models, Database backup, shortcuts, Sign out |

An action is in one place. A second way in is fine when it is a link to that place.

## Specification for issue #144

Three parts, each its own pull request: [the card](#1-the-card), [the pages](#2-the-apps-pages), and the tokens and
tooltips they both need, [first](#0-first).

"The card" is what the issue calls the topic panel. The `topic-panel` branch is a good start. What to do with it is in
[the last table](#the-topic-panel-branch).

### 0. First

1. Add the tokens to `:root`. Change `:focus-visible` to the one ring.
2. Add `.button`, `.icon-button`, `.link`, `.segments`, `.count`, `.mark`, `.field`, `.rows`, `.notice` and `.dialog` as
   in the specimen. Leave the old rules for parts not yet moved.
3. Bring over `Tooltips.tsx` and `Menu.tsx`. Add `data-key`. Add Up, Down, Home and End to the menu, and close it when
   the focus leaves.
4. Change every `title=` on an element to `data-tip`, or to text where it is needed to decide. `title` is also a prop of
   `GatePage` and the overviews' figures: leave those.
5. Take the tooltip off unexplored stones (`StoneNode.tsx:223`). Add "Ctrl + click: explore it for later" to
   `Shortcuts.tsx`, which doesn't list it today.
6. **Fix now:** on a phone, a hidden stone's bin still shows beside the toolbar and can be tapped, over the open card.
   Add `.stone ~ .drop-topic` to the `[data-small][data-reading]` rule (`styles.css:2991`).

### 1. The card

#### Size

|                            | Now                  | Then                                                                |
| -------------------------- | -------------------- | ------------------------------------------------------------------- |
| Usual height               | the room, 380 to 800 | the least of the room, 84% of the window, and 1000; never under 380 |
| Space above and below      | 70, 74               | 62, 70                                                              |
| At 1280 × 720              | 576                  | 588                                                                 |
| At 1440 × 1100             | 800                  | 924                                                                 |
| Full height at 1440 × 1100 | none                 | 1030                                                                |
| Width                      | 460 to 700           | the same, so lines stay easy to read                                |

`h = max(380, min(room, round(innerHeight * 0.84), 1000))`, in `cardSize` (`Canvas.tsx:126`).

**Full height** leaves 14 above, and 6 between the card and the toolbar. If the card would then cover the
masthead, which is when `(mapWidth() - w) / 2 < 320`, keep 62 above. The keys hide, as the card would be under them, until
the reader zooms or moves the map away from it. The toolbar stays. At first both hid, and came back only below 75% zoom,
so zooming in again seemed to lose them. The browser remembers the choice (`lapillos.tallCard`). The height changes in
`--base`, and the camera keeps the card in the middle. There is no such button on a small screen, where the card is full height already.

Most of the gain at 720 comes from the tabs and the menu: today 346 of 576px are left for text.

#### Header

From the left: the title; "Also called" under it; then, in one group, full height, more, close. All are 36px icon
buttons, 44 on touch.

The Status shows only while Loading or when writing failed, as on a phone today. For Reading it is `.unseen`, still
`role="status"`, for screen readers and tests. Failed says "Not written", not "Unexplored".

On a phone the title is `--title-m`.

#### Tabs

Read, Sources, Assets. Shown once the Concept is Reading. A Concept being written has none. A new Concept opens on Read.

- **Sources** counts articles and pages added, not Passages.
- **Assets** counts those linked to this Concept. After a Diagram is saved from the text or the Chat, the count changes
  and the tab is chosen, as "Open it" does now.
- Hide Sources if there are none and the journey uses none. On a public link, hide Assets if there are none. To know,
  load the list once as the page opens: today it loads only when asked for.
- Remove the fade at the top of the text. It dissolves words under the tabs' line. Keep the one at the bottom.
- Escape goes back to Read, then to the map. Left and Right on a tab change tabs. In the text they move on the map, as
  now.

#### Read

In this order:

1. Picture, sound and film. Take off the list's indent, which sets a sound in from the text.
2. Sections, each with its tray.
3. Notices: writing failed, or the daily cap.
4. Related topics, on a phone.
5. "Also connected to": Cross-links.
6. Journeys joined here: "Started from …" and "Journeys started here". Links only, with no buttons among them.
7. A hairline, then who wrote it and from what, in one paragraph of small text, and "2 earlier versions", a plain small
   button that opens the list below it.

Gone from here: Show Assets, Start a journey…, Another way to…, Write afresh, Delete, and the list of Sources.

A citation's "Read the whole passage" opens Sources at that Passage. There, "Show in the text" goes back.

#### A Section's tray

| Button                        | When                                  | Then                                                                                            |
| ----------------------------- | ------------------------------------- | ----------------------------------------------------------------------------------------------- |
| Explore this as its own topic | As today: any Section after the first | "Finding its name…", then the Concept opens. After that it is a link, "Go to Obsidian", in blue |
| Make personal                 | The Owner, once it is written         | The Personal mark shows above the Section, and the button says "Make public"                    |

The tooltip of Make personal: "Leaves this Section out of public links, repository exports and agents." Its problem
shows as a notice under the tray. Say "Make personal" and "Make public" in the citation's note too.

If neither applies, there is no tray.

#### The Concept's menu

"More for this Concept", three dots.

1. Start a journey from here…
2. Another way to… _Finds a way to another Concept that the map doesn’t show._
3. Write afresh _The text it has now is kept, to bring back._ Goes to Read. Off while anything is being written.
4. A line, then what can't be undone, in red: Merge with another Concept…, and Delete…, which the starting Concept
   doesn't have.

Each keeps today's rule for who sees it. If nothing is left, as on a public link, there is no menu. It opens inside the
card, 270 wide, and is never taller than the card.

#### The foot

The question box, Tell me more, More topics and Chat show on Read only. On the other tabs the space goes to the tab.
Chat stays open when the tab changes.

On a phone the three buttons fit on one line: `flex: 1 1 auto`, 8px of padding. Today "Tell me more" breaks in two.

#### Assets

Nothing here opens a dialog. The tab shows one of three things.

**The list.**

- Segments: "This Concept (2)" and "Whole journey (5)". Then two small secondary buttons, "Add an image or PDF" and "Add a
  place".
- Tiles, at least 140 wide: the picture, or a tile that says PDF or Diagram, or Place under a pin; the title; then "Image ·
  Personal".
- None here, some elsewhere: "Nothing is linked here yet. This journey keeps 5." with a button, "Show the whole
  journey".
- None at all: "No Assets here yet. Keep an image, a PDF, a place, or a Diagram from the text or the Chat." and the add buttons.

**One Asset.**

- "All Assets", a plain button with a back arrow. Then the title as a heading.
- The picture, Diagram, "Open the PDF" or "Open in Google Maps", then who saved it and whether it is Personal.
- Linked Concepts, as rows: the name, a link to it, then Unlink. Below, the choice of another, and Link.
- At the foot: Make public or Make personal, secondary. Delete…, in red, asks in place and names every Concept that uses
  it.
- After saving from elsewhere, a notice above it: "Saved as an Asset."

**Adding.** The button opens the file picker at once. Choosing a file shows it with a Title, filled with the file's
name, as every quote from a PDF shows it, and one line: "It starts personal. A PDF isn’t sent to the AI." Then Save, and
Cancel. Closing the picker changes nothing. This is one step fewer than now.

**Adding a place** takes two steps, as what a link says has to be read first. One field for a place, coordinates or a link,
then Continue. Then what was read, to change, with "Try it in Google Maps", a Title, Save and Cancel. A Map Asset is a
"place" to the reader, as "the map" is the one of Concepts.

The focus goes to the heading when one becomes another, and back to the tile on the way back. An Asset being saved
doesn't stop the reader going to Read.

**Finding them.** Three ways, and no more: the count on the tab; a mark on the stone, an icon and a number in
`--ink-soft`, not blue; and "Assets (5)" in the Journey menu, which opens the current Concept's card on Whole journey.

#### Code

- `actions.ts`: from the branch, `assets`, `panel`, `showPanel`, `tall`, `toggleTall`, `allConcepts`. Add to `CardPanel`
  whether the whole journey is shown.
- `JourneyAssets.tsx` loses its `<dialog>` and `onClose`.
- `styles.css`: `.own-topic`, `.section-visibility` and `.show-assets` go. `.links` and `.journey-links` stay.
- Tests: the branch's `e2e/card.ts` and its changed specs. Add: a count after saving from a Chat; the tray by keyboard;
  the hidden bin on a phone; adding with the picker closed.
- `docs/using-the-app.md`: the branch's text, changed to match. Take new screenshots.

### 2. The app's pages

#### Addresses

| Address     | Page            | Who                                  | Now                  |
| ----------- | --------------- | ------------------------------------ | -------------------- |
| `/you`      | You             | Everyone                             | `SignIn.tsx` `You`   |
| `/overview` | Overview        | Everyone                             | `PersonOverview.tsx` |
| `/costs`    | Costs           | Everyone; the whole app's for admins | `Costs.tsx`          |
| `/people`   | People          | Admins, with sign-in on              | `People.tsx`         |
| `/models`   | AI models       | Admins                               | `Models.tsx`         |
| `/backup`   | Database backup | Admins                               | `DatabaseBackup.tsx` |

`/p` is the Public list, open to anyone, with none of the frame below: `PublicList.tsx`.

The server already answers any address without a file extension with the web app (`WebApp.cs`). Don't use `/assets`,
`/setup`, `/invite`, `/sign-in` or `/p`, which are taken.

#### The frame

One component, `AppPage`, over the ash ground without grit, as the library is:

- The masthead, with Menu only.
- At the left from 900 up, 200 wide: a `nav` named "Pages" with two headings. **Yours**: You, Overview, Costs. **This
  Lapillos**: People, AI models, Database backup. Leave out what this Person can't open, and the heading if nothing is
  left. The open one has `aria-current="page"`.
- Under 900 there is no list at the side. The Menu has the same pages. The library does the same with its Subjects.
- The page: its title, an `h1`, with its one primary button at the right; one line of what it is for; then sheets of
  paper with rows, at most 720 wide. Overview's pictures may take 960.
- If the reader came from a journey, "Back to Roman concrete" above the title. It goes back in the browser's history.

The menu's items are links, so they open in a new tab too. The page sets `document.title`, as "People · Lapillos",
scrolls to the top, and puts the focus on its `h1`.

A reader at an admin's address sees the frame and "Only an admin can open this." The server refuses as it does today.
`/people` with no sign-in says "This Lapillos has no sign-in, so there is nobody to invite."

#### In the code

- `address.ts`: `pageIn(location)` gives the page or null. `App.tsx`'s `followAddress` asks it before `libraryIn`, and
  shows `AppPage`. Going to a page closes the journey, and Back opens it again where the reader left it. Text being
  written goes on: it finishes on the server ([ADR 0007](adr/0007-writing-finishes-on-the-server.md)).
- Each component loses `<dialog>`, `showModal`, `onClose` and its header. `Masthead.tsx` loses its four portals.
- The Library's Overview button becomes a link to `/overview`.
- An open journey's tab and Chat aren't kept when leaving for a page. That is fine for now.

#### Each page

- **You**: the name, then Diagrams, Where you're signed in, Passkeys, Agent tokens, one sheet each.
- **People**: Everyone, Invites, Removed. "Invite someone…" is the primary button and opens the form as a sheet above
  them. The link it makes shows in that sheet, once, until Done. A Person's row shows the role and three dots: Change
  name or address, Sign-in link, Sign out everywhere, Remove passkeys, Revoke agent tokens, Remove…. What each asks
  opens in the row.
- **Costs**: what you asked for, and the app's. A journey's own costs move to a dialog in the Journey menu: only its
  Owner sees them, and they are read beside the map.
- **AI models**: a row for each provider, the one that writes marked "Writing now".
- **Database backup**: two sheets, Download and Put a backup back. Leaving stops a download, as closing does now.

#### What stays a dialog

| Dialog                                     | Why                                                                                                                  |
| ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------- |
| Delete a Concept, delete a journey         | One question, about the map behind it                                                                                |
| Share, Set goal, Start a journey from here | A short form about the open journey                                                                                  |
| Costs of this journey                      | A look, then back to the map                                                                                         |
| Out of credit, with the providers          | It interrupts, and the reader goes on where they were. It shares its list with `/models`                             |
| Putting the backup back                    | The app can't be used until it ends. It opens when that is confirmed and has no close. It keeps today's hold on Back |
| Add a passkey, after signing in            | One question                                                                                                         |
| Keyboard shortcuts                         | A look, then back                                                                                                    |
| A Diagram or an overview's picture enlarged | It needs the whole screen                                                                                           |

Journey overview is a page at the journey's own address, in the same frame (`PageFrame`), but not in the list of pages, as
it isn't about managing the app.

#### The two menus

On the map, **Journey** and **Menu** are at the top right. Everywhere else there is only Menu. On a phone both fit
beside the mark. The specimen shows both lists.

- **Journey**: Journey overview, Assets (5), Share…, Set goal…, Lock for editing, Costs of this journey; a line; Export
  journey, Export for a repository, Archive; a line; Delete journey…. The notes about missing files stay under the
  exports.
- **Menu**: New journey; Yours; This Lapillos; a line; Keyboard shortcuts on the map, what's new, Sign out.

Today it is one list of 15 in which Delete journey is between Keyboard shortcuts and Overview, and "Journey overview"
and "Overview" are different things.

### The `topic-panel` branch

| Part                                         | Verdict | Why                                                                                                                 |
| -------------------------------------------- | ------- | ------------------------------------------------------------------------------------------------------------------- |
| Read, Sources, Assets tabs                   | Keep    | Clears the foot of the text, and the count shows there are Assets                                                   |
| Three dots for the Concept                   | Keep    | Shorten the notes. Change two labels. Divide Delete off                                                             |
| One tooltip                                  | Keep    | Add the key in its own box. Take it off the stones                                                                  |
| Assets without a dialog                      | Keep    | Change the basalt pills to segments. Open the picker first                                                          |
| Remembered full height                       | Keep    |                                                                                                                     |
| Usual height, up to 1000                     | Change  | On a tall window it is nearly full already: 968 of 1100, so the button does little. Use 84%                         |
| Full height covering the top                 | Change  | On a narrower window the card meets the masthead                                                                    |
| Filled buttons under each Section            | Change  | A long text gets two filled pills per Section. Fill them only when the Section is pointed at                        |
| An eye alone for public or personal          | Drop    | On its own under the first Section it looks like a stray. Its meaning is only in a tooltip, which touch never shows |
| "Reading" beside three icons                 | Drop    | It says nothing the text doesn't, and crowds the title                                                              |
| Question box on every tab                    | Drop    | It takes about 130px from Assets, and what it does shows on Read                                                    |
| "Sources" as a heading under the tab Sources | Drop    | Said twice                                                                                                          |
| Blue mark for Assets on a stone              | Change  | On the map, blue is a link                                                                                          |
| Sources counting only articles               | Change  | The tab holds pages added too                                                                                       |

### What is a judgement

The measurements and the faults above are from the code or the screen. These choices aren't settled by them, and are
easy to change:

- 84% as the card's usual height.
- Two menus, Journey and Menu, in place of one.
- A Section's tray without a fill until it is pointed at.
- The Assets mark on stones, and tooltips on marks but not on stones.
- Hiding Assets on a public link that has none.
- One basalt focus ring in place of the blue one.

## Where the rest of the app departs

Most worth doing first. Seen in the code of December 2026, and on screen at 1280 × 720, 1440 × 1100 and 375 × 760.

1. **Done.** The main buttons of Set goal, Start a journey and Share no longer look like Cancel.
2. **Done.** Ember is only for what is being written. Delete and errors are `--danger`.
3. **Done.** Every field has an `--edge` border.
4. **Done.** Actions are buttons, `.button.inline` within a sentence. A `.link` goes to a Concept, a journey or a page.
5. **Five families of button.** `.asks`, `.models`, `.gate-card`, `.bridge-actions` and `.library` each draw their own,
   at 38, 40, 44, 46 and 52px. Move them to `.button`.
6. **Three places for the buttons of a form.** Left in confirmations, right in Database backup and sign-in, and in
   People the way out comes first (`People.tsx`, `DatabaseBackup.tsx`, `DatabaseHeld.tsx`).
7. **Done.** Journey overview is a page, `/journeys/{id}/overview`, rather than a long dialog.
8. **Chat and Build a bridge** share a frame but not a component. Three close buttons are drawn by hand (`Chat.tsx`,
   `Bridges.tsx`, `Sources.tsx`). Make one `SidePanel`, and use `CloseButton`. Chat's "Save as Asset" stays after
   saving, beside "Saved to…".
9. **The start page's Sources** take a third of it, centred, so the ticks don't line up at 1280 (`App.tsx`,
   `.use-sources`). Line them up at the left as rows.
10. **Concept or topic.** "No Assets linked to this Concept yet" was beside "Start a journey from this topic…".
    Lower-case "concepts" in the library, "Concept" in Shortcuts.
11. **The sign-in alert and dialogs.** `.signed-out` has `z-index: 100`, but an open dialog is in the top layer, so it
    is behind it. By reading the code, not seen (`App.tsx:136`).
12. **Row actions that appear on hover.** Overview and Delete on a library card (`JourneyShelf.tsx`). They do show on
    focus and on touch. One set of three dots would do for both.
13. **The other widths, sizes and corners.** Change each to a token as its part is worked on, not all at once.
