# The Timeline winds, and stands in for the map

Accepted, 30 December 2026. [The Timeline](../using-the-app.md#the-timeline) describes it as built. What it shows is
[ADR 0037](0037-dates-are-kept-as-written-and-their-evidence-looked-for.md)'s.

A journey's Dated Events need a view of their own, for as few as one and as many as 500, over days or thousands of years.

## Decided

- **A ribbon in long rows joined by round bends**, each row running the other way from the one above. Distance along it is
  in proportion to time. However far time is stretched, the view scrolls only downward.
- **Stretching time is not zooming.** Text and ribbon keep their size, and more Events gain labels.
- **It stands in for the map, which stays loaded underneath**, so its place, zoom and hidden branches are kept. Only one
  of the two can be reached by the keyboard or a screen reader.
- **Choosing an Event opens no Concept**, as opening an unexplored one asks the model to write. On the way back,
  the map points to the Concept of the last one chosen, and unfolds only its branch. **Read on the map** opens it. At
  first **Show on the map** stood beside it and only pointed, which was taken for the way to read it, so now only an
  unexplored Concept has that one.
- **The list beside the ribbon is the whole of it**: every Event, by Era. The ribbon is hidden from screen readers, as it
  has nothing that the list doesn't.
- **Which Events have labels never depends on which is chosen**, so choosing moves nothing. The longest come first.
- **What a date leaves open is drawn, and said in words**: dashes for somewhere within a year or a decade, on a bar or a
  dot, and a soft edge for "about". The edge's width is always the same, as the notation doesn't say how wide "about" is.
- **Eras have colours of their own**, eight of them, as the map's tints nearly vanish on the ground.
- **An Era lights up on the map every Concept with an Event during it**, not only those that start in it, as the list
  has them: a term already under way is part of what was going on. The rest dim, as they do for a Concept's
  Cross-links, and nothing unfolds. A ring in the Era's colour ties the stones to it. The stones keep their tints, which
  say whose branch each is.
- **Places on the ribbon are worked out, not sampled**, and only what is near the reader is drawn. 500 Events are laid out
  in about 30 ms, so no package is needed.

## Considered

- **A river's bends**, and **a straight line**, in a prototype. Of 52 presidential Events in a desktop window, the rows
  fitted 45 labels, the bends 31 and the line 20. A straight line also scrolls sideways.
- **Events on the map itself.** The map is laid out by what led to what, so time would have no direction there.
- **Scaling time unevenly**, to give busy years more room. Then how far apart two Events look would say nothing.
- **A lane for each of many that overlap.** More than six would leave labels no room, so the rest share lanes.
