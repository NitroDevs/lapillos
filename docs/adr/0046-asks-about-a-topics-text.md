# Asks about a topic's text

Accepted, 2 January 2027, from step 2 of [issue 241](https://github.com/NitroDevs/lapillos/issues/241).
[Exploring with your own agent](../explore-with-your-own-agent.md) describes it as built.

Explore, Tell me more, More topics and Questions could go to a reader's own Agent
([ADR 0043](0043-asks-to-a-persons-own-agent.md)). What a reader asks of the text itself still went to the in-app model:
a topic from a Section or a Highlight, Write afresh, and Tie together after a merge.

Write afresh needed a rule first. An agent may revise only the Sections it wrote
([ADR 0017](0017-one-journey-schema-for-import-and-an-mcp-server.md)), and a topic's text may have several writers: the
in-app model, other agents, an import.

## Decided

- **A topic from a Section or a Highlight is named and written in one Ask.** The in-app model takes one call to name the
  topic and another to write it, and the reader sees one click. Two Asks would leave a named topic without text whenever
  the agent stopped between them.
- **The agent names it, and the server makes it,** in the way it does for the in-app model. So the words lead to the topic
  from then on, the topic is marked as the reader's own, and the name of a topic explored already leads there
  instead of making a second.
- **An agent that goes quiet after naming leaves only the text to write.** The Ask keeps which topic it named, and the next
  take asks for that alone.
- **Highlighted words are given as material,** apart from the reader's own words for a Question. They come from the
  journey, and anyone who wrote in it may have put them there.
- **Write afresh may replace Sections the agent didn't write, and only then.** The reader pressed it for the whole text, as
  they do for the in-app model. `rewrite_concept` takes nothing but an Ask of that kind, for its Concept.
  `revise_section` stays for the agent's own Sections, without an Ask.
- **It replaces the whole text at once, one Section for each there is.** A topic half in new words and half in old would
  read as neither. Headings and the reader's questions stay, as the server puts them back whatever the agent sends.
- **The agent gives the version it read.** If the text changed meanwhile, the write is refused, and nothing is replaced
  unread.
- **The text it had is kept as an earlier Version,** which the reader can bring back. That is what makes the wide permission
  safe to give.
- **Pictures and media stay only while the new text cites what they came from.** The agent can't be asked to place them, and
  one beside text on something else would mislead.
- **Tie together is one new Section.** The Ask lists the links the merge gave the topic. An agent that finds none of them
  worth a word declines.
- **While a topic has an open Ask, the buttons that would change its text are off.** An answer added half way through Write
  afresh would only have the rewrite refused.

## Considered

- **Having the agent rewrite one Section at a time.** Each call would be smaller, but the reader would see the text change
  under them, and a stop half way would leave the mix.
- **Letting any write token rewrite a whole topic.** Nobody in the app would have asked for it, and on a shared journey the
  text may be someone else's.
- **Letting the agent choose how many Sections there are.** Topics that grew from a Section, and the reader's questions,
  hang on the ones there are.

## Consequences

- The database is version 49: an Ask keeps its Section, where in it the words start, and the topic it became. Journey files
  are as they were but for the number.
- A long topic is one large tool call, which a client may limit.
- Bridges, Chats, checks and starting a journey still go to the in-app model.
