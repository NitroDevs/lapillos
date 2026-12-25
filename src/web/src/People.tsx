import { CloseButton } from "./CloseButton";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  changePerson,
  ConceptError,
  copySignInLink,
  fetchInvites,
  fetchPeople,
  makeInvite,
  newInviteLink,
  removePerson,
  deletePrivateJourneys,
  removePersonPasskeys,
  revokePersonAgentTokens,
  revokeInvite,
  signPersonOut,
  type EmailNotSent,
  type Invite,
  type MadeInvite,
  type PersonListed,
  type Role,
} from "./ai";
import { ago } from "./shelf";
import { money, type CostView } from "./spending";
import { useSignedIn } from "./SignIn";

// The admin's People and invites: who can use this Lapillos, and the links that let someone new in. See
// docs/sign-in-and-sharing.md.

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

const until = (date: string) =>
  new Date(date).toLocaleString("en", {
    day: "numeric",
    month: "long",
    hour: "numeric",
    minute: "2-digit",
  });

const roleName = (role: Role) => (role === "admin" ? "Admin" : "Reader");

/** Why the server didn't email a link it was asked to. */
const notSentWhy: Record<EmailNotSent, string> = {
  noEmail: "This Lapillos can't send email, so it wasn't emailed.",
  tooManyEmails:
    "Lapillos has sent all the emails it may today, so it wasn't emailed.",
  sendFailed:
    "The mail server didn't take it, so it wasn't emailed. The server's log says why.",
};

/** What became of a link that was to be emailed, said above the link to copy. */
function Emailed({ made, to }: { made: MadeInvite; to: string | null }) {
  if (made.sent) return <p role="status">Emailed to {to}.</p>;
  if (made.notSent) return <p role="alert">{notSentWhy[made.notSent]}</p>;
  return null;
}

/** How many days a new invite works, unless the admin chooses otherwise. The server's own default is in its settings. */
const INVITE_DAYS = 7;

/** A link shown this once, to copy and send. */
function CopyLink({
  link,
  children,
}: {
  link: string;
  children: React.ReactNode;
}) {
  const [copied, setCopied] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
    } catch {
      // Without the clipboard, as over plain HTTP, the link is selected for copying by hand.
      input.current?.select();
    }
  };
  return (
    <div className="people-link">
      <div className="people-link-row">
        <input
          ref={input}
          readOnly
          value={link}
          aria-label="Link"
          onFocus={(e) => e.target.select()}
        />
        <button type="button" onClick={() => void copy()}>
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
      <p className="models-note">{children}</p>
    </div>
  );
}

/** The People of this Lapillos, and its invites, for admins. */
export function People({ onClose }: { onClose: () => void }) {
  const signedIn = useSignedIn()!;
  const me = signedIn.person;
  const mode = signedIn.status.mode;
  const dialog = useRef<HTMLDialogElement>(null);
  const [people, setPeople] = useState<PersonListed[] | null>(null);
  const [invites, setInvites] = useState<Invite[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  const load = useCallback(async () => {
    try {
      const [p, i] = await Promise.all([fetchPeople(), fetchInvites()]);
      setPeople(p);
      setInvites(i);
    } catch (e) {
      setError(messageOf(e));
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  const current = people?.filter((p) => !p.removed) ?? [];
  const admins = current.filter((p) => p.role === "admin").length;
  const removed = people?.filter((p) => p.removed) ?? [];

  return (
    <dialog
      ref={dialog}
      className="models people"
      aria-labelledby="people-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="people-title">People</h2>
        <CloseButton onClose={onClose} />
      </header>
      <p>
        Who can use this Lapillos. Admins choose its AI models and settings, and
        invite others; readers make and read their own journeys.
      </p>
      {error && <p role="alert">{error}</p>}

      <section aria-labelledby="people-invite">
        <h3 id="people-invite">Invite someone</h3>
        <NewInvite
          onMade={() => void load()}
          access={mode === "access"}
          emailLinks={signedIn.status.emailLinks}
        />
      </section>

      <section aria-labelledby="people-list">
        <h3 id="people-list">Everyone</h3>
        {people ? (
          <ul className="people-list">
            {current.map((p) => (
              <PersonRow
                key={p.id}
                person={p}
                isMe={p.id === me.id}
                lastAdmin={p.role === "admin" && admins === 1}
                links={mode === "links"}
                onChanged={load}
              />
            ))}
          </ul>
        ) : (
          !error && <p className="models-loading">Looking…</p>
        )}
        {removed.length > 0 && (
          <details className="people-removed">
            <summary>Removed ({removed.length})</summary>
            <ul className="people-list">
              {removed.map((p) => (
                <RemovedRow key={p.id} person={p} onChanged={load} />
              ))}
            </ul>
          </details>
        )}
      </section>

      {invites && invites.length > 0 && (
        <section aria-labelledby="people-invites">
          <h3 id="people-invites">Invites</h3>
          <ul className="people-list">
            {invites.map((i) => (
              <InviteRow
                key={i.id}
                invite={i}
                emailLinks={signedIn.status.emailLinks}
                onChanged={load}
              />
            ))}
          </ul>
        </section>
      )}
    </dialog>
  );
}

const journeysOf = (p: PersonListed) =>
  p.journeys === 1 ? "1 journey" : `${p.journeys} journeys`;

const passkeysOf = (count: number) =>
  count === 1 ? "1 passkey" : `${count} passkeys`;

const agentTokensOf = (count: number) =>
  count === 1 ? "1 agent token" : `${count} agent tokens`;

const privateOf = (count: number) =>
  count === 1 ? "1 private journey" : `${count} private journeys`;

/** Someone removed: their private journeys can be deleted, as nobody else can read them. Their shared ones stay. */
function RemovedRow({
  person,
  onChanged,
}: {
  person: PersonListed;
  onChanged: () => Promise<void>;
}) {
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const count = person.privateJourneys ?? 0;
  return (
    <li>
      <div className="people-who">
        <strong>{person.name}</strong>
        <small>
          {[
            person.email,
            person.removedAt && `removed ${ago(person.removedAt)}`,
            journeysOf(person),
            count > 0 && `${count} private`,
          ]
            .filter(Boolean)
            .join(" · ")}
        </small>
      </div>
      {count > 0 && !asking && (
        <div className="people-buttons">
          <button className="quiet" onClick={() => setAsking(true)}>
            Delete their private journeys
          </button>
        </div>
      )}
      {asking && (
        <div
          className="people-confirm"
          role="group"
          aria-label={`Delete ${person.name}'s private journeys`}
        >
          <p>
            Delete {person.name}’s {privateOf(count)} for good? Nobody else can
            read them, and this can’t be undone. Journeys they shared stay.
          </p>
          <div className="people-buttons">
            <button
              className="quiet"
              disabled={busy}
              onClick={() => setAsking(false)}
            >
              Keep them
            </button>
            <button
              className="danger"
              disabled={busy}
              onClick={async () => {
                setBusy(true);
                setProblem(null);
                try {
                  const deleted = await deletePrivateJourneys(person.id);
                  setNote(`Deleted ${privateOf(deleted)}.`);
                  setAsking(false);
                  await onChanged();
                } catch (e) {
                  setProblem(messageOf(e));
                } finally {
                  setBusy(false);
                }
              }}
            >
              {busy ? "Deleting…" : `Delete ${privateOf(count)}`}
            </button>
          </div>
        </div>
      )}
      {problem && <p role="alert">{problem}</p>}
      {note && (
        <p className="models-note" role="status">
          {note}
        </p>
      )}
    </li>
  );
}

/** Makes an invite, and shows its link the one time it can be. */
function NewInvite({
  onMade,
  access,
  emailLinks,
}: {
  onMade: () => void;
  access: boolean;
  /** Whether the server can email the invite. */
  emailLinks: boolean;
}) {
  const [role, setRole] = useState<Role>("reader");
  const [note, setNote] = useState("");
  const [email, setEmail] = useState("");
  const [days, setDays] = useState(INVITE_DAYS);
  const [send, setSend] = useState(true);
  const [made, setMade] = useState<{
    answer: MadeInvite;
    who: string;
    to: string | null;
  } | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [making, setMaking] = useState(false);

  const make = async (e: React.FormEvent) => {
    e.preventDefault();
    setMaking(true);
    setProblem(null);
    try {
      const sending = emailLinks && send && email.trim() !== "";
      const answer = await makeInvite({
        role,
        note,
        email,
        days,
        ...(sending && { send: true }),
      });
      setMade({
        answer,
        who: note.trim() || email.trim(),
        to: sending ? email.trim() : null,
      });
      setNote("");
      setEmail("");
      onMade();
    } catch (error) {
      setProblem(messageOf(error));
    } finally {
      setMaking(false);
    }
  };

  return (
    <>
      <form className="people-new" onSubmit={make}>
        <fieldset className="people-role">
          <legend>As</legend>
          {(["reader", "admin"] as const).map((r) => (
            <label key={r}>
              <input
                type="radio"
                name="invite-role"
                checked={role === r}
                onChange={() => setRole(r)}
              />
              {roleName(r)}
            </label>
          ))}
        </fieldset>
        <label>
          Note
          <input
            value={note}
            onChange={(e) => setNote(e.target.value)}
            maxLength={100}
            placeholder="Who it's for, such as Mum"
          />
        </label>
        <label>
          Email address
          <input
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            maxLength={254}
            placeholder="Optional"
          />
        </label>
        <label className="people-days">
          Works for
          <span>
            <input
              type="number"
              min={1}
              max={30}
              value={days}
              onChange={(e) => setDays(Number(e.target.value))}
              aria-label="Days the invite works"
            />{" "}
            days
          </span>
        </label>
        {emailLinks && (
          <label className="people-send">
            <input
              type="checkbox"
              checked={send}
              disabled={email.trim() === ""}
              onChange={(e) => {
                setSend(e.target.checked);
              }}
            />
            Email it to them
          </label>
        )}
        <button className="primary" disabled={making}>
          {making
            ? emailLinks && send && email.trim() !== ""
              ? "Sending…"
              : "Making…"
            : emailLinks && send && email.trim() !== ""
              ? "Email an invite"
              : "Make an invite link"}
        </button>
      </form>
      <p className="models-note">
        {access
          ? "With an address, only that address can accept it, once Cloudflare Access lets them in."
          : "An address is where their sign-in links will go."}
      </p>
      {problem && <p role="alert">{problem}</p>}
      {made && (
        <>
          <Emailed made={made.answer} to={made.to} />
          <CopyLink link={made.answer.link}>
            {made.answer.sent ? (
              "The same link, to send another way if need be."
            ) : (
              <>
                Send this link{made.who && <> to {made.who}</>} however you
                like.
              </>
            )}{" "}
            It works once, until {until(made.answer.invite.expiresAt)}, and is
            shown only now.
          </CopyLink>
        </>
      )}
    </>
  );
}

function InviteRow({
  invite,
  emailLinks,
  onChanged,
}: {
  invite: Invite;
  emailLinks: boolean;
  onChanged: () => Promise<void>;
}) {
  const [made, setMade] = useState<MadeInvite | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const label =
    invite.note ?? invite.email ?? `${roleName(invite.role)} invite`;
  const state = {
    open: `works until ${until(invite.expiresAt)}`,
    used: invite.usedBy
      ? `used by ${invite.usedBy.name} ${ago(invite.usedAt!)}`
      : `used ${ago(invite.usedAt!)}`,
    expired: `ran out ${ago(invite.expiresAt)}`,
    revoked: "revoked",
  }[invite.state];
  const act = async (what: () => Promise<unknown>) => {
    setProblem(null);
    try {
      await what();
      await onChanged();
    } catch (e) {
      setProblem(messageOf(e));
    }
  };

  return (
    <li data-state={invite.state}>
      <div className="people-row">
        <div className="people-who">
          <strong>{label}</strong>
          <small>
            {[
              roleName(invite.role),
              invite.note && invite.email,
              state,
              invite.createdBy && `from ${invite.createdBy.name}`,
            ]
              .filter(Boolean)
              .join(" · ")}
          </small>
        </div>
        {invite.state === "open" && (
          <div className="people-buttons">
            {emailLinks && invite.email && (
              <button
                className="quiet"
                data-tip={`Emails a new link to ${invite.email}, and stops the old one working`}
                onClick={() =>
                  void act(async () => {
                    setMade(await newInviteLink(invite.id, true));
                  })
                }
              >
                Email again
              </button>
            )}
            <button
              className="quiet"
              data-tip="Makes a new link, and stops the old one working"
              onClick={() =>
                void act(async () => {
                  setMade(await newInviteLink(invite.id));
                })
              }
            >
              New link
            </button>
            <button
              className="quiet"
              onClick={() => void act(() => revokeInvite(invite.id))}
            >
              Revoke
            </button>
          </div>
        )}
      </div>
      {problem && <p role="alert">{problem}</p>}
      {made && invite.state === "open" && (
        <>
          <Emailed made={made} to={invite.email} />
          <CopyLink link={made.link}>
            The old link no longer works. This one is shown only now.
          </CopyLink>
        </>
      )}
    </li>
  );
}

/** What a Person's requests cost this month, or how many calls there were when none had a price. */
const costThisMonth = (cost: CostView) =>
  cost.unpriced === cost.calls
    ? `${cost.calls} ${cost.calls === 1 ? "call" : "calls"} this month, no price set`
    : `${money(cost.cost)} this month`;

interface PersonRowProps {
  person: PersonListed;
  isMe: boolean;
  /** The only admin left, who can't become a reader or be removed: Lapillos needs an admin. */
  lastAdmin: boolean;
  links: boolean;
  onChanged: () => Promise<void>;
}

const LAST_ADMIN = "Lapillos needs an admin. Make someone else an admin first.";

function PersonRow({
  person,
  isMe,
  lastAdmin,
  links,
  onChanged,
}: PersonRowProps) {
  const { refresh } = useSignedIn()!;
  const [editing, setEditing] = useState(false);
  const [name, setName] = useState(person.name);
  const [email, setEmail] = useState(person.email ?? "");
  const [removing, setRemoving] = useState(false);
  const [removingPasskeys, setRemovingPasskeys] = useState(false);
  const passkeys = person.passkeys ?? 0;
  const [revokingTokens, setRevokingTokens] = useState(false);
  const agentTokens = person.agentTokens ?? 0;
  const [link, setLink] = useState<{ link: string; expiresAt: string } | null>(
    null,
  );
  const [note, setNote] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);

  const act = async (what: () => Promise<unknown>) => {
    setProblem(null);
    setNote(null);
    try {
      await what();
      await onChanged();
    } catch (e) {
      setProblem(messageOf(e));
    }
  };
  // Removing or signing out oneself ends this browser's sign-in too.
  const leaving = () => location.assign("/");

  const facts = [
    person.email &&
      (person.emailConfirmed || !links
        ? person.email
        : `${person.email} (not confirmed)`),
    links &&
      (person.lastSeenAt
        ? `last here ${ago(person.lastSeenAt)}`
        : "not signed in"),
    links && person.sessions > 1 && `${person.sessions} browsers`,
    passkeys > 0 && passkeysOf(passkeys),
    agentTokens > 0 && agentTokensOf(agentTokens),
    journeysOf(person),
    person.costThisMonth.calls > 0 && costThisMonth(person.costThisMonth),
  ].filter(Boolean);

  return (
    <li>
      <div className="people-row">
        <div className="people-who">
          <strong>
            {person.name}
            {isMe && " (you)"}
          </strong>
          <small>{facts.join(" · ")}</small>
        </div>
        <select
          aria-label={`${person.name}'s role`}
          value={person.role}
          disabled={lastAdmin}
          data-tip={lastAdmin ? LAST_ADMIN : undefined}
          onChange={(e) => {
            const role = e.target.value as Role;
            void act(async () => {
              await changePerson(person.id, { role });
              // A reader now: the admin's choices go.
              if (isMe && role === "reader") location.reload();
            });
          }}
        >
          <option value="reader">Reader</option>
          <option value="admin">Admin</option>
        </select>
      </div>
      <div className="people-buttons">
        <button
          className="quiet"
          onClick={() => setEditing(!editing)}
          aria-expanded={editing}
        >
          Change name or address
        </button>
        {links && !isMe && (
          <button
            className="quiet"
            data-tip="A link that signs them in once, for 24 hours"
            onClick={() =>
              void act(async () => setLink(await copySignInLink(person.id)))
            }
          >
            Sign-in link
          </button>
        )}
        {links && person.sessions > 0 && (
          <button
            className="quiet"
            onClick={() =>
              void act(async () => {
                await signPersonOut(person.id);
                if (isMe) leaving();
                else setNote(`${person.name} is signed out everywhere.`);
              })
            }
          >
            Sign out everywhere
          </button>
        )}
        {passkeys > 0 && (
          <button
            className="quiet"
            onClick={() => setRemovingPasskeys(true)}
            aria-expanded={removingPasskeys}
          >
            Remove {isMe ? "your" : "their"} passkeys
          </button>
        )}
        {agentTokens > 0 && (
          <button
            className="quiet"
            onClick={() => setRevokingTokens(true)}
            aria-expanded={revokingTokens}
          >
            Revoke {isMe ? "your" : "their"} agent tokens
          </button>
        )}
        <button
          className="quiet danger"
          disabled={lastAdmin}
          data-tip={lastAdmin ? LAST_ADMIN : undefined}
          onClick={() => setRemoving(true)}
        >
          Remove
        </button>
      </div>
      {removingPasskeys && (
        <div
          className="people-confirm"
          role="group"
          aria-label={`Remove ${person.name}'s passkeys`}
        >
          <p>
            Remove {isMe ? "your" : `${person.name}’s`} {passkeysOf(passkeys)}?{" "}
            {isMe ? "You" : "They"}’ll sign in by link until{" "}
            {isMe ? "you add" : "they add"} another. Sessions signed in now
            stay.
          </p>
          <div className="people-buttons">
            <button
              className="quiet"
              onClick={() => setRemovingPasskeys(false)}
            >
              Keep
            </button>
            <button
              className="danger"
              onClick={() =>
                void act(async () => {
                  const deleted = await removePersonPasskeys(person.id);
                  setRemovingPasskeys(false);
                  setNote(`Removed ${passkeysOf(deleted)}.`);
                })
              }
            >
              Remove {passkeysOf(passkeys)}
            </button>
          </div>
        </div>
      )}
      {revokingTokens && (
        <div
          className="people-confirm"
          role="group"
          aria-label={`Revoke ${person.name}'s agent tokens`}
        >
          <p>
            Revoke {isMe ? "your" : `${person.name}’s`}{" "}
            {agentTokensOf(agentTokens)}? The agents using{" "}
            {agentTokens === 1 ? "it" : "them"} can't read or write here any
            more, until {isMe ? "you make" : "they make"} new ones.
          </p>
          <div className="people-buttons">
            <button className="quiet" onClick={() => setRevokingTokens(false)}>
              Keep
            </button>
            <button
              className="danger"
              onClick={() =>
                void act(async () => {
                  const deleted = await revokePersonAgentTokens(person.id);
                  setRevokingTokens(false);
                  setNote(`Revoked ${agentTokensOf(deleted)}.`);
                })
              }
            >
              Revoke {agentTokensOf(agentTokens)}
            </button>
          </div>
        </div>
      )}
      {lastAdmin && (
        <p className="models-note">
          {isMe ? "You're" : `${person.name} is`} the only admin. Lapillos needs
          one, so make someone else an admin before changing this.
        </p>
      )}
      {editing && (
        <form
          className="people-edit"
          onSubmit={(e) => {
            e.preventDefault();
            void act(async () => {
              await changePerson(person.id, {
                name: name.trim() !== person.name ? name : undefined,
                email:
                  email.trim() && email.trim() !== person.email
                    ? email
                    : undefined,
              });
              setEditing(false);
              if (isMe) await refresh();
            });
          }}
        >
          <label>
            Name
            <input
              value={name}
              onChange={(e) => setName(e.target.value)}
              maxLength={100}
              required
            />
          </label>
          <label>
            Email address
            <input
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              maxLength={254}
            />
          </label>
          <button>Save</button>
        </form>
      )}
      {removing && (
        <div
          className="people-confirm"
          role="group"
          aria-label={`Remove ${person.name}`}
        >
          <p>
            {isMe ? "Remove yourself? " : `Remove ${person.name}? `}
            {isMe
              ? "You'll be signed out, and can't sign in again."
              : "They're signed out, and can't sign in again."}{" "}
            Their journeys stay.
          </p>
          <div className="people-buttons">
            <button className="quiet" onClick={() => setRemoving(false)}>
              Keep
            </button>
            <button
              className="danger"
              onClick={() =>
                void act(async () => {
                  await removePerson(person.id);
                  if (isMe) leaving();
                  setRemoving(false);
                })
              }
            >
              Remove
            </button>
          </div>
        </div>
      )}
      {problem && <p role="alert">{problem}</p>}
      {note && <p className="models-note">{note}</p>}
      {link && (
        <CopyLink link={link.link}>
          Send this to {person.name}. It signs them in once, until{" "}
          {until(link.expiresAt)}, and is shown only now.
        </CopyLink>
      )}
    </li>
  );
}
