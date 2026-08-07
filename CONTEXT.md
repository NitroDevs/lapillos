# Concept Explorer

A local, single-user app for exploring topics by generating AI content for a concept and
branching into related topics, building a navigable tree of everything explored.

## Language

**Knowledge Journey**:
An independent exploration session, named after its starting concept. Contains exactly one
Concept Tree and is either Active or Archived.
_Avoid_: Session, project, exploration (as a noun)

**Concept**:
A topic node within a Knowledge Journey's tree. The same topic name explored from two different
parents is always two independent Concepts — no sharing or deduplication.
_Avoid_: Node (unless specifically talking about tree rendering), topic (use Concept unless
specifically referring to a Related Topic before it's explored)

**Exploration Status**:
A Concept's place in its content lifecycle: Unexplored (no content yet) → Loading (generation in
progress) → Reading (content generated and displayed). A Concept only reaches Reading once its
content has fully generated; a failed generation resets it to Unexplored.
_Avoid_: State (use Status)

**Related Topic**:
A Concept name suggested by the AI from a parent Concept's content, appearing as an Unexplored
child node until selected. Becomes an ordinary Concept once the user explores it.

**Connection**:
The parent → child link between two Concepts in a Journey's tree, representing the path taken to
explore from one to the other. A Journey's Concepts always form a pure tree — no DAGs, no shared
nodes.

**Asset**:
An AI-suggested public URL (image, audio, video, or PDF) associated with a Concept, displayed
inline. The app never downloads or stores the underlying file — only the URL and metadata
(type, retrieval date, accessed status, reason it was included).

**Source**:
The origin of a Concept's content or an Asset: either a URL (web-retrieved) or the literal value
`Model` (AI-generated, no external URL).
