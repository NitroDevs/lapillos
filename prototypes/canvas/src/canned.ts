// Hand-written content for one rich Knowledge Journey. Every entry can also be a starting Concept.

export interface CannedConcept {
  summary: string;
  text: string;
  /** Appended by the first "Tell me more". */
  more: string;
  /** [name, why]. The first four are offered after reading; the rest by "More topics". */
  related: [name: string, why: string][];
}

/** a + label + b reads as a sentence. */
export const CANNED_LINKS: [a: string, label: string, b: string][] = [
  ['Light-dependent reactions', 'supply the energy for', 'Calvin cycle'],
  ['Chlorophyll', 'catches the light for', 'Light-dependent reactions'],
  ['Chlorophyll', 'forms the reaction centre of', 'Photosystem II'],
  ['Autumn leaf colour', 'begins with the breakdown of', 'Chlorophyll'],
  ['Photosystem II', 'made the oxygen behind', 'Great Oxidation Event'],
  ['Cyanobacteria', 'caused', 'Great Oxidation Event'],
  ['Cyanobacteria', 'are living relatives of', 'Chloroplast'],
  ['Cyanobacteria', 'were the first to evolve', 'Photosystem II'],
  ['Endosymbiosis', 'explains the origin of', 'Chloroplast'],
  ['Endosymbiosis', 'explains the origin of', 'Mitochondria'],
  ['Mitochondria', 'are lined with', 'ATP synthase'],
  ['Cellular respiration', 'reverses the equation of', 'Photosynthesis'],
  ['Cellular respiration', 'makes most of its ATP by', 'Chemiosmosis'],
  ['Chemiosmosis', 'turns', 'ATP synthase'],
  ['Chemiosmosis', 'stores the energy of', 'Light-dependent reactions'],
  ['Stomata', 'admit the carbon dioxide for', 'RuBisCO'],
  ['Stomata', 'open at night in', 'C4 and CAM plants'],
  ['C4 and CAM plants', 'work around the flaw in', 'RuBisCO'],
  ['RuBisCO', 'brings carbon into life in', 'Carbon cycle'],
  ['Cellular respiration', 'returns carbon to', 'Carbon cycle'],
  ['Carbon cycle', 'ended', 'Snowball Earth'],
  ['Banded iron formations', 'foreshadow', 'Great Oxidation Event'],
  ['Great Oxidation Event', 'may have triggered an early', 'Snowball Earth'],
  ['Great Oxidation Event', 'made possible', 'Ozone layer'],
  ['Great Oxidation Event', 'opened the way for', 'Cellular respiration'],
  ['Photosystem II', 'takes the first step in', 'Light-dependent reactions'],
  ['ATP synthase', 'makes the ATP in', 'Light-dependent reactions'],
  ['Light-dependent reactions', 'are the first half of', 'Photosynthesis'],
  ['Calvin cycle', 'is the second half of', 'Photosynthesis'],
  ['RuBisCO', 'takes the first step in', 'Calvin cycle'],
  ['Stomata', 'admit the carbon dioxide for', 'Calvin cycle'],
  ['Mitochondria', 'host most of', 'Cellular respiration'],
  ['ATP synthase', 'makes most of the ATP in', 'Cellular respiration'],
  ['Chloroplast', 'houses', 'Calvin cycle'],
  ['Chloroplast', 'is packed with', 'Chlorophyll'],
];

export const CANNED: Record<string, CannedConcept> = {
  Photosynthesis: {
    summary: 'How plants, algae and some bacteria turn light, water and air into sugar.',
    text: `Photosynthesis is the process by which plants, algae and some bacteria use light to build sugar out of carbon dioxide and water. Nearly every food chain on Earth begins here, and so does the oxygen you are breathing.

The overall bookkeeping looks simple:

> 6 CO₂ + 6 H₂O + light → C₆H₁₂O₆ + 6 O₂

That one line hides **two linked stages**. They run in different parts of the cell's chloroplasts and trade molecules back and forth:

| Stage | Where | Takes in | Gives out |
|---|---|---|---|
| Light-dependent reactions | Thylakoid membranes | Light, water | ATP, NADPH, oxygen |
| Calvin cycle | Stroma | Carbon dioxide, ATP, NADPH | Three-carbon sugar |

A persistent misconception is that plants build themselves from soil. Most of a tree's dry mass is carbon and oxygen that came from *the air*. The oxygen gas it releases, on the other hand, comes from the water, as experiments with a heavy isotope of oxygen indicated in the 1940s.`,
    more: `### How efficient is it?

Less than you might guess. Even in ideal conditions, the most common form of photosynthesis can store only about **4 to 5 percent** of the solar energy striking a leaf, and crops in the field usually manage around 1 percent over a season. Much of sunlight falls outside the usable wavelengths, some is lost as heat, and some of the captured energy is spent undoing the plant's own biochemical mistakes.

A solar panel does far better on paper. But a leaf assembles and repairs itself, and stores its energy in a form that keeps.`,
    related: [
      ['Light-dependent reactions', 'Where the light is actually caught'],
      ['Calvin cycle', 'Where air becomes sugar'],
      ['Chlorophyll', 'The pigment that starts it all'],
      ['Great Oxidation Event', 'How it remade the atmosphere'],
      ['Chloroplast', 'The compartment it happens in'],
      ['Stomata', 'How the carbon dioxide gets in'],
      ['Cellular respiration', 'The same equation, reversed'],
    ],
  },
  'Light-dependent reactions': {
    summary: 'Light splits water and charges up two carrier molecules, ATP and NADPH.',
    text: `The light-dependent reactions turn light into chemical energy a cell can spend. They take place in the **thylakoids**, flattened membrane sacs inside the chloroplast, and they stop within moments of darkness.

Energy moves through a chain of protein complexes set in the membrane:

1. **Photosystem II** absorbs light and passes on an energised electron. It replaces that electron by splitting water, releasing oxygen.
2. **Cytochrome b₆f** uses some of the electron's energy to move protons into the thylakoid.
3. **Photosystem I** re-energises the electron with a second dose of light.
4. The electron ends up on **NADPH**, ready to be used for building sugar.

The protons matter as much as the electrons. They crowd inside the thylakoid and escape through ATP synthase, which harnesses the flow to make **ATP**. Drawn on an energy diagram, the electron's path zigzags up, down and up again, which is why this is nicknamed the *Z-scheme*.`,
    more: `### A useful short circuit

Electrons do not always travel the full route. In *cyclic electron flow*, photosystem I sends its electrons back towards cytochrome b₆f rather than on to NADPH. The result is extra proton pumping and extra ATP, with no oxygen released.

Cells need this flexibility because the Calvin cycle uses three ATP for every two NADPH, and the straight-through route alone falls slightly short of that ratio.`,
    related: [
      ['Photosystem II', 'The complex that splits water'],
      ['ATP synthase', 'A rotary motor made of protein'],
      ['Chemiosmosis', 'Storing energy as a gradient'],
      ['Chloroplast', 'The structure around the membranes'],
      ['Chlorophyll', 'What absorbs the light'],
      ['Calvin cycle', 'Where the ATP and NADPH are spent'],
    ],
  },
  'Calvin cycle': {
    summary: 'A loop of enzymes that uses ATP and NADPH to build sugar from carbon dioxide.',
    text: `The Calvin cycle is where carbon dioxide stops being a gas and becomes part of a living thing. It runs in the **stroma**, the fluid that fills a chloroplast, using the ATP and NADPH made by the light-dependent reactions.

It has three phases:

- **Fixation.** The enzyme RuBisCO attaches CO₂ to a five-carbon molecule called RuBP. The product splits at once into two three-carbon molecules.
- **Reduction.** ATP and NADPH convert those into G3P, a simple three-carbon sugar.
- **Regeneration.** Most of the G3P is recycled to rebuild RuBP, so that the loop can turn again.

The accounting is strict. Of every six G3P made, **five go back into the cycle** and just one can leave. That takes three CO₂, nine ATP and six NADPH.

It is often called the "dark reactions", which is misleading. The cycle doesn't use light directly, but in most plants it *runs in daylight*, because light supplies its ingredients and switches on several of its enzymes.`,
    more: `### How it was worked out

Melvin Calvin, Andrew Benson and James Bassham traced the cycle at Berkeley in the late 1940s and 1950s. They fed algae **radioactive carbon-14**, killed the cells in hot alcohol after shorter and shorter intervals, and looked at which compounds had become radioactive.

After only a few seconds, most of the label sat in a single three-carbon compound. That was the first stable product, and the thread from which the rest of the loop was unpicked. Calvin received the 1961 Nobel Prize in Chemistry. Many now call it the *Calvin-Benson cycle* to share the credit.`,
    related: [
      ['RuBisCO', 'The slow enzyme everything depends on'],
      ['C4 and CAM plants', 'Two upgrades for hot climates'],
      ['Stomata', 'Letting carbon dioxide in'],
      ['Carbon cycle', 'Where that carbon goes next'],
      ['Light-dependent reactions', 'The source of its ATP and NADPH'],
      ['Chloroplast', 'The setting for the cycle'],
    ],
  },
  Chlorophyll: {
    summary: 'The green pigment that absorbs red and blue light and lets go of electrons.',
    text: `Chlorophyll is the pigment that makes leaves green. It absorbs strongly in the **blue** and **red** parts of the spectrum and weakly in the green, so more green light is reflected or passes through to your eye.

The molecule has two working parts. A flat ring with a *magnesium* atom at the centre catches light, and a long oily tail helps hold it in place among membrane proteins. The ring is a close chemical cousin of **heme**, which carries oxygen in blood but holds iron where chlorophyll holds magnesium.

Plants use two main versions:

| Type | Role | Colour |
|---|---|---|
| Chlorophyll *a* | Takes part directly in the electron transfer | Blue-green |
| Chlorophyll *b* | Widens the range of light absorbed | Yellow-green |

Most chlorophyll never gives up an electron. Hundreds of molecules work together as an **antenna**, passing absorbed energy from neighbour to neighbour until it reaches a special pair at the reaction centre. Only there does light become chemistry.`,
    more: `### Why not use green light too?

Leaves absorb more of it than their colour suggests. Green light that gets past the first layer of cells scatters around inside the leaf, and much of it is eventually absorbed. A typical leaf takes in well over half of the green light that reaches it.

A black leaf would absorb still more, but at midday most leaves already catch more light than they can process. Modelling suggests that green plants may gain something valuable by ignoring the strongest part of the spectrum: **a steadier supply of energy** in flickering light.`,
    related: [
      ['Autumn leaf colour', 'What shows when it is dismantled'],
      ['Photosystem II', 'Chlorophyll at its most reactive'],
      ['Light-dependent reactions', 'What the captured energy does'],
      ['Chloroplast', 'Where it is kept'],
      ['Cyanobacteria', 'Using it for billions of years'],
      ['Heme', 'Its iron-bearing cousin in blood'],
    ],
  },
  'Great Oxidation Event': {
    summary: 'About 2.4 billion years ago, oxygen began to build up in the air for the first time.',
    text: `For roughly the first half of Earth's history, the atmosphere held almost no free oxygen. Then, starting around **2.4 billion years ago**, oxygen began to accumulate. The shift is known as the Great Oxidation Event, and microbes were responsible.

The evidence is written in rock. Certain sulphur isotope patterns, which form only in air almost free of oxygen, vanish from the record. Grains of pyrite and uraninite, which break down readily in oxygen, stop surviving in riverbeds. *Red beds*, sediments stained by rust, start to appear.

The timing holds a puzzle. Oxygen-producing cyanobacteria may have evolved **hundreds of millions of years earlier**. For a long time, it seems, oxygen was consumed as fast as it was made, by volcanic gases and by iron dissolved in the sea. Only when those sinks weakened, or production grew, did the balance tip.

For organisms adapted to a world without it, oxygen was a corrosive poison. Some probably died out, some retreated to airless mud where their descendants still live, and a few learned to *use* it.`,
    more: `### Not yet breathable

"Great" describes the change, not the amount. Oxygen probably rose to somewhere between a fraction of a percent and a few percent of today's level for much of the time that followed. Geologists call part of that long quiet stretch the **"boring billion"**.

A second rise, between about 800 and 540 million years ago, brought levels closer to modern ones, around the time that large animals appear in the fossil record. Whether oxygen caused that flourishing, or only permitted it, is still debated.`,
    related: [
      ['Cyanobacteria', 'The microbes responsible'],
      ['Banded iron formations', 'Rust on the ancient sea floor'],
      ['Snowball Earth', 'A possible icy consequence'],
      ['Ozone layer', 'A shield made of the new oxygen'],
      ['Cellular respiration', 'Learning to live with oxygen'],
      ['Endosymbiosis', 'A partnership that followed'],
    ],
  },
  Chloroplast: {
    summary: 'The green compartment in plant cells where photosynthesis takes place.',
    text: `A chloroplast is a compartment inside plant and algal cells, typically **5 to 10 micrometres** long, in which photosynthesis takes place. A single leaf cell may hold several dozen.

Its architecture separates the two stages of the work:

- An **outer envelope** of two membranes controls what enters and leaves.
- The **stroma**, a dense fluid, contains the enzymes of the Calvin cycle.
- The **thylakoids** are flattened sacs, stacked in places into *grana*. Their membranes hold the light-capturing machinery.

Chloroplasts also carry their own small **genome** and make some of their own proteins. They divide by pinching in two, as bacteria do, and a plant cell can't build one from scratch. These are strong hints that the chloroplast was once an independent organism.

They aren't fixed in place, either. In dim light they spread out along the cell surfaces facing the light. In harsh light they slide to the side walls and *shade one another*.`,
    more: `### One of a family

The chloroplast is the best known of a group called **plastids**, which can change from one kind to another as a plant develops:

- *Amyloplasts* store starch, and help roots sense which way is down.
- *Chromoplasts* hold the reds and oranges of ripe tomatoes and many petals.
- *Etioplasts* wait in seedlings grown in the dark, ready to turn green within hours of light.

A tomato turning from green to red is, in part, its chloroplasts becoming chromoplasts.`,
    related: [
      ['Endosymbiosis', 'How it came to live in cells'],
      ['Cyanobacteria', 'Its free-living relatives'],
      ['Mitochondria', 'Another organelle with its own DNA'],
      ['Chlorophyll', 'The pigment it contains'],
      ['Light-dependent reactions', 'What its membranes do'],
      ['Calvin cycle', 'What its stroma does'],
    ],
  },
  'Photosystem II': {
    summary: 'The protein complex that uses light to pull electrons out of water.',
    text: `Photosystem II does something chemists still struggle to imitate cheaply. At everyday temperatures, using only visible light, it **splits water**.

When light reaches its reaction centre, a group of chlorophylls known as **P680** loses an electron. The oxidised form that remains is one of the strongest oxidising agents in biology, strong enough to pull replacement electrons from water by way of a small metal cluster:

> 2 H₂O → O₂ + 4 H⁺ + 4 electrons

That cluster contains *four manganese atoms, one calcium and five oxygens*. It must lose four electrons, one per photon, before it can release a single molecule of O₂. In 1970 Bessel Kok explained this with a cycle of five states, after experiments showing that oxygen from brief light flashes peaks on the third flash and every fourth one after it.

The work is destructive. One of the core proteins, **D1**, is damaged so often that in bright light it may be replaced about every half hour. The numbering is a historical accident: photosystem II acts *before* photosystem I, but was identified second.`,
    more: `### The artificial leaf

Photosystem II is the model for efforts to make fuel directly from sunlight. If a cheap, durable material could split water as well as the manganese cluster does, the hydrogen could be **stored and burned without carbon emissions**.

Existing catalysts work, but the best in acidic conditions depend on iridium, one of the rarest metals in Earth's crust. Nature's version uses common elements. Its weakness is that it falls apart quickly and relies on a living cell for constant repair.`,
    related: [
      ['Chlorophyll', 'The pigment at its core'],
      ['Cyanobacteria', 'Where water-splitting began'],
      ['Great Oxidation Event', 'The long-term consequence'],
      ['Artificial photosynthesis', 'Imitating it for fuel'],
      ['ATP synthase', 'Using the protons it releases'],
    ],
  },
  'ATP synthase': {
    summary: 'A molecular turbine, spun by protons, that makes most of a cell’s ATP.',
    text: `ATP synthase is a **rotary motor** about ten nanometres across. It sits in a membrane, lets protons flow through it, and uses the resulting spin to assemble ATP, the molecule cells spend to get things done.

It has two connected parts. The **F₀** portion in the membrane contains a ring that turns as protons pass. A central shaft carries that rotation into **F₁**, a knob made of three pairs of proteins, where the chemistry takes place.

Each of the three sites cycles through a set of shapes as the shaft turns:

1. *Open*, letting go of finished ATP
2. *Loose*, holding fresh ADP and phosphate
3. *Tight*, pressing them together into ATP

One full turn makes **three ATP**. The rotation isn't a figure of speech, either. In 1997 researchers in Japan fixed part of the enzyme to a glass slide, attached a fluorescent filament to its shaft, and *filmed it turning* under a microscope.`,
    more: `### Running backwards

The motor is reversible. Given plenty of ATP and little proton gradient, it spins the other way, breaking down ATP to **pump** protons. Some bacteria rely on this to maintain the gradients they need for swimming and for taking in nutrients.

Your own cells get through an amount of ATP comparable to your **body weight** each day, though you hold only a small fraction of that at any one moment. Each molecule is recycled many hundreds of times.`,
    related: [
      ['Chemiosmosis', 'The gradient that drives it'],
      ['Mitochondria', 'Where your own cells keep it'],
      ['Cellular respiration', 'Its other great use'],
      ['Light-dependent reactions', 'Its role in leaves'],
      ['Molecular motors', 'Other machines made of protein'],
    ],
  },
  Chemiosmosis: {
    summary: 'Storing energy by pumping protons across a membrane, then letting them back.',
    text: `Chemiosmosis is the way cells turn the energy of moving electrons into ATP. The idea is like a hydroelectric dam: pump protons to one side of a membrane, then make them **do work** on the way back.

Three things are required:

- a membrane that protons can't easily cross
- pumps, powered by light or by food, that push protons through it
- ATP synthase, which offers the easiest route home

*Both* chloroplasts and mitochondria work this way, as do most bacteria. It is one of the most widely shared features of life, and some researchers suspect that natural proton gradients at deep-sea vents played a part in life's origin.

Peter Mitchell proposed the theory in **1961** and it met years of resistance, partly because biochemists were searching for a high-energy chemical intermediate that didn't exist. A striking test came in 1966. André Jagendorf and Ernest Uribe soaked thylakoids in acid, moved them quickly to an alkaline solution, and got *ATP in complete darkness*. Mitchell won the Nobel Prize in 1978.`,
    more: `### Making heat instead

If protons can leak back without passing through ATP synthase, their energy is released as **heat**. Newborn babies and hibernating mammals do this on purpose, using a protein called *thermogenin* in their brown fat.

The same trick can be lethal. In the 1930s a chemical called DNP, which carries protons across membranes, was sold as a slimming drug. It did burn energy, but it left no way of controlling the resulting heat, and people died of overheating.`,
    related: [
      ['ATP synthase', 'The turbine in the dam'],
      ['Mitochondria', 'Chemiosmosis powered by food'],
      ['Cellular respiration', 'The process it completes'],
      ['Light-dependent reactions', 'Chemiosmosis powered by light'],
      ['Origin of life', 'Gradients at deep-sea vents'],
    ],
  },
  RuBisCO: {
    summary: 'The enzyme that captures carbon dioxide. It is slow, error-prone and everywhere.',
    text: `RuBisCO captures carbon dioxide and attaches it to a sugar. Almost all of the carbon in your body passed through this enzyme at some point. It is often described as the **most abundant protein on Earth**, and can make up as much as half of the soluble protein in a leaf.

It has to be abundant, because it is *slow*. Many enzymes handle hundreds or thousands of molecules per second. RuBisCO in plants manages roughly **three**.

It also makes mistakes. The enzyme has trouble telling CO₂ from O₂, and when it grabs oxygen it makes a product the plant has to salvage at a cost. This is called **photorespiration**. At around 25 °C it happens about once for every three or four successful captures, and it worsens as the temperature rises.

The flaw makes historical sense. RuBisCO evolved when the atmosphere contained *hardly any oxygen*, so there was little to confuse. By the time there was, the enzyme was too deeply embedded to replace.`,
    more: `### Can it be improved?

Engineers have tried for decades, and have run into what looks like a **trade-off**: versions that are better at rejecting oxygen tend to work more slowly. Some red algae do have notably more selective forms, but assembling those inside crop plants has proved difficult.

Working around the enzyme may be more promising. In field trials reported in 2019, tobacco plants given a *shortcut* for processing the waste from photorespiration grew up to around 40 percent more biomass than unmodified plants.`,
    related: [
      ['C4 and CAM plants', 'Working around its weakness'],
      ['Carbon cycle', 'The global flow it feeds'],
      ['Stomata', 'Controlling its carbon supply'],
      ['Cyanobacteria', 'Who pack it into tiny shells'],
      ['Photorespiration', 'The cost of its mistakes'],
    ],
  },
  'C4 and CAM plants': {
    summary: 'Plants that concentrate carbon dioxide, letting them thrive in heat and drought.',
    text: `In hot, dry conditions, ordinary photosynthesis runs into trouble. Leaves close their pores to save water, carbon dioxide runs low inside, and the enzyme RuBisCO starts grabbing more oxygen by mistake. Two groups of plants have found ways to **concentrate CO₂** around it.

| Strategy | What is separated | Examples |
|---|---|---|
| **C4** | *Space*: capture in outer cells, sugar-making in inner ones | Maize, sugar cane, sorghum |
| **CAM** | *Time*: capture at night, sugar-making by day | Cacti, pineapple, agave |

Both begin with a different enzyme, **PEP carboxylase**, which doesn't react with oxygen at all. It stores carbon in a four-carbon acid, hence the name C4. The acid is later broken down to release CO₂ right where RuBisCO needs it.

The extra steps cost energy, so in cool, shady places ordinary plants tend to win. In heat and strong light the C4 plants pull ahead. They make up only around *3 percent* of flowering plant species, but account for something like a **quarter** of the photosynthesis on land.`,
    more: `### Evolved again and again

C4 photosynthesis has arisen independently **more than sixty times**, which makes it one of the best examples of convergent evolution. The enzymes involved already existed in ordinary plants doing other jobs. What changed was where they were made, and how much.

That history encourages the C4 Rice Project, an international effort to bring the pathway into rice. In principle it could raise yields by as much as half while using less water, though it means altering *leaf anatomy* as well as chemistry.`,
    related: [
      ['RuBisCO', 'The enzyme being worked around'],
      ['Stomata', 'Why water and carbon compete'],
      ['Convergent evolution', 'The same answer, many times'],
      ['Calvin cycle', 'The shared final stage'],
      ['Carbon cycle', 'Their outsized contribution'],
    ],
  },
  Stomata: {
    summary: 'Adjustable pores in leaves that trade water for carbon dioxide.',
    text: `Stomata are microscopic pores, mostly on the undersides of leaves, through which plants exchange gases with the air. The name is Greek for *mouths*. A square millimetre of leaf commonly has **a hundred or more**.

Each one poses a dilemma. Opening it lets carbon dioxide in, but water vapour pours out far faster. A plant typically loses **several hundred molecules of water** for each molecule of CO₂ it gains.

The pore is the gap between two curved **guard cells**. When they take in potassium ions, water follows, the cells swell and bow apart, and the pore opens. When they lose water, it closes. Several signals feed into the decision:

- *Light*, especially blue light, opens them
- *High CO₂* inside the leaf closes them
- *Drought* closes them, through the hormone **abscisic acid**

Open pores take up only a few percent of the leaf surface at most, yet almost all of the water a plant gives off goes through them. Together the world's plants return more water to the air than evaporates directly from the ground.`,
    more: `### A record of ancient air

Many plants grow **fewer stomata when carbon dioxide is plentiful**, since each pore then brings in more. F. Ian Woodward reported this in 1987, when he compared fresh leaves with herbarium specimens collected over the previous two centuries and found that the density had fallen as CO₂ rose.

Fossil leaves can be read the same way. Counting stomata on ancient relatives of living plants such as *Ginkgo* gives an estimate of CO₂ levels tens of millions of years ago.`,
    related: [
      ['C4 and CAM plants', 'Opening at night to save water'],
      ['Carbon cycle', 'What flows through the pores'],
      ['Transpiration', 'How water climbs a tree'],
      ['RuBisCO', 'Waiting for the carbon dioxide'],
      ['Calvin cycle', 'What it is used for'],
    ],
  },
  'Carbon cycle': {
    summary: 'The movement of carbon between air, life, oceans and rock.',
    text: `Carbon is always on the move between air, living things, oceans and rock. The carbon cycle is really **two cycles running at very different speeds**.

The *fast* one is driven by life. Land plants take in roughly 120 billion tonnes of carbon a year through photosynthesis, and respiration and decay return nearly the same amount. You can see the planet breathing in the measurements: atmospheric CO₂ falls each northern summer and climbs again in winter.

The *slow* one is driven by geology and takes many thousands to millions of years:

1. Rain, made slightly acidic by CO₂, weathers rock.
2. Rivers carry the dissolved products to the sea.
3. Shells and sediment lock the carbon into limestone.
4. Volcanoes eventually return it to the air.

Burning fossil fuels moves carbon from the slow cycle into the fast one, at about **10 billion tonnes a year**. That is small beside the natural flows, but those were close to balance. Oceans and land absorb around half of the addition. *The rest stays in the air.*`,
    more: `### Earth's thermostat

Over very long periods the slow cycle **regulates the climate**. A warmer world has more rain and faster weathering, which draws down CO₂ and cools things again. A colder one slows weathering, so volcanic CO₂ builds up and warms it.

This feedback helps to explain how Earth stayed mostly suitable for liquid water while the Sun grew about 30 percent brighter. It isn't a remedy for present warming, since it takes *hundreds of thousands of years* to act.`,
    related: [
      ['Cellular respiration', 'Returning carbon to the air'],
      ['Snowball Earth', 'When the thermostat failed'],
      ['Ocean acidification', 'What absorbed carbon does'],
      ['RuBisCO', 'The entrance to living things'],
      ['Photosynthesis', 'The great intake'],
    ],
  },
  Cyanobacteria: {
    summary: 'The bacteria that invented oxygen-producing photosynthesis and changed the planet.',
    text: `Cyanobacteria are the only bacteria known to carry out **photosynthesis that releases oxygen**. Every other organism that does so, from seaweed to oak trees, acquired the ability from them.

They are still called *blue-green algae*, though they aren't algae. The colour comes from chlorophyll mixed with **phycocyanin**, a blue pigment that captures wavelengths chlorophyll misses.

They are at work almost everywhere:

- ***Prochlorococcus***, discovered only in the 1980s, may be the most numerous photosynthetic organism on Earth, at around 10²⁷ cells.
- ***Anabaena*** grows in chains in which some cells specialise in turning nitrogen gas into fertiliser.
- Microbial mats build layered structures called **stromatolites**, which still grow today in Shark Bay, Australia. Fossil ones are over three billion years old.

They have a darker side as well. In warm water rich in nutrients they can multiply into **toxic blooms** that close beaches and contaminate drinking water.`,
    more: `### Telling time

Cyanobacteria have one of the simplest known **body clocks**. Its core is just three proteins, *KaiA, KaiB* and *KaiC*, which add and remove phosphate groups in a rhythm of about 24 hours.

In 2005 Japanese researchers mixed the three purified proteins with ATP in a test tube, and the clock *kept ticking for days*. It needed no cell and no genes, which overturned the view that such clocks must depend on genes switching on and off.`,
    related: [
      ['Endosymbiosis', 'How one moved in for good'],
      ['Great Oxidation Event', 'Their effect on the atmosphere'],
      ['Photosystem II', 'Their key invention'],
      ['Chloroplast', 'Their domesticated relative'],
      ['Stromatolites', 'The layered rocks they build'],
      ['Nitrogen fixation', 'Their other remarkable skill'],
    ],
  },
  Endosymbiosis: {
    summary: 'The theory that some cell parts began as free-living bacteria taken inside a host.',
    text: `Some of the compartments inside your cells were once separate creatures. Endosymbiosis is the idea that **mitochondria and chloroplasts descend from bacteria** that came to live inside another cell, and stayed.

The evidence is unusually good:

- Both have their own **DNA**, usually drawn as a circle like that of bacteria.
- Both have **bacterial-style ribosomes**, and are affected by some of the same antibiotics.
- Both are wrapped in **two membranes** and reproduce by dividing.
- Their genes place them close to living bacteria: mitochondria near the alphaproteobacteria, chloroplasts among the cyanobacteria.

The idea dates from the early 1900s but was widely dismissed. **Lynn Margulis** revived it in a 1967 paper that had reportedly been rejected by about fifteen journals. Genetic sequencing in the following decades settled the matter.

Over time the guests gave up their independence. Most of their genes were lost or moved to the host's nucleus, and now *neither can live without the other*.`,
    more: `### Cells within cells within cells

It has happened more than once. Some algae acquired their chloroplasts by swallowing *another alga* that already had one. Their chloroplasts are wrapped in **three or four membranes**, and in a few groups a shrunken remnant of the swallowed alga's nucleus is still there.

It may still be happening. In 2024 researchers described a marine alga whose nitrogen-fixing bacterium has become so integrated that they proposed calling it an organelle: the **nitroplast**.`,
    related: [
      ['Mitochondria', 'The first guest to stay'],
      ['Cyanobacteria', 'The ancestor of chloroplasts'],
      ['Chloroplast', 'The second guest'],
      ['Lynn Margulis', 'Who championed the idea'],
      ['Great Oxidation Event', 'The changing world around it'],
    ],
  },
  Mitochondria: {
    summary: 'The organelles that release energy from food, using oxygen.',
    text: `Mitochondria release the energy in food and store it as ATP. They are found in nearly all complex cells, *including those of plants*, which need energy at night and in roots that never see the sun.

Each has two membranes. The inner one is folded into **cristae**, which pack in more surface for the machinery that does the work. Numbers depend on demand: a heart muscle cell may contain thousands, while mature human red blood cells have **none**.

The textbook drawing of an isolated bean is a simplification. In many living cells they form a *shifting network*, constantly joining together and splitting apart.

They carry their own DNA, a small loop that in humans has just **37 genes**. It is normally inherited only from the mother, which makes it useful for tracing maternal ancestry. Mitochondria also do more than supply power. They help regulate calcium, generate heat and decide when a damaged cell should **self-destruct**.`,
    more: `### Mitochondrial Eve

Because mitochondrial DNA passes down the maternal line, everyone alive can trace theirs to one woman, who probably lived in Africa **between about 100,000 and 200,000 years ago**.

She wasn't the only woman of her time, nor the first. Others living then may have descendants today too, but at some point each of *their* unbroken mother-to-daughter lines ended, with a generation that had only sons or no children.`,
    related: [
      ['Cellular respiration', 'The work they do'],
      ['ATP synthase', 'The turbine in the inner membrane'],
      ['Endosymbiosis', 'Where they came from'],
      ['Chemiosmosis', 'How they store energy'],
      ['Programmed cell death', 'Their role in endings'],
    ],
  },
  'Cellular respiration': {
    summary: 'Breaking down sugar with oxygen to recover its stored energy as ATP.',
    text: `Cellular respiration is how cells recover the energy stored in food. Overall it is photosynthesis written backwards:

> C₆H₁₂O₆ + 6 O₂ → 6 CO₂ + 6 H₂O + energy

Burning sugar in a flame has the same result, but loses the energy as heat and light. Cells take the molecule apart in **small steps**, and catch some of the energy on the way:

| Stage | Where | ATP from each glucose |
|---|---|---|
| Glycolysis | Cytoplasm | 2 |
| Citric acid cycle | Mitochondrial matrix | 2 |
| Oxidative phosphorylation | Inner membrane | About 26 to 28 |

Most of the yield arrives in the last stage. Electrons stripped from the sugar pass along a chain of proteins to **oxygen**, which waits at the end and combines with them to form water. *That is the reason you breathe.* Without oxygen the chain backs up and stops.

Plants respire too, day and night. In good light, photosynthesis simply outpaces it.`,
    more: `### Life without oxygen

When oxygen is short, cells can fall back on **fermentation**. It yields just 2 ATP per glucose but keeps glycolysis going. Yeast makes ethanol and carbon dioxide this way, giving us bread and beer. Hard-working muscle makes lactate.

Lactate was long blamed for sore muscles, but it is cleared *within an hour or so* of exercise. The ache that arrives a day or two later is better explained by minor muscle damage and the repair that follows. The heart and brain can even use lactate as fuel.`,
    related: [
      ['Mitochondria', 'Where most of it happens'],
      ['Chemiosmosis', 'The final, productive stage'],
      ['Carbon cycle', 'Where the carbon dioxide goes'],
      ['Fermentation', 'Managing without oxygen'],
      ['ATP synthase', 'What makes most of the ATP'],
    ],
  },
  'Autumn leaf colour': {
    summary: 'Yellows are unmasked as green fades. Reds are freshly made.',
    text: `Autumn colour is a side effect of **recycling**. As days shorten, trees in cooler regions dismantle the machinery in their leaves and draw the valuable parts, especially nitrogen, back into the wood before the leaf falls.

Chlorophyll is broken down early, and the green fades. What follows depends on the pigment:

- **Yellow and orange** come from *carotenoids*. They were there all summer, hidden by the green.
- **Red and purple** come from *anthocyanins*. Most are made **new** in autumn, from sugars left in the leaf.
- **Brown** is mainly *tannins*, left when the rest has gone.

Weather sets the quality of the show. Warm sunny days and cool nights above freezing favour the reds, because sugar is produced but lingers in the leaf.

Why a tree would spend energy colouring a leaf it is about to drop is *still argued over*. One view is that anthocyanins act as a **sunscreen**, protecting leaves while nitrogen is recovered. Another is that bright red warns insects to lay their eggs elsewhere.`,
    more: `### How a leaf lets go

Leaves aren't simply blown off. The tree develops an **abscission layer** across the base of the stalk, a band of weak cells with a corky seal beneath. The balance between two hormones, *auxin* and *ethylene*, sets the timing. Once the layer is ready, a breeze or the leaf's own weight will finish the job.

Some oaks and beeches don't complete it, and hold on to dead brown leaves all winter. This is called **marcescence**.`,
    related: [
      ['Chlorophyll', 'The green that disappears'],
      ['Carotenoids', 'The yellow that was always there'],
      ['Chloroplast', 'What is being dismantled'],
      ['Anthocyanins', 'The red that is made to order'],
      ['Carbon cycle', 'What becomes of fallen leaves'],
    ],
  },
  'Banded iron formations': {
    summary: 'Striped ancient rocks, and the source of most of our iron ore.',
    text: `Banded iron formations are striped sedimentary rocks in which dark, **iron-rich layers** alternate with pale or red layers of silica. Most formed on the sea floor between about 3.8 and 1.8 billion years ago, with a peak around 2.5 billion.

Their existence says something striking about the early ocean: it was **rich in dissolved iron**. That is possible only in water with almost no oxygen. Today iron rusts and drops out almost as soon as it arrives.

What turned the dissolved iron solid is still debated. Suggestions include:

1. oxygen released by early cyanobacteria
2. other microbes that used iron *directly* in a form of photosynthesis that makes no oxygen
3. ultraviolet light acting on the surface water

More than one may have been at work. The cause of the fine banding is *also unsettled*, with seasons, microbial booms and changes to the sediment after burial all proposed.

These rocks are the source of **most of the iron ore** mined today, notably in Western Australia and Brazil. Much of the world's steel began as mud on an ancient sea floor.`,
    more: `### A brief return

After largely disappearing for about a billion years, banded iron formations come back in rocks around **700 million years old**, closely associated with glacial deposits.

That fits the idea of a *Snowball Earth*. With the sea sealed beneath ice and cut off from the air, oxygen would run down and iron from hydrothermal vents could build up again. When the iron met oxygen once more, it fell.`,
    related: [
      ['Cyanobacteria', 'A likely source of the oxygen'],
      ['Great Oxidation Event', 'The change they foreshadow'],
      ['Snowball Earth', 'When they briefly returned'],
      ['Hydrothermal vents', 'Where the iron came from'],
      ['Iron ore', 'Their modern importance'],
    ],
  },
  'Ozone layer': {
    summary: 'A thin scattering of three-atom oxygen that blocks harmful ultraviolet light.',
    text: `The ozone layer is a region of the stratosphere, roughly **15 to 35 kilometres** up, where ozone is most concentrated. Calling it a layer oversells it: if all the ozone overhead were brought down to sea level, it would be about *three millimetres* thick.

Ozone is made from ordinary oxygen. Ultraviolet light splits O₂ into single atoms, and each can join another O₂ to form **O₃**. Ozone then absorbs ultraviolet itself, breaks apart and forms again. The effect is to block nearly all of the dangerous UV-C and most of the UV-B.

Before there was oxygen, there was **no such shield**. Its development in the wake of rising oxygen probably made shallow water and, later, dry land safer places to live.

In the 1970s and 1980s scientists found that chlorine from **CFCs**, used in aerosols and refrigerators, was destroying it. The Antarctic "hole" was reported in 1985. The *Montreal Protocol* followed in 1987 and was eventually ratified by every country. The layer is healing, and is expected to recover over Antarctica in around the 2060s.`,
    more: `### Good up high, bad nearby

The same molecule is a **pollutant at ground level**, where it forms when sunlight acts on fumes from vehicles and industry. It irritates the lungs, and damages crops by entering through their stomata.

There is also a common mix-up. The ozone hole is *not* what causes global warming. The two are linked in one useful way, though: CFCs are powerful greenhouse gases, so phasing them out to protect the ozone also **avoided a good deal of warming**.`,
    related: [
      ['Great Oxidation Event', 'Where the oxygen came from'],
      ['Montreal Protocol', 'A treaty that worked'],
      ['Ultraviolet radiation', 'What it holds back'],
      ['Stomata', 'Where ozone harms plants'],
      ['Life on land', 'What the shield made possible'],
    ],
  },
  'Snowball Earth': {
    summary: 'Times when ice may have reached the equator and covered almost the whole planet.',
    text: `At least twice, and possibly three times, Earth seems to have **frozen nearly from pole to pole**. The two best-supported episodes fall between about 720 and 635 million years ago. A possible earlier one, over two billion years ago, came around the time that oxygen first built up in the air.

The mechanism is a runaway. Ice reflects sunlight, so more ice means more cooling, which means *more ice*. Past a certain latitude the process can't stop itself.

The strongest clue is glacial debris in rocks that formed **near the equator**, at sea level. Directly above many of them lie thick *cap carbonates*, which suggest a sudden swing to extreme warmth.

Escape came from volcanoes. With the land frozen, rock weathering almost ceased, so little removed the carbon dioxide they gave off. It accumulated for **millions of years** until the greenhouse effect overcame the ice.

As for the older freeze, one hypothesis blames oxygen. If the early air was warmed by **methane**, rising oxygen would have destroyed it and removed the planet's blanket.`,
    more: `### Snowball or slushball?

Photosynthetic life survived, so there had to be light and liquid water *somewhere*. Some models keep a band of **open ocean** around the equator. Others allow thin ice, cracks, or meltwater ponds on dusty glaciers, much like those that shelter microbes in Antarctica today.

The aftermath may have mattered more than the ice. Around and after the thaws, the record shows a rise in algae and then the first **large, complex organisms**. Some think floods of nutrients from ground-up rock made the difference.`,
    related: [
      ['Carbon cycle', 'How the planet thawed'],
      ['Great Oxidation Event', 'A possible trigger'],
      ['Banded iron formations', 'A clue in the rocks'],
      ['Ediacaran life', 'What came after the ice'],
      ['Albedo', 'The feedback behind the freeze'],
    ],
  },
};
