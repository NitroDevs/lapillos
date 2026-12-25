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
import { ConfirmHere } from "./ConfirmHere";
import { Dots, Menu, type MenuItem } from "./Menu";
import { PageHead } from "./PageHead";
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
    <div className="notice good">
      <div className="copy-row">
        <input
          ref={input}
          readOnly
          value={link}
          aria-label="Link"
          onFocus={(e) => e.target.select()}
        />
        <button
          type="button"
          className="button small"
          onClick={() => void copy()}
        >
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
      <p>{children}</p>
    </div>
  );
}

/** The People of this Lapillos, and its invites, for admins. */
export function People() {
  const signedIn = useSignedIn()!;
  const me = signedIn.person;
  const mode = signedIn.status.mode;
  const [inviting, setInviting] = useState(false);
  const [people, setPeople] = useState<PersonListed[] | null>(null);
  const [invites, setInvites] = useState<Invite[] | null>(null);
  const [error, setError] = useState<string | null>(null);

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
    <>
      <PageHead
        title="People"
        action={
          !inviting && (
            <button
              className="button primary"
              onClick={() => setInviting(true)}
            >
              Invite someone…
            </button>
          )
        }
      >
        Who can use this Lapillos. Admins choose its AI models and settings, and
        invite others; readers make and read their own journeys.
      </PageHead>
      {error && (
        <p className="notice problem" role="alert">
          {error}
        </p>
      )}
      {inviting && (
        <section className="sheet" aria-labelledby="people-invite">
          <h2 id="people-invite">Invite someone</h2>
          <NewInvite
            onMade={() => void load()}
            onClose={() => setInviting(false)}
            access={mode === "access"}
            emailLinks={signedIn.status.emailLinks}
          />
        </section>
      )}

      <section className="sheet" aria-labelledby="people-list">
        <h2 id="people-list">Everyone</h2>
        {people ? (
          <ul className="rows">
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
          !error && <p className="hint">Loading…</p>
        )}
      </section>

      {invites && invites.length > 0 && (
        <section className="sheet" aria-labelledby="people-invites">
          <h2 id="people-invites">Invites</h2>
          <ul className="rows">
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

      {removed.length > 0 && (
        <section className="sheet" aria-labelledby="people-removed">
          <h2 id="people-removed">Removed</h2>
          <ul className="rows">
            {removed.map((p) => (
              <RemovedRow key={p.id} person={p} onChanged={load} />
            ))}
          </ul>
        </section>
      )}
    </>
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
  const [problem, setProblem] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const count = person.privateJourneys ?? 0;
  return (
    <li>
      <div className="what">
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
      {count > 0 && (
        <button
          className="button danger small"
          hidden={asking}
          onClick={() => setAsking(true)}
        >
          Delete their private journeys…
        </button>
      )}
      {asking && (
        <ConfirmHere
          label={`Delete ${person.name}'s private journeys`}
          action={`Delete ${privateOf(count)}`}
          busyAction="Deleting…"
          keep="Keep them"
          onKeep={() => setAsking(false)}
          onConfirm={async () => {
            setProblem(null);
            try {
              const deleted = await deletePrivateJourneys(person.id);
              setNote(`Deleted ${privateOf(deleted)}.`);
              setAsking(false);
              await onChanged();
            } catch (e) {
              setProblem(messageOf(e));
            }
          }}
        >
          Delete {person.name}’s {privateOf(count)} for good? Nobody else can
          read them, and this can’t be undone. Journeys they shared stay.
        </ConfirmHere>
      )}
      {problem && <p role="alert">{problem}</p>}
      {note && (
        <p className="hint" role="status">
          {note}
        </p>
      )}
    </li>
  );
}

/** Makes an invite, and shows its link the one time it can be. */
function NewInvite({
  onMade,
  onClose,
  access,
  emailLinks,
}: {
  onMade: () => void;
  onClose: () => void;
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
      onMade();
    } catch (error) {
      setProblem(messageOf(error));
    } finally {
      setMaking(false);
    }
  };

  if (made)
    return (
      <>
        <Emailed made={made.answer} to={made.to} />
        <CopyLink link={made.answer.link}>
          {made.answer.sent ? (
            "The same link, to send another way if need be."
          ) : (
            <>
              Send this link{made.who && <> to {made.who}</>} however you like.
            </>
          )}{" "}
          It works once, until {until(made.answer.invite.expiresAt)}, and is
          shown only now.
        </CopyLink>
        <button className="button" onClick={onClose}>
          Done
        </button>
      </>
    );
  const emailing = emailLinks && send && email.trim() !== "";
  return (
    <form className="page-form" onSubmit={make}>
      <label className="field">
        Note
        <input
          value={note}
          onChange={(e) => setNote(e.target.value)}
          maxLength={100}
          placeholder="Who it's for, such as Mum"
          autoFocus
        />
      </label>
      <label className="field">
        Email address
        <input
          type="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          maxLength={254}
          placeholder="Optional"
          aria-describedby="invite-email-note"
        />
      </label>
      <p className="hint" id="invite-email-note">
        {access
          ? "With an address, only that address can accept it, once Cloudflare Access lets them in."
          : "An address is where their sign-in links will go."}
      </p>
      {emailLinks && (
        <label className="check">
          <input
            type="checkbox"
            checked={send}
            disabled={email.trim() === ""}
            onChange={(e) => setSend(e.target.checked)}
          />
          Email it to them
        </label>
      )}
      <fieldset>
        <legend>As</legend>
        {(["reader", "admin"] as const).map((r) => (
          <label key={r} className="check">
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
      <label className="field short">
        Works for how many days
        <input
          type="number"
          min={1}
          max={30}
          value={days}
          onChange={(e) => setDays(Number(e.target.value))}
        />
      </label>
      {problem && <p role="alert">{problem}</p>}
      <div className="row-buttons">
        <button className="button primary" disabled={making}>
          {making
            ? emailing
              ? "Sending…"
              : "Making…"
            : emailing
              ? "Email an invite"
              : "Make an invite link"}
        </button>
        <button type="button" className="button" onClick={onClose}>
          Cancel
        </button>
      </div>
    </form>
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
      <div className="what">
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
        <div className="row-buttons">
          {emailLinks && invite.email && (
            <button
              className="button small"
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
            className="button small"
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
            className="button danger small"
            onClick={() => void act(() => revokeInvite(invite.id))}
          >
            Revoke
          </button>
        </div>
      )}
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
  /** What of theirs is being changed, asked about in the row. */
  const [open, setOpen] = useState<
    "edit" | "passkeys" | "tokens" | "remove" | null
  >(null);
  const [name, setName] = useState(person.name);
  const [email, setEmail] = useState(person.email ?? "");
  const passkeys = person.passkeys ?? 0;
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

  const yours = isMe ? "your" : "their";
  const items: MenuItem[] = [
    { label: "Change name or address", onSelect: () => setOpen("edit") },
    ...(links && !isMe
      ? [
          {
            label: "Sign-in link",
            title: "A link that signs them in once, for 24 hours",
            onSelect: () =>
              void act(async () => setLink(await copySignInLink(person.id))),
          },
        ]
      : []),
    ...(links && person.sessions > 0
      ? [
          {
            label: "Sign out everywhere",
            onSelect: () =>
              void act(async () => {
                await signPersonOut(person.id);
                if (isMe) leaving();
                else setNote(`${person.name} is signed out everywhere.`);
              }),
          },
        ]
      : []),
    ...(passkeys > 0
      ? [
          {
            label: `Remove ${yours} passkeys…`,
            onSelect: () => setOpen("passkeys"),
          },
        ]
      : []),
    ...(agentTokens > 0
      ? [
          {
            label: `Revoke ${yours} agent tokens…`,
            onSelect: () => setOpen("tokens"),
          },
        ]
      : []),
    {
      label: "Remove…",
      danger: true,
      apart: true,
      disabled: lastAdmin,
      note: lastAdmin ? LAST_ADMIN : undefined,
      onSelect: () => setOpen("remove"),
    },
  ];
  const close = () => setOpen(null);

  return (
    <li>
      <div className="what">
        <strong>
          {person.name}
          {isMe && " (you)"}
        </strong>
        <small>{facts.join(" · ")}</small>
      </div>
      <div className="row-end">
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
        <Menu
          label={`More for ${person.name}`}
          className="row-menu"
          items={items}
        >
          <Dots />
        </Menu>
      </div>
      {open === "passkeys" && (
        <ConfirmHere
          label={`Remove ${person.name}'s passkeys`}
          action={`Remove ${passkeysOf(passkeys)}`}
          onKeep={close}
          onConfirm={() =>
            act(async () => {
              const deleted = await removePersonPasskeys(person.id);
              close();
              setNote(`Removed ${passkeysOf(deleted)}.`);
            })
          }
        >
          Remove {isMe ? "your" : `${person.name}’s`} {passkeysOf(passkeys)}?{" "}
          {isMe ? "You" : "They"}’ll sign in by link until{" "}
          {isMe ? "you add" : "they add"} another. Sessions signed in now stay.
        </ConfirmHere>
      )}
      {open === "tokens" && (
        <ConfirmHere
          label={`Revoke ${person.name}'s agent tokens`}
          action={`Revoke ${agentTokensOf(agentTokens)}`}
          onKeep={close}
          onConfirm={() =>
            act(async () => {
              const deleted = await revokePersonAgentTokens(person.id);
              close();
              setNote(`Revoked ${agentTokensOf(deleted)}.`);
            })
          }
        >
          Revoke {isMe ? "your" : `${person.name}’s`}{" "}
          {agentTokensOf(agentTokens)}? The agents using{" "}
          {agentTokens === 1 ? "it" : "them"} can't read or write here any more,
          until {isMe ? "you make" : "they make"} new ones.
        </ConfirmHere>
      )}
      {open === "remove" && (
        <ConfirmHere
          label={`Remove ${person.name}`}
          action="Remove"
          onKeep={close}
          onConfirm={() =>
            act(async () => {
              await removePerson(person.id);
              if (isMe) leaving();
              close();
            })
          }
        >
          {isMe ? "Remove yourself? " : `Remove ${person.name}? `}
          {isMe
            ? "You'll be signed out, and can't sign in again."
            : "They're signed out, and can't sign in again."}{" "}
          Their journeys stay.
        </ConfirmHere>
      )}
      {lastAdmin && (
        <p className="hint">
          {isMe ? "You're" : `${person.name} is`} the only admin. Lapillos needs
          one, so make someone else an admin before changing this.
        </p>
      )}
      {open === "edit" && (
        <form
          className="page-form"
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
              close();
              if (isMe) await refresh();
            });
          }}
        >
          <label className="field">
            Name
            <input
              value={name}
              onChange={(e) => setName(e.target.value)}
              maxLength={100}
              required
              autoFocus
            />
          </label>
          <label className="field">
            Email address
            <input
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              maxLength={254}
            />
          </label>
          <div className="row-buttons">
            <button className="button primary small">Save</button>
            <button type="button" className="button small" onClick={close}>
              Cancel
            </button>
          </div>
        </form>
      )}
      {problem && <p role="alert">{problem}</p>}
      {note && (
        <p className="hint" role="status">
          {note}
        </p>
      )}
      {link && (
        <CopyLink link={link.link}>
          Send this to {person.name}. It signs them in once, until{" "}
          {until(link.expiresAt)}, and is shown only now.
        </CopyLink>
      )}
    </li>
  );
}
