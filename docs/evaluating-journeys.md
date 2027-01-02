# Evaluating planned journeys: results and method

For [#214](https://github.com/NitroDevs/lapillos/issues/214). See [the lists and script](../tools/JourneyEvaluation/README.md),
[Elements](#stage-3-elements), [Claude Code](#stage-4-colonies-through-mcp), [follow-up checks](#follow-up-checks) and
[dates for the Timeline](#dates-for-the-timeline).
Stages 0 to 2 cost $2.55, including two runs of Colonies. We deferred the second in-app provider.

**The proposal in short:** six journeys written in the app, then up to four by an Agent, in stages that each stop for a
look. The app's part should cost about $5.50 to $13, with **a limit of $15**. If the Agent is paid by the token, it has a
limit of its own, **$10**.

## What it should answer

1. Does a real model plan the coverage that was asked for, and does the app catch it when it doesn't?
2. Is the finished journey worth reading: the Sections, the summaries and the Cross-links?
3. Is the estimate shown before writing close to what is spent?
4. How does the app's route compare with an Agent's, given the same start?

## Journeys

The limits are set by hand, so that both routes have the same. Each journey uses Wikipedia.

| Journey | Starting Concept | Goal | Approach, grouping | Most Concepts / depth / children / Cross-links |
| --- | --- | --- | --- | --- |
| Colonies | Thirteen colonies | Understand why each of the thirteen colonies was founded, how they differed, and what drew them together | Collection, by region | 24 / 3 / 8 / 18 |
| Mathematics | Mathematics | See the major areas of mathematics, what each studies, and how they depend on one another | Overview, by kind of question | 40 / 3 / 10 / 25 |
| Presidency | US presidency | Follow every US presidency in order, and see how the power of the office changed | Sequence, by era | 60 / 2 / 12 / 60 |
| Elements | Chemical elements | Know all 118 chemical elements by family, and what each family explains about its members | Collection, by family | 150 / 3 / 20 / 30 |

- **Section length:** long for Colonies, as #214 asks for fuller writing there, and normal for the rest.
- **Second groupings:** the Presidency by power and the Elements by use are planned and compared, but not written. A plan
  costs cents. Writing both again would cost up to about $6 more.
- **Mathematics needs your agreement first.** I suggest these 24 areas from [MSC2020](https://msc2020.org/), by its codes:
  logic (03), combinatorics (05), number theory (11), algebraic geometry (14), linear algebra (15), rings and algebras
  (16), category theory (18), group theory (20), real functions (26), measure (28), complex functions (30), ordinary (34)
  and partial (35) differential equations, dynamical systems (37), harmonic analysis (42), functional analysis (46),
  differential geometry (53), general (54) and algebraic (55) topology, probability (60), statistics (62), numerical
  analysis (65), optimization (90) and game theory (91). The plan's own choice is scored first. Then the preview is edited
  to match, which is free.

## Models

| Route | Model | Journeys | Why |
| --- | --- | --- | --- |
| App | `gpt-6.2-sol` | All four | The app's default for OpenAI, and the only one with costs measured in this project |
| App | `claude-sonnet-5-5` | Colonies, Presidency | The app's default for Anthropic, at the same prices, to tell a model's faults from the app's |
| Agent | Claude Code, through MCP | Colonies, then the other three | The outside route #214 asks about. Record the model it ran on |

This needs an OpenAI and an Anthropic key. With only one, run all four journeys on that provider, and the comparison of
models is left out.

Gemini is left out: the price of `gemini-3.8-flash` doubles on 1 January 2027, and a third model adds more reading than
it would teach. Each journey is written once per model, so a small difference in scores proves nothing.

## Scoring

### Checked by a script

From the exported file, against a list fixed before the run. Each is pass or fail, with the count.

| Check | Passes when |
| --- | --- |
| Coverage | Every agreed item is there exactly once: 13 colonies, 118 elements, 47 presidencies with Cleveland's and Trump's two each apart, 24 areas |
| Limits | None of the four is passed |
| Sequence | All 46 steps are joined in the right direction |
| Writing | Every Concept has a Section and a summary |
| Cross-links | None repeats a pair or a Connection |
| Evidence | Every citation leads to a Passage, and every web page an Agent cites has its link |
| Export | The file imports again with the same Concepts, Sections, summaries and Cross-links |

The app counts a step as joined by a Connection either way round, so the script checks direction itself.

Tried on all four with the scripted model, every check passed: 16, 28, 52 and 129 Concepts. That shows the lists, the
limits and the script work together. It says nothing about a real model's planning or writing.

### Judged by reading

From 0 to 3: 0 wrong or useless, 1 weak, 2 good, 3 would show it to someone. Read the start and 8 Concepts chosen at
random in each journey, the same ones for each route and model where both have them. For Cross-links, read 10, or all of
them if fewer.

| Score | Question |
| --- | --- |
| Writing | Does the Section explain with a concrete example, and say how it bears on the Goal? |
| Summary | Does the line alone tell you what the Concept is? |
| Relationships | Does the Cross-link say something true that the map doesn't? |
| Grouping | Does the map make sense at a glance, and does its second grouping show something different? |
| Navigation | Can you find a named Concept, follow a link and get back, on a computer and a phone? |

**Facts are checked apart:** 10 claims from each journey, against a source other than the one it cites. For Colonies, also
open 10 citations and see whether they support their sentences.

**Who scores.** I run the script, check the facts and give first scores. You score Colonies and Presidency without seeing
mine or which model wrote them, as I am a Claude model and may favour one. Where we differ by 2 or more, yours stands.

### Good enough

A journey passes when every scripted check passes, each score averages 2 or more, and at most 1 of its 10 facts is wrong.
A failure isn't hidden by an average: it is written down and becomes an issue.

### Recorded, not scored

Time, retries, failures, the estimate beside what was spent, and the cost beside $0.50, which is a reference and not a
limit. On Presidency, also close the browser halfway and resume from another, and check that nothing is written twice.

## Estimated cost

`gpt-6.2-sol` and `claude-sonnet-5-5` both cost $2 for a million tokens in and $10 out, by the app's price list.

| Journey | Concepts, about | Low | High | Pause at |
| --- | --- | --- | --- | --- |
| Colonies | 24 | $0.66 | $1.45 | $1.75 |
| Mathematics | 40 | $0.60 | $1.52 | $1.75 |
| Presidency | 58 | $0.86 | $2.21 | $2.50 |
| Elements | 140 | $1.93 | $4.42 | $4.50 |
| **All four, `gpt-6.2-sol`** | 262 | **$4.05** | **$9.59** | $10.50 |
| Colonies and Presidency again, `claude-sonnet-5-5` | 82 | $1.52 | $3.65 | $4.25 |
| **App's route** | 344 | **$5.57** | **$13.25** | **$14.75** |

Where these come from:

- **Low** is 1.3 cents a Concept, measured with `gpt-6.2-sol` and Wikipedia in December 2026
  ([Costs and limits](costs-and-limits.md#checking-citations)). That was for exploring, not for writing a plan.
- **High** is what the app itself assumes with a Source: 8,500 tokens in and 1,000 out, or 1,400 for long Sections, which
  is 2.7 or 3.1 cents a Concept.
- **Each plan** is 3 to 20 cents, and **the look across the map** 5 to 24 cents. The high end is the most either may write.
  Neither has been measured.
- **Citations are checked for Colonies only**, at a measured 1.1 cents a Concept.
- Claude may think or count tokens differently, so its row is less certain than the others.

**The Agent's cost is unknown.** Nothing measured says what one journey takes. On a Claude plan it uses the plan's
allowance, with no charge of its own. With an API key it is billed by the token. The first run, Colonies, sets the estimate
for the rest. The app doesn't see what an Agent spends, so it is reported apart.

## Spending limit

**$15 for the app's route, and $10 for the Agent's if it is paid by the token. $25 in all.** Reaching a limit ends that
route: it isn't raised without asking you.

1. **In each journey:** **Pause at USD**, as in the table. It is checked between Concepts, so one can go over by a step. It
   doesn't count planning or citation checks, which the next limit does.
2. **On the server:** `WritingLimit__DollarsPerDay`, set before each stage so that the total can't pass $15.
3. **At the provider:** a separate key or project with a $15 limit, which you set. The app's costs are estimates, and the
   provider's bill is what counts.
4. **For the Agent:** `--max-budget-usd` when Claude Code runs with an API key, at most $5 for Colonies.

## Order of work

Each stage ends with its results and what it cost, and the next waits for your yes.

| Stage | What | Most it may spend |
| --- | --- | --- |
| 0, done | Write the lists and the script, and try them on journeys from the scripted model | Nothing |
| 1, done | Colonies with `gpt-6.2-sol`. Correct the estimates from what it cost | $2.00 |
| 2, done | Mathematics and Presidency with `gpt-6.2-sol`. The runs with `claude-sonnet-5-5` were left out | $4.00 |
| 3, done | Elements with `gpt-6.2-sol` | $4.50 |
| 4, done | Claude Code via MCP on Colonies | $10, apart |

**Stop early** if Colonies fails a scripted check through a fault in the app, if a journey costs more than its high
estimate, or if a plan can't be made to cover its list. Fix that first: paying for a bigger journey would only show the
same fault again.

The runs use a database of their own, never your journeys, on this computer and without sign-in. The script refuses a server
that has any journey not from these lists.

## Risks to watch

- **The Elements' plan is the biggest single answer the app asks for.** The whole map of about 140 Concepts, with the
  model's thinking, has to fit in 20,000 tokens. If it is cut short, planning fails, and is still paid for.
- **Two presidencies share a name.** The map can't hold a name twice, so Cleveland's and Trump's need names such as "Grover
  Cleveland, first presidency".
- **Signed in, a journey over about 120 Concepts passes the hourly writing limit.** These runs are without sign-in, where
  300 applies, so they won't show it. Record it as a limitation.
- **Prices can change.** Compare both models' prices with the providers' pages on the day.

## What comes out of it

A results table on #214, with limitations and unknown costs named. Each fault found becomes an issue. Then #214 and the last
boxes on [#207](https://github.com/NitroDevs/lapillos/issues/207) can be ticked, or not, on evidence.

## Stage 1: Colonies

Run on 28 December 2026 with `gpt-6.2-sol`, Wikipedia, long Sections and citation checks. **It doesn't pass yet: the
app's Wikipedia lookup has to be fixed first.**

| | Estimated | Measured |
| --- | --- | --- |
| Plan | $0.03 to $0.20 | $0.016, in 19 s |
| 20 Concepts, with citation checks | $0.48 to $0.84 | $0.480 |
| Look across the map | $0.05 to $0.24 | $0.020 |
| **In all** | $0.66 to $1.45, for 24 Concepts | **$0.517**, in 4 minutes. No failed steps |

**Scripted checks.** Coverage (13 of 13), Limits, Writing, Cross-links and Export pass. Evidence passed as first written, and
fails since the script was made to notice a Source that couldn't be reached.

**First scores, by Claude:** Writing 3, Summary 2, Relationships 1.9, Grouping 2. Navigation isn't scored. The reader's own
are still to come. 9 of 10 facts hold. The tenth puts the settling of Salem in 1630, not 1626. All 10 citations opened
support their sentences.

### What needs work

1. **Wikipedia is asked for the bare name first, whatever the journey is about.** For Georgia it gave mostly the country, for
   Trade and Communication a prehistoric Asian trading network, for Intercolonial Ties the French Communist Party, and for New
   York mostly the city. The model ignored what didn't fit and wrote from what it knows, so the first three cite one Passage
   each. What drew the colonies together, a third of the Goal, has almost no evidence.
2. **One "too busy" answer from Wikipedia isn't tried again.** Imperial Disputes and Joint Resistance was written without it,
   and the plan still counts as finished.
3. **Relationships are weak.** None of the eight the plan proposed was made. Several say only that two colonies differed, such
   as "North Carolina followed a different path from New Hampshire".
4. **Small:** "Massachusetts" breaks as "Massachusett / s" on the whole map.

### Fixed since, and tried without a paid model

| Fault | Change | Tried |
| --- | --- | --- |
| Wrong articles (1) | The article must fit the journey's start as well as the name | 60 names against the real Wikipedia: 58 start from a sensible article, Georgia and Mercury among them. "Change" under Mathematics and "Crema" under Espresso don't |
| Busy Wikipedia (2) | Asked up to twice more, and one search will do if the other fails | About 1 search in 14 was refused as too busy without this. With it, none of the 60 lookups failed, in 1.3 s at most |
| Weak Cross-links (3) | The model reads how each Concept's text begins and ends, not only its summary, and is told to name what one did to the other. The server drops labels that say only that two differ or are alike | On stage 1's 11 it drops the four scored 1. The other seven average 2.4. **Whether the model now finds better ones needs a paid run** |

Reading more adds about 6,000 tokens to the look across the map for Colonies, or a cent. The broken "Massachusetts" (4) is
still to do.

### Written again with the fixes

Run on 29 December 2026 from the same plan, so both have the same 20 Concepts. **By the scripted checks and Claude's scores it
passes.** Navigation and the reader's own scores are still to come.

| | First | Again |
| --- | --- | --- |
| Scripted checks | Evidence fails | All pass |
| Citations, Passages cited | 211, 122 | 239, 133 |
| Citations in the four weakest: Georgia, Intercolonial Ties, Trade and Communication, Imperial Disputes | 3 | 19 |
| Written without Wikipedia | 1 | 0 |
| Cross-links, and Claude's average for all of them | 11, 1.9 | 12, 2.5 |
| Writing, Summary, Grouping | 3, 2, 2 | 3, 2, 2 |
| Facts right, citations that support their sentence | 9 of 10, 10 of 10 | 9 of 10, 9 of 10 |
| Cost without the plan | $0.500 | $0.533 |

- **Georgia is written from the U.S. state's article**, and New York from the state's, not the city's.
- **What drew the colonies together is better supported, but still thin:** 12 citations over three Concepts, mostly from general
  articles. The Stamp Act, the Boston Port Act and the First Continental Congress are told with no citation.
- **The wrong fact is the same one:** Salem in 1630, which is what Wikipedia's introduction to Massachusetts says.
- **The citation that falls short** is for Georgia's ban on slavery ending before 1752. That is true, but the Passages only
  say that there was a ban.
- **Read this with care.** It is one run of each, and Claude made the fixes and scored both versions, knowing which was which.

### Changed after that run

A review found that choosing the article by shared words, as in the run above, broke names that were right before: Jupiter
under Roman religion became the planet. The model now chooses, from the route and the Goal
([ADR 0036](adr/0036-the-model-chooses-the-wikipedia-article.md)). Labels are also dropped more exactly. No journey has
been written with either yet, but the choice was tried alone.

**Tried on 23 names chosen to be hard, with `gpt-6.2-sol`, on 29 December 2026.** Claude fixed which articles count as right
before the run.

| | Route and Goal | Route only |
| --- | --- | --- |
| Right article | 22 of 23 | 23 of 23 |
| Put to the model | 17 | 17 |
| Time for each, middle and longest | 0.9 s, 1.8 s | 0.8 s, 1.2 s |
| Cost | $0.036 | $0.036 |

- **Each choice costs about 0.2 cents**, 990 tokens in and 12 out, and none reached the 4-second limit.
- **The one miss:** with the Goal, New York was given the Thirteen Colonies article, not the state's.
- **The Goal made no name better here**, as where each journey starts was enough. It is all there is to go by for a journey's first Concept,
  which wasn't tried.
- One run of each, so a difference of one name says little.

## Stage 2: Mathematics and the Presidency

Written on 29 December 2026 with `gpt-6.2-sol` and Wikipedia, normal Sections, no citation checks, both at the same time.
**By the scripted checks and Claude's scores, Mathematics passes once its plan was edited. The Presidency doesn't pass:** two
presidencies were written without evidence, and the current one is out of date.

| | Mathematics | Presidency |
| --- | --- | --- |
| Concepts, Cross-links | 32, 21 | 56, 60 |
| Coverage in the model's own plan | **17 of 24** | 47 of 47, in order |
| Scripted checks as written | All pass | **Evidence fails**, the rest pass |
| Citations | 174 | 252 |
| Writing, Summary, Relationships, Grouping, by Claude | 2.9, 2.2, 2.7, 2 | 2.4, 2.4, 2.2, 2 |
| Facts right | 10 of 10 | 11 of 12 |
| Estimated | $0.60 to $1.52, for 40 Concepts | $0.86 to $2.21, for 58 |
| **Measured, with the plan** | **$0.519**, in 5 minutes | **$0.980**, in 9 minutes |
| Of that: plan, Concepts, look across the map | $0.025, $0.458, $0.037 | $0.032, $0.874, $0.073 |

A Concept cost 1.4 to 1.6 cents. At that rate the Elements would cost about $2.30.

### What needs work

1. **The app doesn't notice that a plan misses what the reader expects.** The Mathematics plan had no group theory, rings, harmonic
   analysis or game theory, and put the two kinds of differential equation together. The preview still said nothing was
   missing, as it checks the plan against the model's own list. It can only check a list it is given, and this one was not
   given.
2. **A search of Wikipedia that takes over 3 seconds isn't tried again.** Gerald Ford and Trump's first presidency were
   written without it, 2 of 88 lookups, and cite nothing. Only a "too busy" answer is tried again. The plan still counts
   as finished.
3. **A subject that is still changing can be told out of date, without saying so.** The 47th presidency says that the
   Supreme Court limited injunctions in 2025 "without deciding" whether the order on birthright citizenship is
   constitutional, and stops there. The Court ruled against the order on 30 June 2026, six months before this was written.
   The sentence has no citation, so it is probably from what the model learned in training. The Section also says that Republicans began with both chambers, but not that they lost them in the
   2026 midterms, which the first Passage it cites says.
4. **Eight of the 46 steps say only "was succeeded by"**, which the order already shows.
5. **Small:** Barack Obama's summary gives only his dates and that he was the first African American president, nothing about
   the power of the office.

### What went well

- Every Concept with evidence was written from a sensible article, such as "First presidency of Grover Cleveland" and "Second
  presidency of Grover Cleveland" for names that differ only by number. This is the first journey written since the model
  began to choose the article.
- The Cross-links in Mathematics say what one area does for another, such as "Measure Theory formalizes Probability Theory".

### How it was done, and what wasn't

- **The Mathematics plan was edited by hand to the 24 areas before writing**, as proposed: 11 Concepts out and 7 in, in the same
  seven groups. So its Grouping score is partly for that edit.
- **The script was changed after seeing the Presidency's plan**, to accept numbered names such as "24. Grover Cleveland".
- **The facts in Mathematics are its worked examples, worked out again**, not looked up in another source. The Presidency's were
  looked up outside Wikipedia. Two more than the ten proposed were checked, one of them because it looked out of date.
- **Not done:** the Presidency's second grouping, by power; closing the browser halfway and resuming from another; Navigation; and
  the reader's own scores.

### Changed after that run

| Fault | Change |
| --- | --- |
| Missing areas (1) | **Must include** on the planning form takes topics the plan has to cover, and the preview names those it lacks. Without a list, the preview says that nothing has checked the coverage |
| Slow Wikipedia (2) | A search is sent once more after 1.5 seconds, counted from when it is sent, within 5 seconds for both. A Concept written without its Source is marked in the writing dialog, with a button to write it again |
| Out of date (3) | The model is told today's date, to take how changing things stand only from the Passages, and to tell of later changes they report |

**Three presidencies were written again on 29 December 2026** with `gpt-6.2-sol`, for $0.046, or 1.5 cents each. The model
sees the earlier text as it does this, so it keeps much of it.

| | Before | After |
| --- | --- | --- |
| 47th, Donald Trump | Leaves out that Republicans lost both chambers in the 2026 midterms | Says so, with a citation, and what it changes |
| | Stops at the Court's ruling of 2025 on injunctions | **The same.** The ruling of June 2026 isn't in the Passages it cites, and the text doesn't say that there may be later news |
| 45th, Donald Trump | No citations, as Wikipedia was too slow | Cites two Passages, and adds that Biden ended the emergency. The part on the border is still from what the model knows |
| 46th, Joe Biden | Had nothing out of date | Nothing new wrong |

So what a Passage says is now used, but **what no Passage says can still be missing without a word**. One run of each says little.
At that point Must include was untested and the Ford Section had not been retried.

## Stage 3. Elements

The first family plan included all 118 elements exactly once without help. The 133 Concepts reached depth 3
and width 15. The model suggested 8 Cross-links and made 22. Three possible additional Concepts, including
lanthanide contraction, were left for the reader. All checks passed, including export and reimport. The script
recognized 88 atomic numbers. A broader scan including summaries matched 117, with Oxygen giving eight in words.
Median Section length was 236 words. All 634 citations resolved. Silicon used only one Passage.

The family preview cost $0.062 in 69 seconds. Writing and relationships took 18 min 48 s and $3.105 against a
$3.591 estimate, without manual retries. The second preview held the inventory and limits fixed and cost $0.075
in 84 seconds. By use, 140 Concepts placed lithium with energy and dysprosium with magnets. A family branch
helped recover the chemistry. Each element still has just one home. Only the family version was written.
Total $3.242 at the app's configured prices. The signed-out run does not exercise hosted hourly limits.

Writing 2.67, summaries 2.78, relationships 2.4, grouping 3, navigation 2. Ten sampled facts had independent support.
The [evaluated half-life of Mt-278](https://www.nndc.bnl.gov/ensnds/278/Mt/adopted.pdf#page=1) supports the value
given, but the Section omits substantial uncertainty. Some comparisons, such as conductivity of silicon and tin,
need conditions. One run and one editorial reviewer give limited evidence.

At 1280 × 800, Fit left 22 stones entirely outside the viewport. Following Hydrogen to Alkali metals and back
worked at desktop and touch widths. Starting with whole levels up to a target of 32 now shows 11 stones.
Opening Alkali metals showed 17, closing returned to 11 and kept focus. A Library search for hidden Copper
opened its path and returned focus to Copper on the map. That exposed 53 stones. The target applies on opening,
and a wide first level or the reader's path can exceed it. Browser automation does not measure unaided discovery.

## Stage 4. Colonies through MCP

Claude Code chose the outline and used WebFetch for Wikipedia, with the same Goal, grouping and limits.
It reported 96 turns in 9 min 35 s and $3.269 at list prices (Opus 5.5 and Haiku 5.5), on a subscription.
This is separate from app spending. The server recorded no model charges. We stopped after Colonies because
the comparison exposed the provenance issues and further full runs would use considerable allowance.

All 13 colonies appeared once. Plymouth sat below Massachusetts Bay. All six automated checks passed,
including reimport of 24 Concepts and 18 Cross-links. All 188 Passages retained links. Median Section length
was 373 words. Writing 2.44, summaries 2.67, relationships 2.3, grouping 3, navigation 3. Rhode Island to
Massachusetts Bay and back worked at both widths. A dedicated branch on colonial union made the Goal clearer
than in the app run. One label made New York sound like the town where the Albany Congress met.

Nine of ten independent checks passed. The start puts parliamentary taxation too late. The
[Sugar Act of 1764](https://guides.loc.gov/colonial-america-business-research/trade-mercantilism)
preceded the Stamp Act. The first citations on the start, seven sample colonies and both the Stamp Act
and First Continental Congress were inspected.
The articles supported the focal details, but several saved fragments lacked context. WebFetch supplied processed,
sometimes truncated text. A URL and an excerpt flag alone cannot establish a verbatim quotation.

## Follow-up checks

Without a list, a fresh Mathematics preview again matched 17/24 ($0.026, 30 s). It missed rings and algebras,
group theory, measure theory, separate ordinary and partial differential equations, harmonic analysis and general
topology by the agreed name checks. With Must include it matched 24/24 before edits ($0.023, 25 s, 35 Concepts).

Both presidency previews kept all 47 terms and used eight groups, depth 2 and width 9. By era ($0.032, 37 s)
emphasized historical periods. By power ($0.032, 34 s) foregrounded powers such as emergency command and vetoes,
but still divided history into successive periods. It did not regroup distant presidencies by shared powers.

The presidency run finished in 570 seconds, costing $1.329 for writing and relationships against a $1.512
writing estimate. We closed the first browser context at 28 of 56 Concepts. A fresh context resumed from
the start page. One response was in flight at handoff. The next observed count was 30. All 56 had one Section
each. All 47 terms appeared once, including both nonconsecutive pairs, with 46/46 directed transitions and
60 Cross-links. Eight labels still used “was succeeded”. The first export failed evidence with 266 citations
and Andrew Johnson missing Wikipedia after a timeout. One manual retry ($0.015) restored six citations.
The second export passed all checks, including reimport. A finished plan can still need Source recovery.

Ford and the 45th presidency had citations this time, though the latter had only one Passage. The 47th
distinguished the initial majorities from the later election in its cited Passage. It did not discuss the
previously stale court example, so this run cannot establish that omission was fixed. This checks use of the
supplied evidence, not the accuracy of everything on the page. These four previews, writing and recovery
together cost $1.458 before discovery experiments.

### Discovery effort

Two additional Standard previews matched 16 and 15 areas. One needed a shorter question. Three separate reviews of
the **same 17-area draft** matched 19, 18 and 20 without the answer list. Each received only the original settings and
draft names. All three respected the limits. They separated ordinary and partial differential equations. Two lost
game theory. All still missed four exact matches including group theory. The name check cannot grade broader
umbrella topics. This small unblinded trial suggests a useful option, not a guarantee or a reason to change the default.

Each review added 30–38 seconds and $0.028–$0.036. The five extra calls cost $0.148 in all, bringing this follow-up
to $1.605 at configured rates. **Standard** stays the default. **Thorough** gives the reader both drafts and a
comparison of names. Must include was more reliable when the reader knew what belonged.

## Dates for the Timeline

For [#257](https://github.com/NitroDevs/lapillos/issues/257), on 2 January 2027. Colonies and the Presidency were planned, written
and dated again with `gpt-6.2-sol`, 8 Concepts a call and low thinking, as [ADR 0047](adr/0047-the-app-dates-a-planned-journey.md)
has it. Claude Code ran it and reported in [#282](https://github.com/NitroDevs/lapillos/pull/282). No call failed. "Guessed
before" is the design's formula for these numbers of Concepts. #282 gives $0.50 for the Presidency, rounded up in the trial's plan.

| Dates only | Section length | Concepts | Calls | Tokens in | Tokens out | Cost | Guessed before |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Colonies | Long | 22 | 4 | 44,137 | 4,059 | $0.129 | $0.19 |
| Presidency | Normal | 56 | 8 | 101,729 | 9,620 | $0.300 | $0.48 |

- **Coverage:** all 13 colonies have a founding, and all 47 presidencies a term.
- **Terms:** all 47 match Wikidata to the day.
- **Evidence:** 189 of 256 Events, 74%, have a quote that was found in a Passage.

So 8 Concepts a call and low thinking stay, and the preview's estimate
([#280](https://github.com/NitroDevs/lapillos/issues/280)) goes by these numbers.

| Fault | Change |
| --- | --- |
| Rhode Island's patent of 1643/44, one day written in two calendars, became a stretch of two years | Agents and the app's model are told how to date a double year |
| "Trump issues 143 orders in his first 100 days", a count, was an Event | The app's model is told that a count is none |
| Some quotes had the right date for something else, such as Adams's swearing-in for his proposal of roads and canals | The app's model is told that a quote must tell of its Event |

**No model has been asked with the new wording.** Not reported: whether the foundings are right, which Concepts lack a date
they should have, a random sample of the other Events, the Eras, and whether dates were suggested for the right plans.
