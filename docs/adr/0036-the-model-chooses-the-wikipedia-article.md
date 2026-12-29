# The model chooses the Wikipedia article

Accepted, 29 December 2026. [Wikipedia](../sources.md#wikipedia) describes it as built.

A name can mean several things. The server took the article by its name, and preferred one of the same name found near the
journey's start. Georgia under Thirteen colonies was the country. Counting how many of the start's words each article has
fixed that and broke others: the planet Jupiter's introduction tells of ancient Roman religion, which it is named after.

- **What tells meanings apart is context, and judging it is the model's work.** It is given the Concept, the route to it,
  the reader's goal, and the title and opening of each article found, 12 at most. It answers with one, or that none will do.
- **The reader supplies the context, and the app passes it on.** No rule will always pick right. A clearer goal, or a better
  place on the map, is how a reader puts it right.
- **Only when the name leaves it open.** One article of exactly that name, with nothing narrower found near the start, is
  taken without asking.
- **Never in the way.** With no answer in 4 seconds, the likeliest by name is taken, as before.
- **An agent's search doesn't ask.** It would spend the reader's money, and the agent can judge what it gets.

Tried with `gpt-6.2-sol` on 23 hard names, it was right for 22 with the Goal and 23 without, in about a second and for 0.2 cents
each. [The results](../evaluating-journeys.md#changed-after-that-run) have the details.

## Considered

- **Better rules on shared words.** Free and quick, but each fixed some names and broke others.
- **Giving the writing model every article in full.** No extra call, but several times the input for every Section, and the
  picture is looked up before it answers.
- **Naming the article in the journey plan.** Only planned journeys have one.
