using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Whether an invite can still be used, and if not, why.</summary>
public enum InviteState
{
    Open,
    Used,
    Expired,
    Revoked,
}

/// <summary>A Person named on something, such as who made an invite.</summary>
public record PersonName(Guid Id, string Name);

/// <param name="Email">The address it is for, which only that address can then accept in Access mode, or null.</param>
/// <param name="CreatedBy">The admin who made it.</param>
/// <param name="UsedBy">The Person it made, once used.</param>
public record InviteView(
    Guid Id, PersonRole Role, string? Note, string? Email, InviteState State, PersonName? CreatedBy, DateTime CreatedAt,
    DateTime ExpiresAt, PersonName? UsedBy, DateTime? UsedAt);

/// <param name="Link">The invite's link, shown this once: only its hash is kept.</param>
/// <param name="Sent">Whether it was emailed.</param>
/// <param name="NotSent">When it was to be emailed and wasn't, why not. The link can still be copied.</param>
public record MadeInvite(InviteView Invite, string Link, bool Sent, EmailNotSent? NotSent = null);

/// <param name="Days">How many days it works, from 1 to 30. <c>SignIn:InviteDays</c> when left out.</param>
/// <param name="Note">The admin's own label for it, such as "Mum".</param>
/// <param name="Email">The address it is for, if any.</param>
/// <param name="Send">Email it to <paramref name="Email"/>, which is then needed.</param>
public record InviteRequest(string? Role, int? Days, string? Note, string? Email, bool Send = false);

/// <param name="Send">Email the new link to the invite's address, which it then needs.</param>
public record InviteLinkRequest(bool Send = false);

/// <param name="LastSeenAt">When one of their sessions was last used, in Links mode. Null with none.</param>
/// <param name="Sessions">How many sessions they have, in Links mode.</param>
/// <param name="Journeys">How many journeys they own.</param>
/// <param name="CostThisMonth">What their own requests have cost since the start of this calendar month, in UTC.</param>
/// <param name="PrivateJourneys">How many of their journeys are private: what deleting a removed Person's would delete.</param>
/// <param name="AgentTokens">How many Agent tokens they have, which an admin can revoke.</param>
public record PersonAdminView(
    Guid Id, string Name, string? Email, bool EmailConfirmed, PersonRole Role, DateTime CreatedAt, DateTime? LastSeenAt,
    int Sessions, int Journeys, CostView CostThisMonth, bool Removed, DateTime? RemovedAt, int PrivateJourneys = 0, int Passkeys = 0,
    int AgentTokens = 0);

/// <param name="Deleted">How many private journeys were deleted.</param>
public record JourneysDeleted(int Deleted);

/// <summary>What an admin changes about a Person. What is left out stays as it is.</summary>
public record PersonChange(string? Role, string? Email, string? Name);

/// <param name="Link">The one-time sign-in link, shown this once.</param>
public record CopiedSignInLink(string Link, DateTime ExpiresAt);

/// <summary>
/// The admin's invites and People, and the sign-in links an admin copies. docs/sign-in-and-sharing.md is the design.
/// </summary>
public static class PeopleEndpoints
{
    public static void MapPeople(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").AdminOnly();

        // What the AI has cost the whole app, every journey and Retry included, as the provider's bill would count it,
        // each Person's share, and the Daily caps.
        admin.MapGet("costs", async (LapillosDb db, DailyCap cap, TimeProvider time, CancellationToken ct) =>
        {
            var all = await Spending.AllAsync(db, time.GetUtcNow().UtcDateTime, cap.TimeZone, ct);
            return Results.Json(all with { DailyCap = cap.ViewForAdmin(all.Today) }, JourneyEndpoints.Json);
        });

        admin.MapGet("invites", async (LapillosDb db, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            // The setup link is the log's, not an admin's: it isn't listed.
            var invites = await db.Invites.AsNoTracking().Where(i => i.CreatedById != null)
                .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).ToListAsync(ct);
            var names = await NamesAsync(db, invites.SelectMany(i => new[] { i.CreatedById, i.UsedById }), ct);
            return Results.Json(invites.Select(i => View(i, names, now)), SignIn.Json);
        });

        admin.MapPost("invites", async (
            InviteRequest request, CurrentPerson me, LapillosDb db, SignInSettings settings, SignInEmails emails, TimeProvider time,
            CancellationToken ct) =>
        {
            if (settings.Mode == SignInMode.None)
            {
                return NoSignIn();
            }

            if (RoleOf(request.Role) is not { } role)
            {
                return RoleProblem();
            }

            int days = request.Days ?? settings.InviteDays;
            if (days is < 1 or > People.MaxInviteDays)
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.DaysInvalid,
                    $"An invite works for 1 to {People.MaxInviteDays} days.");
            }

            string? note = Readers.Tidy(request.Note);
            if (note is { Length: > People.MaxNote })
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.NoteInvalid,
                    $"A note is {People.MaxNote} characters at most.");
            }

            string? email = null;
            if (!string.IsNullOrWhiteSpace(request.Email))
            {
                if (People.Email(request.Email) is not { } given)
                {
                    return EmailProblem();
                }

                if (await db.People.AnyAsync(p => p.Email == given && p.RemovedAt == null, ct))
                {
                    return EmailTaken(given);
                }

                email = given;
            }
            if (request.Send && email is null)
            {
                return SendWithoutEmail();
            }

            var now = time.GetUtcNow().UtcDateTime;
            string token = Tokens.New();
            var invite = new Invite
            {
                Id = Guid.CreateVersion7(),
                TokenHash = Tokens.Hash(token),
                Role = role,
                Email = email,
                Note = note,
                CreatedById = me.Id,
                CreatedAt = now,
                ExpiresAt = now.AddDays(days),
            };
            db.Invites.Add(invite);
            await db.SaveChangesAsync(ct);
            string link = settings.Link("invite", token);
            var notSent = request.Send ? await emails.SendInviteAsync(email!, link, role, me.Name, days, ct) : null;
            return Results.Json(new MadeInvite(
                View(invite, new() { [me.Id] = me.Name }, now), link, request.Send && notSent is null, notSent), SignIn.Json);
        });

        // A new link for an open invite, emailed again if asked. The old token isn't kept, so the old link stops working.
        admin.MapPost("invites/{id:guid}/link", async (
            Guid id, InviteLinkRequest? request, CurrentPerson me, LapillosDb db, SignInSettings settings, SignInEmails emails,
            TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            bool send = request?.Send == true;
            var invite = await db.Invites.FirstOrDefaultAsync(i => i.Id == id && i.CreatedById != null, ct);
            if (invite is null)
            {
                return Results.NotFound();
            }

            if (NotOpen(invite, now) is { } problem)
            {
                return problem;
            }

            if (send && invite.Email is null)
            {
                return SendWithoutEmail();
            }

            string token = Tokens.New();
            string hash = Tokens.Hash(token);
            // Only an invite still open gets the new token, even if it was used meanwhile.
            if (await db.Invites.Where(i => i.Id == id && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.TokenHash, hash), ct) == 0)
            {
                await db.Entry(invite).ReloadAsync(ct);
                return NotOpen(invite, now) ?? Results.NotFound();
            }
            var names = await NamesAsync(db, [invite.CreatedById], ct);
            string link = settings.Link("invite", token);
            // Whole days left, rounded down, so that the email doesn't promise more than is left.
            int daysLeft = Math.Max(1, (int)Math.Floor((invite.ExpiresAt - now).TotalDays));
            string invitedBy = names.GetValueOrDefault(invite.CreatedById!.Value, me.Name);
            var notSent = send ? await emails.SendInviteAsync(invite.Email!, link, invite.Role, invitedBy, daysLeft, ct) : null;
            return Results.Json(new MadeInvite(View(invite, names, now), link, send && notSent is null, notSent), SignIn.Json);
        });

        admin.MapDelete("invites/{id:guid}", async (Guid id, LapillosDb db, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var invite = await db.Invites.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.CreatedById != null, ct);
            if (invite is null)
            {
                return Results.NotFound();
            }

            if (invite.RevokedAt is not null)
            {
                return Results.NoContent();
            }

            if (await db.Invites.Where(i => i.Id == id && i.UsedAt == null && i.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, now), ct) == 0)
            {
                return Results.Json(new { code = SignInCodes.LinkUsed, message = "This invite has been used." }, SignIn.Json,
                    statusCode: StatusCodes.Status410Gone);
            }

            return Results.NoContent();
        });

        admin.MapGet("people", async (LapillosDb db, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var costs = await Spending.ThisMonthByPersonAsync(db, now, ct);
            var people = await db.People.AsNoTracking()
                .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
                .Select(p => new PersonAdminView(
                    p.Id, p.Name, p.Email, p.EmailConfirmed, p.Role, p.CreatedAt,
                    db.Sessions.Where(s => s.PersonId == p.Id && s.ExpiresAt > now).Max(s => (DateTime?)s.LastSeenAt),
                    db.Sessions.Count(s => s.PersonId == p.Id && s.ExpiresAt > now),
                    db.Journeys.Count(j => j.OwnerId == p.Id),
                    CostView.None, p.RemovedAt != null, p.RemovedAt,
                    db.Journeys.Count(j => j.OwnerId == p.Id && j.Sharing == Sharing.Private),
                    db.Passkeys.Count(k => k.PersonId == p.Id),
                    db.AgentTokens.Count(t => t.PersonId == p.Id)))
                .ToListAsync(ct);
            return Results.Json(
                people.Select(p => p with { CostThisMonth = costs.GetValueOrDefault(p.Id) ?? CostView.None }), SignIn.Json);
        });

        admin.MapPut("people/{id:guid}", ChangeAsync);

        admin.MapPost("people/{id:guid}/sign-in-link", async (
            Guid id, CurrentPerson me, LapillosDb db, SignInSettings settings, TimeProvider time, CancellationToken ct) =>
        {
            if (settings.Mode != SignInMode.Links)
            {
                return SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.NotInThisMode,
                    settings.Mode == SignInMode.Access
                        ? "With Cloudflare Access, Access signs people in: there are no sign-in links."
                        : "With no sign-in, there are no sign-in links: everyone is the owner.");
            }

            if (!await db.People.AnyAsync(p => p.Id == id && p.RemovedAt == null, ct))
            {
                return Results.NotFound();
            }

            var now = time.GetUtcNow().UtcDateTime;
            string token = Tokens.New();
            var link = new SignInLink
            {
                Id = Guid.CreateVersion7(),
                TokenHash = Tokens.Hash(token),
                PersonId = id,
                Kind = SignInLinkKind.Copied,
                CreatedById = me.Id,
                CreatedAt = now,
                ExpiresAt = now + People.CopiedLinkLasts,
            };
            db.SignInLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return Results.Json(new CopiedSignInLink(settings.Link("sign-in", token), link.ExpiresAt), SignIn.Json);
        });

        admin.MapPost("people/{id:guid}/sign-out", async (
            Guid id, CurrentPerson me, LapillosDb db, HttpContext http, SignInSettings settings, CancellationToken ct) =>
        {
            if (!await db.People.AnyAsync(p => p.Id == id, ct))
            {
                return Results.NotFound();
            }

            await db.Sessions.Where(s => s.PersonId == id).ExecuteDeleteAsync(ct);
            if (id == me.Id && settings.Mode == SignInMode.Links)
            {
                Sessions.ClearCookie(http, settings);
            }

            return Results.NoContent();
        });

        admin.MapDelete("people/{id:guid}", RemoveAsync);

        // A removed Person's private journeys, deleted unread. Their shared journeys stay, for everyone to read.
        admin.MapDelete("people/{id:guid}/journeys", async (Guid id, LapillosDb db, JourneyWriter writer, CancellationToken ct) =>
        {
            var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
            if (person is null)
            {
                return Results.NotFound();
            }

            if (person.RemovedAt is null)
            {
                return SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.NotRemoved,
                    "Only a removed Person's private journeys can be deleted. Remove them first.");
            }

            return Results.Json(new JourneysDeleted(await writer.DeletePrivateAsync(id)), SignIn.Json);
        });
    }

    /// <summary>
    /// Changes a Person's role, address or name. An admin can't become a reader while no other admin who isn't removed
    /// is left, checked and changed in one statement, so that two admins can't each demote the other at once.
    /// </summary>
    private static async Task<IResult> ChangeAsync(Guid id, PersonChange change, LapillosDb db, CancellationToken ct)
    {
        var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.RemovedAt == null, ct);
        if (person is null)
        {
            return Results.NotFound();
        }

        PersonRole? role = null;
        if (change.Role is not null && (role = RoleOf(change.Role)) is null)
        {
            return RoleProblem();
        }

        string? name = null;
        if (change.Name is not null && (name = SignIn.Name(change.Name)) is null)
        {
            return SignIn.NameProblem();
        }

        string? email = null;
        if (change.Email is not null)
        {
            if (People.Email(change.Email) is not { } given)
            {
                return EmailProblem();
            }

            if (await db.People.AnyAsync(p => p.Email == given && p.RemovedAt == null && p.Id != id, ct))
            {
                return EmailTaken(given);
            }

            email = given;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (role == PersonRole.Reader && person.Role == PersonRole.Admin)
        {
            int demoted = await db.People
                .Where(p => p.Id == id && p.RemovedAt == null
                    && db.People.Any(o => o.Id != id && o.Role == PersonRole.Admin && o.RemovedAt == null))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Role, PersonRole.Reader), ct);
            if (demoted == 0)
            {
                return LastAdmin();
            }
        }
        else if (role is { } given)
        {
            await db.People.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Role, given), ct);
        }
        if (name is not null)
        {
            await db.People.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, name), ct);
        }

        if (email is not null && !string.Equals(email, person.Email, StringComparison.Ordinal))
        {
            try
            {
                // A new address isn't confirmed until a link sent to it is used, or Access names it.
                await db.People.Where(p => p.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Email, email)
                    .SetProperty(p => p.EmailConfirmed, false), ct);
            }
            catch (Exception e) when (e is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
            {
                // The unique address, taken by another request since the check.
                await transaction.RollbackAsync(ct);
                return EmailTaken(email);
            }
        }
        await transaction.CommitAsync(ct);

        var changed = await db.People.AsNoTracking().SingleAsync(p => p.Id == id, ct);
        return Results.Json(PersonView.Of(changed), SignIn.Json);
    }

    /// <summary>
    /// Removes a Person: they can't sign in, their sessions and unused sign-in links end, and their journeys stay. The
    /// last admin who isn't removed can't be.
    /// </summary>
    private static async Task<IResult> RemoveAsync(
        Guid id, CurrentPerson me, LapillosDb db, HttpContext http, SignInSettings settings, TimeProvider time, CancellationToken ct)
    {
        var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (person is null)
        {
            return Results.NotFound();
        }

        if (person.RemovedAt is not null)
        {
            return Results.NoContent();
        }

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        int removed = await db.People
            .Where(p => p.Id == id && p.RemovedAt == null
                && (p.Role != PersonRole.Admin || db.People.Any(o => o.Id != id && o.Role == PersonRole.Admin && o.RemovedAt == null)))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.RemovedAt, now), ct);
        if (removed == 0)
        {
            return LastAdmin();
        }

        await db.Sessions.Where(s => s.PersonId == id).ExecuteDeleteAsync(ct);
        await db.SignInLinks.Where(l => l.PersonId == id && l.UsedAt == null).ExecuteDeleteAsync(ct);
        await AgentTokens.RevokeAllAsync(db, id, ct);
        // Private to them, so nobody is left to read them.
        await db.Chats.Where(c => c.PersonId == id).ExecuteDeleteAsync(ct);
        // Nobody else could change a journey they had locked, and they can't unlock it any more.
        await JourneyLocks.ReleaseAllAsync(db, id, ct);
        await transaction.CommitAsync(ct);

        if (id == me.Id && settings.Mode == SignInMode.Links)
        {
            Sessions.ClearCookie(http, settings);
        }

        return Results.NoContent();
    }

    private static InviteView View(Invite i, Dictionary<Guid, string> names, DateTime now)
    {
        return new(i.Id, i.Role, i.Note, i.Email, StateOf(i, now), NameOf(i.CreatedById), i.CreatedAt, i.ExpiresAt,
            NameOf(i.UsedById), i.UsedAt);

        PersonName? NameOf(Guid? id) => id is { } known && names.TryGetValue(known, out string? name) ? new(known, name) : null;
    }

    private static InviteState StateOf(Invite i, DateTime now) =>
        i.RevokedAt is not null ? InviteState.Revoked
        : i.UsedAt is not null ? InviteState.Used
        : i.ExpiresAt <= now ? InviteState.Expired
        : InviteState.Open;

    private static IResult? NotOpen(Invite invite, DateTime now) => StateOf(invite, now) switch
    {
        InviteState.Revoked => SignIn.Problem(StatusCodes.Status410Gone, SignInCodes.LinkRevoked, "This invite has been revoked."),
        InviteState.Used => SignIn.Problem(StatusCodes.Status410Gone, SignInCodes.LinkUsed, "This invite has been used."),
        InviteState.Expired => SignIn.Problem(StatusCodes.Status410Gone, SignInCodes.LinkExpired, "This invite has run out."),
        _ => null,
    };

    private static async Task<Dictionary<Guid, string>> NamesAsync(LapillosDb db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => wanted.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
    }

    private static PersonRole? RoleOf(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "admin" => PersonRole.Admin,
        "reader" => PersonRole.Reader,
        _ => null,
    };

    private static IResult RoleProblem() =>
        SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.RoleInvalid, "The role is admin or reader.");

    private static IResult SendWithoutEmail() => SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.EmailInvalid,
        "Give the address to send the invite to.");

    private static IResult EmailProblem() =>
        SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.EmailInvalid, "That isn't an email address.");

    private static IResult EmailTaken(string email) =>
        SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.EmailTaken, $"Someone in Lapillos already has {email}.");

    private static IResult LastAdmin() => SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.LastAdmin,
        "Lapillos needs an admin. Make someone else an admin first.");

    private static IResult NoSignIn() => SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.NotInThisMode,
        "With no sign-in, everyone is the owner, so there is nobody to invite. Set SignIn:Mode to Access or Links first.");
}
