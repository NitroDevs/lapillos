# Sources are classes in the server, behind one interface, with MCP as one way to build one

Accepted, 13 December 2026.

Every Source implements `ISource` in `src/Lapillos/Sources.cs`, with a manifest that says what it is: its id, what it
gives the model, the hosts its links and media may be on, whether its text is public or the reader's own, and its time
limit. Sources are compiled into Lapillos. A Source that reads another service through MCP, as Kentico's documentation
does, is still one of these classes: the server is the MCP client, calls only the tools that Source names, and checks
every result as it checks any other Source.

- The contract stays ours. Every MCP server's search tool returns different text, so each would still need its own
  mapping onto Passages, and its own checks.
- Nothing runs with the server's keys and database that isn't this repository's code. .NET has no sandbox for loaded
  assemblies, so a plugin loaded at runtime would.
- The runtime image stays `aspnet` only. Local MCP servers over stdio would need Node or Python in it, pinned under the
  package rules.
- A Source never sends the browser code. It says what each Passage is (`Presentation`: prose, code, a record, an
  image) and the web app draws the kinds it knows. MCP Apps, which ship HTML and scripts to render in a frame, are
  ignored.

## Considered

- **Assemblies loaded at runtime**: lets anyone write a Source, which one person's app doesn't need, at the cost of
  full trust in each.
- **MCP for every Source**: one transport, but not one meaning, and Wikipedia and Zotero would have to sit behind
  servers of their own.
- **A protocol of our own over HTTP**: isolated, but it invents what MCP already is, with nobody else speaking it.

## Consequences

- Adding a Source is a change to this repository, with tests against a scripted or fake service.
- A remote MCP server can change its answers without notice. Its Source records the Source as unreachable when a result
  can't be read, and the log says why.
- Text from the reader's own Sources (Zotero, a local folder) goes to the AI provider and into the database and its
  copies. Each manifest says so, and the reader decides at export whether that text goes in the file.
