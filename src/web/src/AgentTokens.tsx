import { useEffect, useState } from "react";
import {
  ConceptError,
  fetchAgentTokens,
  fetchMcpStatus,
  makeAgentToken,
  revokeAgentToken,
  type AgentTokenView,
  type McpStatus,
} from "./ai";
import { ago } from "./shelf";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/** How long a new token may work, in days, as the server takes it. */
const DAYS = [7, 30, 90, 180, 365];

const dayOf = (date: string) =>
  new Date(date).toLocaleDateString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
  });

/** The line that connects Claude Code to this app with a token. */
const connectCommand = (token: string) =>
  `claude mcp add --transport http lapillos ${location.origin}/mcp --header "Authorization: Bearer ${token}"`;

/**
 * The Person's agent tokens: an agent such as Claude Code reads their journeys over MCP with one, as them, and writes
 * to them with a write token where the server allows it. Shown only while the server has its MCP server on.
 */
export function AgentTokens() {
  const [mcp, setMcp] = useState<McpStatus | null>(null);
  const [tokens, setTokens] = useState<AgentTokenView[] | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [making, setMaking] = useState(false);
  /** The token just made, shown this once. */
  const [made, setMade] = useState<(AgentTokenView & { token: string }) | null>(
    null,
  );

  useEffect(() => {
    fetchMcpStatus().then(
      (status) => {
        setMcp(status);
        if (status.enabled)
          fetchAgentTokens().then(setTokens, (e) => setProblem(messageOf(e)));
      },
      () => setMcp({ enabled: false, write: false, sources: false }),
    );
  }, []);

  if (!mcp?.enabled) return null;

  return (
    <section aria-labelledby="you-agents">
      <h3 id="you-agents">Agent tokens</h3>
      <p className="models-note">
        An agent such as Claude Code reads your journeys with a token, as you
        {mcp.write ? ", and with a write token, adds to them" : ""}.
        {mcp.sources
          ? " It can also search the Sources this app holds, such as a Zotero library, Plex or folders of code, and cite what it finds."
          : ""}{" "}
        What it writes is marked with the token’s name.
      </p>
      {made && <MadeToken made={made} onDone={() => setMade(null)} />}
      {tokens
        ? tokens.length > 0 && (
            <ul className="you-sessions">
              {tokens.map((t) => (
                <TokenRow
                  key={t.id}
                  token={t}
                  onRevoked={() =>
                    setTokens(
                      (all) => all?.filter((x) => x.id !== t.id) ?? null,
                    )
                  }
                />
              ))}
            </ul>
          )
        : !problem && <p className="models-loading">Looking…</p>}
      {problem && <p role="alert">{problem}</p>}
      {making ? (
        <MakeToken
          canWrite={mcp.write}
          searchesSources={mcp.sources ?? false}
          onMade={(token) => {
            setMade(token);
            setTokens((all) => [...(all ?? []), token]);
            setMaking(false);
          }}
          onCancel={() => setMaking(false)}
        />
      ) : (
        !made && (
          <button className="quiet" onClick={() => setMaking(true)}>
            Make a token
          </button>
        )
      )}
    </section>
  );
}

function MakeToken({
  canWrite,
  searchesSources,
  onMade,
  onCancel,
}: {
  canWrite: boolean;
  searchesSources: boolean;
  onMade: (token: AgentTokenView & { token: string }) => void;
  onCancel: () => void;
}) {
  const [name, setName] = useState("");
  const [access, setAccess] = useState<"read" | "write">("read");
  const [days, setDays] = useState(90);
  const [includesPersonal, setIncludesPersonal] = useState(false);
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);

  return (
    <form
      className="agent-token-form"
      aria-label="Make an agent token"
      onSubmit={(e) => {
        e.preventDefault();
        setSaving(true);
        setProblem(null);
        makeAgentToken({ name, access, days, includesPersonal }).then(
          onMade,
          (error) => {
            setProblem(messageOf(error));
            setSaving(false);
          },
        );
      }}
    >
      <label>
        <span>Name</span>
        <small>
          The agent’s, such as Claude Code. It marks what it writes.
        </small>
        <input
          value={name}
          onChange={(e) => setName(e.target.value)}
          maxLength={100}
          required
          autoFocus
        />
      </label>
      <fieldset>
        <legend>It may</legend>
        <label>
          <input
            type="radio"
            name="agent-access"
            checked={access === "read"}
            onChange={() => setAccess("read")}
          />
          Read
        </label>
        <label>
          <input
            type="radio"
            name="agent-access"
            checked={access === "write"}
            disabled={!canWrite}
            onChange={() => setAccess("write")}
          />
          Read and write
          {!canWrite && <small> (this server doesn’t let agents write)</small>}
        </label>
      </fieldset>
      <label>
        <span>Works for</span>
        <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
          {DAYS.map((d) => (
            <option key={d} value={d}>
              {d} days
            </option>
          ))}
        </select>
      </label>
      <label className="agent-token-personal">
        <input
          type="checkbox"
          checked={includesPersonal}
          onChange={(e) => setIncludesPersonal(e.target.checked)}
        />
        <span>
          Include personal text
          <small>
            Text from your own Sources, such as your Zotero library, and what
            you marked personal. Without it, the agent reads your journeys as a
            public link shows them.
            {searchesSources &&
              " Also lets the agent search your own Sources, such as Zotero or Plex, as you may use them here."}
          </small>
        </span>
      </label>
      {problem && <p role="alert">{problem}</p>}
      <div className="people-buttons">
        <button type="button" className="quiet" onClick={onCancel}>
          Cancel
        </button>
        <button disabled={saving || !name.trim()}>
          {saving ? "Making…" : "Make the token"}
        </button>
      </div>
    </form>
  );
}

/** A token just made: the one time it can be seen and copied. */
function MadeToken({
  made,
  onDone,
}: {
  made: AgentTokenView & { token: string };
  onDone: () => void;
}) {
  const [copied, setCopied] = useState<"token" | "command" | null>(null);
  const copy = (what: "token" | "command", text: string) =>
    navigator.clipboard.writeText(text).then(
      () => setCopied(what),
      () => setCopied(null),
    );
  const command = connectCommand(made.token);
  return (
    <div className="agent-token-made" role="status">
      <p>
        <strong>{made.name}</strong>’s token. Copy it now: it won’t be shown
        again.
      </p>
      <div className="agent-token-copy">
        <input
          readOnly
          value={made.token}
          aria-label="The token"
          onFocus={(e) => e.target.select()}
        />
        <button
          className="quiet"
          onClick={() => void copy("token", made.token)}
        >
          {copied === "token" ? "Copied" : "Copy"}
        </button>
      </div>
      <p className="models-note">To connect Claude Code, run:</p>
      <div className="agent-token-copy">
        <code aria-label="The command">{command}</code>
        <button className="quiet" onClick={() => void copy("command", command)}>
          {copied === "command" ? "Copied" : "Copy"}
        </button>
      </div>
      <button className="quiet" onClick={onDone}>
        I’ve copied it
      </button>
    </div>
  );
}

function TokenRow({
  token,
  onRevoked,
}: {
  token: AgentTokenView;
  onRevoked: () => void;
}) {
  const [revoking, setRevoking] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const expired = Date.parse(token.expiresAt) < Date.now();
  return (
    <li>
      <div>
        <strong>{token.name}</strong>
        <small>
          {token.access === "write" ? "Reads and writes" : "Reads"}
          {token.includesPersonal ? ", with personal text" : ""}
          {expired
            ? `, stopped working on ${dayOf(token.expiresAt)}`
            : `, works until ${dayOf(token.expiresAt)}`}
          {token.lastUsedAt
            ? `, last used ${ago(token.lastUsedAt)}`
            : ", not used yet"}
        </small>
      </div>
      {!revoking && (
        <button className="quiet" onClick={() => setRevoking(true)}>
          Revoke
        </button>
      )}
      {revoking && (
        <div
          className="people-confirm"
          role="group"
          aria-label={`Revoke ${token.name}`}
        >
          <p>
            Revoke {token.name}? The agent using it can’t read or write here any
            more.
          </p>
          <div className="people-buttons">
            <button className="quiet" onClick={() => setRevoking(false)}>
              Keep
            </button>
            <button
              className="danger"
              onClick={() =>
                revokeAgentToken(token.id).then(onRevoked, (e) =>
                  setProblem(messageOf(e)),
                )
              }
            >
              Revoke
            </button>
          </div>
        </div>
      )}
      {problem && <p role="alert">{problem}</p>}
    </li>
  );
}
