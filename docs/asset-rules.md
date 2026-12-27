# Who sees, copies, exports and imports an Asset

Each [Asset](using-the-app.md#assets) belongs to one Knowledge Journey and is either personal or public. That, and who
is asking, settles who sees it, which exports hold it and who can copy it. The app and the
[MCP server](mcp-server.md) are two ways into the same journeys, so the same rules hold in both.

An Asset starts personal. Only the journey's owner can make it public, in the app.

## Who sees it

| Who | Personal Asset | Public Asset |
| --- | --- | --- |
| Anyone who may open the journey in the app: its owner, and People it is shared with | Yes | Yes |
| An agent whose token includes personal text, for the same journeys as its Person | Yes | Yes |
| An agent whose token doesn't | No | Yes |
| A public link | No | Beside the Concepts the link shows |

A map can give away an exact address, such as someone's home: making it public shows that to everyone with the link.

Seeing a personal Asset isn't permission to take it along. A Person whom a journey is shared with sees its personal
Assets in the app, but no export of theirs holds them.

### Text written from a PDF

A question can be answered [from a PDF](using-the-app.md#citing-a-pdf). The answer is a Section, not an Asset, with rules of
its own:

| | Until the owner makes the answer public | Once it is public |
| --- | --- | --- |
| Anyone who may open the journey in the app | The answer, and what it cites with its page | The same |
| An agent whose token includes personal text | The same | The same |
| A public link, an agent whose token doesn't, and an export that isn't the owner's, is for a repository or leaves out personal text | Nothing | The answer. Its citations say "A PDF kept with this journey", not which PDF, page or words |

Making the PDF itself public changes none of this.

## Which export holds it

| Export | In the app | Through MCP | Assets it holds | Images and PDFs |
| --- | --- | --- | --- | --- |
| Whole journey | **Export journey** | `export_journey` with `withFiles` | The owner's: all. Anyone else's: public ones | Their bytes, in `data` |
| For a repository | **Export for a repository** | `export_journey` with `forRepository` | Public ones, whoever exports | Their bytes, in `data` |
| For an agent at work here | | `export_journey` | The owner's: all. Anyone else's: public ones | A `reference` to where each is kept |

- An agent's export counts as its owner's only through a token that includes personal text.
- A Diagram is its Mermaid text, and a map its place or coordinates, so every export that may hold one holds it whole.
- The first two are the same file from the app and from an agent, for the same Person: only `exportedAt` differs, and in
  a repository's file nothing does.
- A `reference` works only on the server it came from, and only while the original is there and unchanged. It keeps the
  answer small, for an agent that reads and edits on this server.
- A journey holds at most 12 MB of Assets, about 16 MB in base64, so a file with them inside fits the 20 MB an import takes
  unless the journey's text is several megabytes too. `export_journey` refuses a larger one with `exportTooLarge`.

```mermaid
flowchart TD
    Export[An export of a journey] --> Repository{For a repository?}
    Repository -- Yes --> Public[Public Assets only]
    Repository -- No --> Owner{"By its owner, and through a token<br>with personal text if by an agent?"}
    Owner -- Yes --> All[Every Asset]
    Owner -- No --> Public
    All --> Files{"By an agent, without<br>withFiles or forRepository?"}
    Public --> Files
    Files -- Yes --> References["Images and PDFs by reference"]
    Files -- No --> Bytes["Images and PDFs with their bytes"]
```

Which to choose depends on what the file is for:

| Purpose | Export |
| --- | --- |
| Give a journey to someone with another Lapillos | Whole journey, with files |
| Keep a snapshot of your own journey, to restore later | Whole journey, with files |
| Have an agent that can't reach the MCP server edit it, and import it again | Whole journey, with files |
| Store a journey in a repository, as it explains the code now | For a repository |
| Have an agent on this server read it, or copy it here | An agent's own, by reference |

## What an import does

An import makes a new journey, which belongs to whoever imports it, and saves its own copy of each file. Changing or
deleting the original later doesn't touch the copy, nor the other way round. Each Asset comes in public or personal as
the file says, except a Diagram copied from a personal Section, which stays personal unless that Section comes in public.

An image or PDF comes from the first of these that the file has:

1. **`data`**: its bytes. They are taken as given, wherever a `reference` beside them points, and checked as any
   supplied file is.
2. **`reference`**: the server reads the original, if whoever imports may take it. It never fetches from anywhere else.

```mermaid
flowchart TD
    Asset[An image or PDF in the file] --> Data{Has data?}
    Data -- Yes --> Check{A file Lapillos would keep?}
    Check -- Yes --> Copy[Saved as the new journey's own]
    Check -- No --> Refused
    Data -- No --> Read{"May the importer read<br>the journey it names?"}
    Read -- No --> Refused["Nothing is imported,<br>and the answer names each problem"]
    Read -- Yes --> Take{"Is the Asset public, or the importer that journey's<br>owner, with personal text if through an agent?"}
    Take -- No --> Refused
    Take -- Yes --> Same{"Is the original there,<br>with the same size and sha256?"}
    Same -- No --> Refused
    Same -- Yes --> Copy
```

A Diagram and a map have neither: each is taken from its text or its place, checked as one supplied here is. The link that
opens a map is built by the server that shows it, so a file holds none, and works on any server.

It is all or nothing: one file that can't be read, and nothing is imported. The answer lists every such Asset at once.

## Scenarios

Ada owns the journey Lava, which has three Assets: a public Diagram, a public PDF named Field notes, and a personal
photo named Night flow. She has shared Lava with everyone to read, so Bea can open it. Kai runs a Lapillos of his own.

### Ada's agent copies Lava on the same server

Her agent's token includes personal text. It exports Lava, with both files by reference, changes a few Sections and
imports the result.

```mermaid
sequenceDiagram
    participant Agent as Ada's agent
    participant Lapillos
    Agent->>Lapillos: export_journey
    Lapillos-->>Agent: Diagram whole, PDF and photo by reference
    Agent->>Lapillos: import_journey
    Lapillos->>Lapillos: Reads both files from Lava and saves copies
    Lapillos-->>Agent: A new journey with all three Assets
    Note over Lapillos: Ada deletes the PDF from Lava.<br>The copy keeps its own.
```

### Bea imports Ada's agent's file

The file names both files by reference. Bea may read Lava, and Field notes is public, so its reference works for her. Night
flow is personal. Bea can see it in the app, but it isn't hers to copy, so the import is refused and names Night flow.
Bea's own export of Lava, from the app or her agent, leaves Night flow out and imports without trouble.

### Kai imports it on his own server

His server doesn't have Lava, so neither reference leads anywhere. Nothing is imported, and the answer names both Assets.
The same happens to someone on Ada's server who may not open Lava.

What works is a file with the bytes inside: Ada's **Export journey**, or her agent's `export_journey` with `withFiles`. It
holds Night flow too, as it is Ada's own export. For a file without it, she can use **Export for a repository**.

### The original has gone

Ada exported Lava by reference last week, and has since deleted Field notes. The import is refused and names it. So it is
when the original's bytes aren't those the reference describes, or the server can't read its file. All three are
answered alike.

A file with the bytes inside doesn't depend on the original, which is why a snapshot to restore later needs one.

### An agent without the MCP server edits it

Ada gives her **Export journey** file to an agent that can't connect. It edits the text and leaves each Asset's `data` as
it is. To add an image it puts the bytes in a new Asset's `data`. Ada imports the file in the app as a new journey.

### Lava goes in a repository

Ada, or her agent with `forRepository`, exports Lava for a repository and commits it as `lava.lapillos.json`. It holds the
Diagram and Field notes with its bytes, but not Night flow, no personal text and no reader's name. Exported again
unchanged, it is the same file, so a commit shows only real changes. Kai clones the repository and imports the file, on
his own server, with nothing to fetch from Ada's.

## Where the rules are in the code

- Which Assets an export holds: `JourneyExport.FindAsync`.
- What an import takes from `data` and from a reference: `JourneyImport.AssetFrom` and `JourneyImport.ReadReferencedAsync`.
- What a public link shows: `AssetEndpoints.PublicAsync`.
- Which kinds have a file, and which are whole in themselves: `AssetKinds`.
- What an agent sees: `AgentAssetTools`.
