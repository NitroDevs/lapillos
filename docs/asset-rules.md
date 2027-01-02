# Who sees, copies, exports and imports a journey and its Assets

A Knowledge Journey is private or public, and everything in it goes as far as it does: its text, its quotes, its dates and
its [Assets](using-the-app.md#assets). Nothing inside one is hidden from somebody who may open it
([ADR 0045](adr/0045-a-journey-is-private-or-public.md)). The app and the [MCP server](mcp-server.md) are two ways into
the same journeys, so the same rules hold in both.

## Who sees it

| Who | What they see |
| --- | --- |
| Its owner, and People it is shared with | All of it |
| An agent, through a token of one of those People | The same as that Person |
| Anyone with its public link | All of its text, quotes and dates, and the Assets that what is shown there uses |
| Anyone else | Nothing. It is answered as one that doesn't exist |

On a public link an Asset is there when it is linked with a Concept the link shows, or is a PDF that the text shown
quotes. Its file can be downloaded, a PDF in full, with whatever the file says about itself. A map can give away an exact
address, such as someone's home. Topics nobody has explored aren't shown, but for
[a Bridge's stones](sign-in-and-sharing.md#the-public-preview), and nor is an Asset that only they have.

What a public link never says, whoever's journey it is: its owner, who supplied or read what, Chats, costs and earlier
Versions. [The Public preview](sign-in-and-sharing.md#the-public-preview) lists what it does show.

What is added to a journey with a public link shows on it at once, whoever adds it. The app says so beside the choice of a
file, a place or a PDF to answer from.

## Which export holds it

| Export | In the app | Through MCP | Assets it holds | Images and PDFs |
| --- | --- | --- | --- | --- |
| Whole journey | **Export journey** | `export_journey` with `withFiles` | All | Their bytes, in `data` |
| For a repository | **Export for a repository** | `export_journey` with `forRepository` | All | Their bytes, in `data` |
| For an agent at work here | | `export_journey` | All | A `reference` to where each is kept |

- **Only the journey's owner exports it,** in the app or through an agent of theirs. Anyone else is refused with `ownerOnly`.
- A file for a repository holds all the text and files too. It leaves out who read the journey and where they were.
- A Diagram is its Mermaid text, and a map its place or coordinates, so every export holds one whole.
- The first two are the same file from the app and from an agent: only `exportedAt` differs, and in a repository's file
  nothing does.
- A `reference` works only on the server it came from, and only while the original is there and unchanged. It keeps the
  answer small, for an agent that reads and edits on this server.
- A journey holds at most 12 MB of Assets, about 16 MB in base64, so a file with them inside fits the 20 MB an import takes
  unless the journey's text is several megabytes too. `export_journey` refuses a larger one with `exportTooLarge`.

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
deleting the original later doesn't touch the copy, nor the other way round. It is private until its new owner shares it.

A file from before version 48 may mark parts of it personal. They are imported as the rest is, and the answer says how many
there were, in `partsOncePersonal`, as everyone the journey is shared with will see them. A file that says it is of version 48, and
still marks one, is refused, with where.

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
    Read -- Yes --> Same{"Is the original there,<br>with the same size and sha256?"}
    Same -- No --> Refused
    Same -- Yes --> Copy
```

A Diagram and a map have neither: each is taken from its text or its place, checked as one supplied here is. The link that
opens a map is built by the server that shows it, so a file holds none, and works on any server.

It is all or nothing: one file that can't be read, and nothing is imported. The answer lists every such Asset at once.

## Scenarios

Ada owns the journey Lava, which has three Assets: a Diagram, a PDF named Field notes, and a photo named Night flow. She
has shared Lava with everyone to read, so Bea can open it. Kai runs a Lapillos of their own.

### Ada's agent copies Lava on the same server

It exports Lava, with both files by reference, changes a few Sections and imports the result.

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

The file names both files by reference. Bea may read Lava, so both references work for them, and the import makes a journey
of Bea's own. Bea can't export Lava, as it is Ada's: the file has to come from Ada.

### Kai imports it on their own server

Their server doesn't have Lava, so neither reference leads anywhere. Nothing is imported, and the answer names both Assets.
The same happens to someone on Ada's server who may not open Lava.

What works is a file with the bytes inside: Ada's **Export journey**, or her agent's `export_journey` with `withFiles`.
To leave Night flow out, she imports the file herself, deletes the photo from the copy, and exports that.

### The original has gone

Ada exported Lava by reference last week, and has since deleted Field notes. The import is refused and names it. So it is
when the original's bytes aren't those the reference describes, or the server can't read its file. All three are
answered alike.

A file with the bytes inside doesn't depend on the original, which is why a snapshot to restore later needs one.

### An agent without the MCP server edits it

Ada gives her **Export journey** file to an agent that can't connect. It edits the text and leaves each Asset's `data` as
it is. To add an image it puts the bytes in a new Asset's `data`. Ada imports the file in the app as a new journey.

### Lava goes in a repository

Ada, or her agent with `forRepository`, exports Lava for a repository and commits it as `lava.lapillos.json`. It holds all
three Assets, with the bytes of both files, and no reader's name. Everyone who can read the repository can read it.
Exported again unchanged, it is the same file, so a commit shows only real changes. Kai clones the repository and imports
the file, on their own server, with nothing to fetch from Ada's.

## Where the rules are in the code

- What an export holds: `JourneyExport.FindAsync`.
- What an import takes from `data` and from a reference: `JourneyImport.AssetFrom` and `JourneyImport.ReadReferencedAsync`.
- What a public link shows: `AssetEndpoints.BesideAsync`.
- Which kinds have a file, and which are whole in themselves: `AssetKinds`.
- What an agent sees: `AgentAssetTools`.
