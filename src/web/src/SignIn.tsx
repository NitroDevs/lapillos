import { CloseButton } from "./CloseButton";
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
} from "react";
import {
  acceptInvite,
  automaticDiagramExtraction,
  askForSignInLink,
  ConceptError,
  endOtherSessions,
  endSession,
  fetchSessions,
  fetchSignIn,
  lookAtInvite,
  rename,
  signInWithLink,
  signOut,
  fetchPasskeys,
  removePasskey,
  renamePasskey,
  type InviteLook,
  type PasskeyView,
  type Person,
  type SessionView,
  type SignInStatus,
} from "./ai";
import { ConfirmHere } from "./ConfirmHere";
import { Logo } from "./Logo";
import { PageHead } from "./PageHead";
import { useListBesideSignIn } from "./PublicList";
import { AgentTokens } from "./AgentTokens";
import { addPasskey, PasskeyCancelled, signInWithPasskey } from "./passkeys";
import { ago } from "./shelf";

// Who is using the app, and the pages before it: the setup and invite links, and being signed out or not invited. See
// docs/sign-in-and-sharing.md.

interface SignedIn {
  status: SignInStatus;
  person: Person;
  /** Asks the server again, after the Person changed. */
  refresh: () => Promise<void>;
}

const SignedInContext = createContext<SignedIn | null>(null);

/** Who is signed in, or null with a server from before sign-in, where everyone is its one owner. */
export const useSignedIn = () => useContext(SignedInContext);

/** Admins see the app's settings, models and costs. So does everyone on a server from before sign-in. */
export const useIsAdmin = () => useSignedIn()?.person.role !== "reader";

const messageOf = (error: unknown) =>
  error instanceof ConceptError ? error.message : "Something went wrong.";

/** The link a page was opened from, with its token after the #, which browsers never send to the server. */
function linkIn(where: { pathname: string; hash: string }) {
  const page =
    (
      { "/setup": "setup", "/invite": "invite", "/sign-in": "sign-in" } as const
    )[where.pathname] ?? null;
  return page ? { page, token: decodeURIComponent(where.hash.slice(1)) } : null;
}

/**
 * Opened from the home screen, as an app of its own. On an iPhone it keeps its storage apart from Safari, where links
 * from elsewhere open, so a link can't sign it in by being opened.
 */
const isInstalled = () =>
  matchMedia("(display-mode: standalone)").matches ||
  (navigator as { standalone?: boolean }).standalone === true;

/** Shows the app to whoever is signed in, and otherwise what to do to get in. */
export function SignInGate({ children }: { children: React.ReactNode }) {
  const [link, setLink] = useState(() => linkIn(location));
  /** Undefined until asked; null from a server that doesn't know about sign-in. */
  const [status, setStatus] = useState<SignInStatus | null | undefined>(
    undefined,
  );
  /** Just in by an invite or a link: the moment a passkey can be added without signing in again. */
  const [offerPasskey, setOfferPasskey] = useState(false);
  /** The invite was pasted into the installed app, which has no Back. */
  const [isPasted, setIsPasted] = useState(false);

  const refresh = useCallback(async () => {
    try {
      setStatus(await fetchSignIn());
    } catch {
      setStatus(null);
    }
  }, []);
  useEffect(() => {
    void refresh();
  }, [refresh]);

  const joined = async () => {
    // Replaced, so that Back doesn't return to a link that is used up.
    history.replaceState(null, "", "/");
    await refresh();
    setLink(null);
    setOfferPasskey(true);
  };
  if (link?.page === "sign-in")
    return <SignInLinkPage token={link.token} onSignedIn={joined} />;
  if (link)
    return (
      <InvitePage
        token={link.token}
        status={status ?? null}
        onJoined={joined}
        onBack={isPasted ? () => setLink(null) : undefined}
      />
    );
  if (status === undefined) return null;
  if (status === null) return children;
  if (!status.person)
    return status.mode === "access" ? (
      <NotInvited email={status.accessEmail} />
    ) : (
      <SignedOut
        emailLinks={status.emailLinks}
        passkeys={!!status.passkeys}
        onSignedIn={refresh}
        onLinkUsed={joined}
        onInvite={(token) => {
          setIsPasted(true);
          setLink({ page: "invite", token });
        }}
      />
    );
  return (
    <SignedInContext.Provider
      value={{ status, person: status.person, refresh }}
    >
      {children}
      {offerPasskey && status.passkeys && (
        <OfferPasskey onClose={() => setOfferPasskey(false)} />
      )}
    </SignedInContext.Provider>
  );
}

/** Once, just after signing in by a link: a passkey signs in again without one. */
function OfferPasskey({ onClose }: { onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [adding, setAdding] = useState(false);
  const [added, setAdded] = useState<PasskeyView | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => {
    dialog.current?.showModal();
  }, []);
  const add = async () => {
    setAdding(true);
    setProblem(null);
    try {
      setAdded(await addPasskey());
    } catch (e) {
      if (!(e instanceof PasskeyCancelled)) setProblem(messageOf(e));
    } finally {
      setAdding(false);
    }
  };
  return (
    <dialog
      ref={dialog}
      className="confirm"
      aria-labelledby="offer-passkey-title"
      onCancel={(e) => {
        e.preventDefault();
        if (!adding) onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="offer-passkey-title">
          {added ? "Passkey added" : "Sign in faster next time?"}
        </h2>
        {added && <CloseButton onClose={onClose} autoFocus />}
      </header>
      {added ? (
        <p>
          Next time, choose “Sign in with a passkey”, and your device signs you
          in. You can see and remove it under You, in the Menu.
        </p>
      ) : (
        <p>
          A passkey lets this device sign you in, with its fingerprint, face or
          PIN, instead of a link. It can be added now, while you have just
          signed in, or later from You in the Menu.
        </p>
      )}
      {problem && <p role="alert">{problem}</p>}
      {!added && (
        <div>
          <button
            className="button primary"
            onClick={() => void add()}
            disabled={adding}
          >
            {adding ? "Adding…" : "Add a passkey"}
          </button>
          <button
            className="button"
            onClick={onClose}
            disabled={adding}
            autoFocus
          >
            Not now
          </button>
        </div>
      )}
    </dialog>
  );
}

function GatePage({
  title,
  beside,
  children,
}: {
  title: string;
  /** After the card, and beside it where there is room. */
  beside?: React.ReactNode;
  children: React.ReactNode;
}) {
  useEffect(() => {
    document.title = `${title} · Lapillos`;
  }, [title]);
  return (
    <main className="gate-page">
      <div className="gate-card">
        <Logo />
        <h1>{title}</h1>
        {children}
      </div>
      {beside}
    </main>
  );
}

function SignedOut({
  emailLinks,
  passkeys,
  onSignedIn,
  onLinkUsed,
  onInvite,
}: {
  emailLinks: boolean;
  passkeys: boolean;
  onSignedIn: () => Promise<void>;
  /** Signed in by a link that was pasted. */
  onLinkUsed: () => Promise<void>;
  /** An invite that was pasted, and works. */
  onInvite: (token: string) => void;
}) {
  const publicList = useListBesideSignIn();
  if (publicList === undefined) return null;
  return (
    <GatePage title="Sign in to Lapillos" beside={publicList}>
      {passkeys && <PasskeySignIn onSignedIn={onSignedIn} />}
      {emailLinks ? (
        <>
          <p>
            Lapillos signs people in with links that work once. Give your
            address, and it emails you one.
          </p>
          <EmailMeALink />
          <p className="gate-quiet">
            New here? Open the invite you were sent. If you set this Lapillos
            up, its server printed a setup link in its log when it started.
          </p>
        </>
      ) : (
        <>
          <p>
            Lapillos signs people in with links that work once. Ask its admin
            for a sign-in link, or open the invite you were sent.
          </p>
          <p>
            If you set this Lapillos up, its server printed a setup link in its
            log when it started.
          </p>
        </>
      )}
      {isInstalled() && (
        <PasteALink onLinkUsed={onLinkUsed} onInvite={onInvite} />
      )}
    </GatePage>
  );
}

/**
 * For the installed app, which has no address bar to paste a link into. What is wrong with one is said here, as it has no
 * Back either.
 */
function PasteALink({
  onLinkUsed,
  onInvite,
}: {
  onLinkUsed: () => Promise<void>;
  onInvite: (token: string) => void;
}) {
  const [pasted, setPasted] = useState("");
  const [problem, setProblem] = useState<string | null>(null);
  const [using, setUsing] = useState(false);

  const use = async (e: React.FormEvent) => {
    e.preventDefault();
    const link = pastedLink(pasted);
    if (!link) {
      setProblem(
        "That isn’t a whole link to this Lapillos. Copy the link itself, and paste it again.",
      );
      return;
    }
    setUsing(true);
    setProblem(null);
    try {
      if (link.page === "sign-in") {
        await signInWithLink(link.token);
        await onLinkUsed();
      } else {
        await lookAtInvite(link.token);
        onInvite(link.token);
      }
    } catch (error) {
      setProblem(messageOf(error));
      setUsing(false);
    }
  };
  return (
    <form className="gate-form" onSubmit={use}>
      <label>
        Paste a link
        <small>
          A link you tap may open in the browser, and sign you in there rather
          than in this app. Copy it instead, and paste it here.
        </small>
        <input
          type="url"
          required
          autoComplete="off"
          value={pasted}
          onChange={(e) => setPasted(e.target.value)}
        />
      </label>
      {problem && <p role="alert">{problem}</p>}
      <div className="database-choices">
        <button disabled={using}>{using ? "Opening…" : "Use this link"}</button>
      </div>
    </form>
  );
}

/** What a pasted link leads to, or null unless it is a whole one to this server. */
function pastedLink(text: string) {
  try {
    const url = new URL(text.trim());
    const link = url.origin === location.origin ? linkIn(url) : null;
    return link?.token ? link : null;
  } catch {
    return null;
  }
}

/** Signs in with any passkey the browser has for this site, so no address is asked for. */
function PasskeySignIn({ onSignedIn }: { onSignedIn: () => Promise<void> }) {
  const [signingIn, setSigningIn] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const signIn = async () => {
    setSigningIn(true);
    setProblem(null);
    try {
      await signInWithPasskey();
      await onSignedIn();
    } catch (e) {
      if (!(e instanceof PasskeyCancelled)) setProblem(messageOf(e));
      setSigningIn(false);
    }
  };
  return (
    <div className="gate-passkey">
      <div className="database-choices">
        <button
          className="primary"
          onClick={() => void signIn()}
          disabled={signingIn}
        >
          {signingIn ? "Signing in…" : "Sign in with a passkey"}
        </button>
      </div>
      {problem && <p role="alert">{problem}</p>}
    </div>
  );
}

/** Asks for a sign-in link by email. The answer is the same whether or not the address is a Person's. */
function EmailMeALink() {
  const [email, setEmail] = useState("");
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [asking, setAsking] = useState(false);

  const ask = async (e: React.FormEvent) => {
    e.preventDefault();
    setAsking(true);
    setProblem(null);
    try {
      await askForSignInLink(email);
      setSentTo(email.trim());
    } catch (error) {
      setProblem(messageOf(error));
    } finally {
      setAsking(false);
    }
  };

  if (sentTo)
    return (
      <div className="gate-sent" role="status">
        <p>
          If <strong>{sentTo}</strong> is one of this Lapillos's People, a
          sign-in link is on its way to it. The link works once, for 15 minutes.
        </p>
        <div className="database-choices">
          <button
            type="button"
            onClick={() => {
              setSentTo(null);
            }}
          >
            Use another address
          </button>
        </div>
      </div>
    );
  return (
    <form className="gate-form" onSubmit={ask}>
      <label>
        Email address
        <input
          type="email"
          required
          autoComplete="email"
          value={email}
          onChange={(e) => {
            setEmail(e.target.value);
          }}
          maxLength={254}
        />
      </label>
      {problem && <p role="alert">{problem}</p>}
      <div className="database-choices">
        <button className="primary" disabled={asking}>
          {asking ? "Asking…" : "Email me a sign-in link"}
        </button>
      </div>
    </form>
  );
}

function NotInvited({ email }: { email: string | null }) {
  return (
    <GatePage title="You haven't been invited yet">
      <p>
        {email ? (
          <>
            You signed in as <strong>{email}</strong>, but that address isn't
            one of this Lapillos's People.
          </>
        ) : (
          "You're signed in, but not as one of this Lapillos's People."
        )}{" "}
        Ask its admin for an invite, then open it in this browser.
      </p>
    </GatePage>
  );
}

const longDate = (date: string) =>
  new Date(date).toLocaleString("en", {
    day: "numeric",
    month: "long",
    hour: "numeric",
    minute: "2-digit",
  });

/** The setup link and invites: says what the link is, and does nothing until its button is pressed. */
function InvitePage({
  token,
  status,
  onJoined,
  onBack,
}: {
  token: string;
  status: SignInStatus | null;
  onJoined: () => Promise<void>;
  /** To the sign-in page, where the browser has no way of its own. */
  onBack?: () => void;
}) {
  const [look, setLook] = useState<InviteLook | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [name, setName] = useState("");
  const [email, setEmail] = useState("");
  const [joining, setJoining] = useState(false);

  useEffect(() => {
    if (!token) {
      setProblem(
        "This link is missing the part after its #. Copy the whole link, and open it again.",
      );
      return;
    }
    lookAtInvite(token).then(
      (found) => {
        setLook(found);
        setEmail(found.email ?? "");
      },
      (e) => setProblem(messageOf(e)),
    );
  }, [token]);

  if (problem && !look) {
    return (
      <GatePage title="This link doesn't work">
        <p role="alert">{problem}</p>
        {status?.person ? (
          <>
            <p>You're signed in as {status.person.name}.</p>
            <div className="database-choices">
              <button className="primary" onClick={() => location.assign("/")}>
                Go to Lapillos
              </button>
            </div>
          </>
        ) : (
          <p>Ask the admin who sent it for a new one.</p>
        )}
        {onBack && (
          <div className="database-choices">
            <button onClick={onBack}>Back to sign in</button>
          </div>
        )}
      </GatePage>
    );
  }
  if (!look) return null;

  const access = status?.mode === "access";
  const asWhat = look.role === "admin" ? "an admin" : "a reader";
  const join = async (e: React.FormEvent) => {
    e.preventDefault();
    setJoining(true);
    setProblem(null);
    try {
      await acceptInvite(token, name, access ? undefined : email);
      await onJoined();
    } catch (error) {
      setProblem(messageOf(error));
      setJoining(false);
    }
  };

  return (
    <GatePage title={look.setup ? "Set up Lapillos" : "Join Lapillos"}>
      {look.setup ? (
        <p>
          You'll be its first admin: you invite others, and choose its AI models
          and settings. Journeys already made here stay yours.
        </p>
      ) : (
        <p>
          {look.invitedBy ?? "An admin"} invited you to Lapillos as {asWhat}.
          {look.expiresAt && (
            <> The invite works until {longDate(look.expiresAt)}.</>
          )}
        </p>
      )}
      <form className="gate-form" onSubmit={join}>
        <label>
          Your name
          <small>Shown on the topics you think of.</small>
          <input
            value={name}
            onChange={(e) => setName(e.target.value)}
            maxLength={100}
            autoComplete="name"
            autoFocus
            required
          />
        </label>
        {access ? (
          status?.accessEmail && (
            <p className="gate-signed-in">
              You'll join as <strong>{status.accessEmail}</strong>, the address
              you signed in with.
            </p>
          )
        ) : (
          <label>
            Your email address
            <small>
              {look.setup
                ? "Where your sign-in links go."
                : "Where your sign-in links go. Without one, ask an admin for a link each time you sign in."}
            </small>
            <input
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              maxLength={254}
              autoComplete="email"
              required={look.setup}
            />
          </label>
        )}
        {problem && <p role="alert">{problem}</p>}
        <div className="database-choices">
          {onBack && (
            <button type="button" onClick={onBack} disabled={joining}>
              Back to sign in
            </button>
          )}
          <button className="primary" disabled={joining || !name.trim()}>
            {joining ? "Joining…" : look.setup ? "Become the admin" : "Join"}
          </button>
        </div>
      </form>
    </GatePage>
  );
}

/** A sign-in link an admin copied: like an invite, nothing happens until its button is pressed. */
function SignInLinkPage({
  token,
  onSignedIn,
}: {
  token: string;
  onSignedIn: () => Promise<void>;
}) {
  const [problem, setProblem] = useState<string | null>(
    token
      ? null
      : "This link is missing the part after its #. Copy the whole link, and open it again.",
  );
  const [signingIn, setSigningIn] = useState(false);
  const signIn = async () => {
    setSigningIn(true);
    setProblem(null);
    try {
      await signInWithLink(token);
      await onSignedIn();
    } catch (error) {
      setProblem(messageOf(error));
      setSigningIn(false);
    }
  };
  return (
    <GatePage title="Sign in to Lapillos">
      <p>This link signs you in on this browser. It works once.</p>
      {problem && (
        <>
          <p role="alert">{problem}</p>
          <p>Ask an admin for a new sign-in link.</p>
        </>
      )}
      {token && (
        <div className="database-choices">
          <button
            className="primary"
            disabled={signingIn}
            onClick={() => void signIn()}
          >
            {signingIn ? "Signing in…" : "Sign in"}
          </button>
        </div>
      )}
    </GatePage>
  );
}

/** The passkeys a Person signs in with: added, renamed and removed here. */
function Passkeys() {
  const [passkeys, setPasskeys] = useState<PasskeyView[] | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [adding, setAdding] = useState(false);
  useEffect(() => {
    fetchPasskeys().then(setPasskeys, (e) => setProblem(messageOf(e)));
  }, []);
  const add = async () => {
    setAdding(true);
    setProblem(null);
    try {
      const added = await addPasskey();
      setPasskeys((all) => [...(all ?? []), added]);
    } catch (e) {
      if (!(e instanceof PasskeyCancelled)) setProblem(messageOf(e));
    } finally {
      setAdding(false);
    }
  };
  const changed = (passkey: PasskeyView | null, id: string) =>
    setPasskeys(
      (all) =>
        all?.flatMap((p) => (p.id !== id ? [p] : passkey ? [passkey] : [])) ??
        null,
    );
  return (
    <section className="sheet" aria-labelledby="you-passkeys">
      <h2 id="you-passkeys">Passkeys</h2>
      <p className="hint">
        A passkey signs you in on a device with its fingerprint, face or PIN,
        instead of a link.
      </p>
      {passkeys
        ? passkeys.length > 0 && (
            <ul className="rows">
              {passkeys.map((p) => (
                <PasskeyRow key={p.id} passkey={p} onChanged={changed} />
              ))}
            </ul>
          )
        : !problem && <p className="hint">Loading…</p>}
      {problem && <p role="alert">{problem}</p>}
      <button className="button" onClick={() => void add()} disabled={adding}>
        {adding ? "Adding…" : "Add a passkey"}
      </button>
    </section>
  );
}

function PasskeyRow({
  passkey,
  onChanged,
}: {
  passkey: PasskeyView;
  /** With null when it was removed. */
  onChanged: (passkey: PasskeyView | null, id: string) => void;
}) {
  const [naming, setNaming] = useState(false);
  const [name, setName] = useState(passkey.name);
  const [removing, setRemoving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const act = async (what: () => Promise<void>) => {
    setProblem(null);
    try {
      await what();
    } catch (e) {
      setProblem(messageOf(e));
    }
  };
  return (
    <li>
      {naming ? (
        <form
          className="field-row"
          onSubmit={(e) => {
            e.preventDefault();
            void act(async () => {
              onChanged(await renamePasskey(passkey.id, name), passkey.id);
              setNaming(false);
            });
          }}
        >
          <input
            aria-label="The passkey's name"
            value={name}
            onChange={(e) => setName(e.target.value)}
            maxLength={100}
            required
            autoFocus
          />
          <button className="button primary small" disabled={!name.trim()}>
            Save
          </button>
        </form>
      ) : (
        <div className="what">
          <strong>{passkey.name}</strong>
          <small>
            Added {ago(passkey.createdAt)}
            {passkey.lastUsedAt
              ? `, last used ${ago(passkey.lastUsedAt)}`
              : ", not used yet"}
            {passkey.backedUp ? ", synced to your other devices" : ""}
          </small>
        </div>
      )}
      {!naming && (
        <span className="row-buttons" hidden={removing}>
          <button className="button small" onClick={() => setNaming(true)}>
            Rename
          </button>
          <button
            className="button danger small"
            onClick={() => setRemoving(true)}
          >
            Remove…
          </button>
        </span>
      )}
      {removing && (
        <ConfirmHere
          label={`Remove ${passkey.name}`}
          action="Remove"
          onKeep={() => setRemoving(false)}
          onConfirm={() =>
            act(async () => {
              await removePasskey(passkey.id);
              onChanged(null, passkey.id);
            })
          }
        >
          Remove {passkey.name}? It won’t sign you in any more. Your device may
          still list it, to delete there.
        </ConfirmHere>
      )}
      {problem && <p role="alert">{problem}</p>}
    </li>
  );
}

/** Ends this browser's sign-in, then shows the page for signing in. */
export async function signOutHere() {
  try {
    await signOut();
  } finally {
    location.assign("/");
  }
}

function DiagramPreference() {
  const [enabled, setEnabled] = useState<boolean>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  const sync = async (next?: boolean) => {
    setBusy(true);
    setError("");
    try {
      setEnabled(await automaticDiagramExtraction(next));
    } catch (error) {
      setError(messageOf(error));
    } finally {
      setBusy(false);
    }
  };

  useEffect(() => {
    void sync();
  }, []);

  return (
    <section className="sheet" aria-labelledby="you-diagrams">
      <h2 id="you-diagrams">Diagrams</h2>
      {enabled === undefined ? (
        !error && <p role="status">Loading…</p>
      ) : (
        <>
          <label className="check">
            <input
              type="checkbox"
              checked={enabled}
              disabled={busy}
              aria-describedby="diagram-note"
              onChange={(event) => void sync(event.target.checked)}
            />
            Automatically save diagrams as Assets
          </label>
          <p id="diagram-note" className="hint">
            Applies to new Sections you or your agents write, including in
            shared journeys. Saved diagrams start personal. You can still save
            individual diagrams by hand.
          </p>
          {busy && <span role="status">Saving…</span>}
        </>
      )}
      {error && (
        <p role="alert">
          {error}{" "}
          {enabled === undefined && (
            <button className="button small" onClick={() => void sync()}>
              Try again
            </button>
          )}
        </p>
      )}
    </section>
  );
}

/** The name others see, writing preferences and signed-in browsers. */
export function You() {
  const signedIn = useSignedIn()!;
  const { person, status } = signedIn;
  const [name, setName] = useState(person.name);
  const [saved, setSaved] = useState(false);
  const [sessions, setSessions] = useState<SessionView[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const links = status.mode === "links";

  useEffect(() => {
    if (links) fetchSessions().then(setSessions, (e) => setError(messageOf(e)));
  }, [links]);

  const act = async (what: () => Promise<unknown>) => {
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(messageOf(e));
    }
  };
  const end = (session: SessionView) =>
    act(async () => {
      await endSession(session.id);
      if (session.current) location.assign("/");
      else
        setSessions((all) => all?.filter((s) => s.id !== session.id) ?? null);
    });

  return (
    <>
      <PageHead title="You">
        {person.role === "admin" ? "Admin" : "Reader"}
        {person.email && <>, {person.email}</>}
      </PageHead>
      {error && (
        <p className="notice problem" role="alert">
          {error}
        </p>
      )}
      <section className="sheet" aria-labelledby="you-name">
        <h2 id="you-name">Your name</h2>
        <form
          className="field-row"
          onSubmit={(e) => {
            e.preventDefault();
            void act(async () => {
              const renamed = await rename(name);
              setName(renamed.name);
              await signedIn.refresh();
              setSaved(true);
            });
          }}
        >
          <input
            aria-label="Your name"
            value={name}
            onChange={(e) => {
              setName(e.target.value);
              setSaved(false);
            }}
            maxLength={100}
            required
          />
          <button
            className="button primary"
            disabled={!name.trim() || name.trim() === person.name}
          >
            Save
          </button>
        </form>
        <p className="hint" role="status">
          {saved ? "Saved." : "Shown on the topics you think of."}
        </p>
      </section>
      <DiagramPreference />
      {links && (
        <section className="sheet" aria-labelledby="you-devices">
          <h2 id="you-devices">Where you're signed in</h2>
          {sessions ? (
            <ul className="rows">
              {sessions.map((s) => (
                <li key={s.id}>
                  <div className="what">
                    <strong>
                      {s.current ? `${s.device}, this browser` : s.device}
                    </strong>
                    <small>
                      Signed in {ago(s.createdAt)}, last used{" "}
                      {ago(s.lastSeenAt)}
                    </small>
                  </div>
                  <button className="button small" onClick={() => void end(s)}>
                    Sign out
                  </button>
                </li>
              ))}
            </ul>
          ) : (
            !error && <p className="hint">Loading…</p>
          )}
          {sessions && sessions.length > 1 && (
            <button
              className="button"
              onClick={() =>
                void act(async () => {
                  await endOtherSessions();
                  setSessions((all) => all?.filter((s) => s.current) ?? null);
                })
              }
            >
              Sign out everywhere else
            </button>
          )}
        </section>
      )}
      {links && status.passkeys && <Passkeys />}
      <AgentTokens />
    </>
  );
}
