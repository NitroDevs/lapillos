using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using System.Threading.RateLimiting;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>How the server talks to the mail server.</summary>
public enum SmtpTls
{
    /// <summary>Plain at first, then encrypted by STARTTLS before anything is sent: ports 587 and 25.</summary>
    StartTls,

    /// <summary>Never encrypted, only for a test server on this computer, such as Mailpit.</summary>
    None,
}

/// <summary>
/// The settings in the section <c>Email</c>. Without <c>Email:Smtp:Host</c> nothing is emailed: invites and sign-in links
/// are copied by an admin. docs/sign-in-and-sharing.md, "Email", says what each does.
/// </summary>
public sealed class EmailSettings
{
    public string? Host { get; init; }
    public int Port { get; init; } = 587;
    public string? UserName { get; init; }
    public string? Password { get; init; }
    public MailAddress? From { get; init; }
    public SmtpTls Tls { get; init; }

    /// <summary>The most emails the whole app sends in any 24 hours, so that a flood can't hurt the sending account.</summary>
    public int PerDay { get; init; } = 100;

    /// <summary>Whether the server can send email.</summary>
    public bool Enabled => Host is not null;

    private readonly List<string> problems = [];

    /// <summary>What stops the server using these settings.</summary>
    public IEnumerable<string> Problems() => problems;

    public static EmailSettings Read(IConfiguration config)
    {
        List<string> problems = [];
        var smtp = config.GetSection("Email:Smtp");
        string? Text(string key) => string.IsNullOrWhiteSpace(smtp[key]) ? null : smtp[key]!.Trim();

        string? host = Text("Host");
        string? userName = Text("UserName");
        // A password is kept as it is: spaces at its ends may be part of it.
        string? password = string.IsNullOrEmpty(smtp["Password"]) ? null : smtp["Password"];
        string? fromText = Text("From");

        int port = 587;
        if (Text("Port") is { } portText)
        {
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
            {
                problems.Add($"Email:Smtp:Port is \"{portText}\". It is the mail server's port, such as 587.");
                port = 587;
            }
            else if (port == 465)
            {
                problems.Add("Email:Smtp:Port is 465, where the mail server expects TLS from the first byte, which the " +
                    "server can't do. Use the mail server's STARTTLS port, usually 587.");
            }
        }

        var tls = SmtpTls.StartTls;
        if (Text("Tls") is { } tlsText
            && (!Enum.TryParse(tlsText, ignoreCase: true, out tls) || !Enum.IsDefined(tls) || int.TryParse(tlsText, out _)))
        {
            problems.Add($"Email:Smtp:Tls is \"{tlsText}\". It is StartTls, or None for a test server on this computer.");
            tls = SmtpTls.StartTls;
        }

        int perDay = 100;
        if (!string.IsNullOrWhiteSpace(config["Email:PerDay"]) && (!int.TryParse(config["Email:PerDay"], NumberStyles.None, CultureInfo.InvariantCulture, out perDay) || perDay < 1))
        {
            problems.Add($"Email:PerDay is \"{config["Email:PerDay"]}\". It is the most emails a day, at least 1.");
            perDay = 100;
        }

        MailAddress? from = null;
        if (host is null)
        {
            // Half the settings would leave someone thinking mail goes out when it doesn't.
            var set = new[] { ("UserName", userName), ("Password", password), ("From", fromText) }
                .Where(s => s.Item2 is not null).Select(s => $"Email:Smtp:{s.Item1}").ToList();
            if (set.Count > 0)
            {
                problems.Add($"{string.Join(", ", set)} {(set.Count == 1 ? "is" : "are")} set, but Email:Smtp:Host is not. " +
                    "Set the mail server's host too, or take the others out to send no email.");
            }
        }
        else
        {
            if (host.Contains("://", StringComparison.Ordinal) || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            {
                problems.Add($"Email:Smtp:Host is \"{host}\". It is the mail server's name alone, such as smtp.resend.com.");
            }

            if (fromText is null)
            {
                problems.Add("Email:Smtp:From is not set. It is the address emails come from, such as " +
                    "Lapillos <lapillos@example.com>.");
            }
            else if (!MailAddress.TryCreate(fromText, out from))
            {
                problems.Add($"Email:Smtp:From is \"{fromText}\". It is an address, such as Lapillos <lapillos@example.com>.");
            }

            if ((userName is null) != (password is null))
            {
                problems.Add("Email:Smtp:UserName and Email:Smtp:Password go together: set both, or neither for a mail " +
                    "server that needs no sign-in.");
            }

            if (tls == SmtpTls.None && !IsThisComputer(host))
            {
                problems.Add($"Email:Smtp:Tls is None, so mail to {host} would go unencrypted. None is only for a test mail " +
                    "server on this computer, at localhost or 127.0.0.1. Use StartTls.");
            }
        }

        return new EmailSettings
        {
            Host = host,
            Port = port,
            UserName = userName,
            Password = password,
            From = from,
            Tls = tls,
            PerDay = perDay,
        }.WithProblems(problems);
    }

    private static bool IsThisComputer(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1";

    private EmailSettings WithProblems(IEnumerable<string> found)
    {
        problems.AddRange(found);
        return this;
    }
}

/// <summary>An email to one address, in plain text.</summary>
public sealed record EmailMessage(string To, string Subject, string Text);

/// <summary>What sends email. The server's tests use one that keeps what it is given.</summary>
public interface IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>
/// Sends email through the mail server in <see cref="EmailSettings"/>, with .NET's own <see cref="SmtpClient"/>, which
/// can do STARTTLS but not TLS from the first byte.
/// </summary>
public sealed class SmtpEmailSender(EmailSettings settings) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (!settings.Enabled)
        {
            throw new InvalidOperationException("Email:Smtp:Host is not set, so no email can be sent.");
        }

        // Tls=None is refused at start for any host but this computer's: it is for a test server, such as Mailpit.
#pragma warning disable S5332
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = settings.Tls == SmtpTls.StartTls,
            Timeout = 30_000,
        };
#pragma warning restore S5332
        if (settings.UserName is not null)
        {
            client.Credentials = new NetworkCredential(settings.UserName, settings.Password);
        }

        using var mail = new MailMessage(settings.From!, new MailAddress(message.To))
        {
            Subject = message.Subject,
            Body = message.Text,
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8,
        };
        // Sent by the server, not a person: mail programs then send no out-of-office replies to it.
        mail.Headers.Add("Auto-Submitted", "auto-generated");
        await client.SendMailAsync(mail, ct);
    }
}

/// <summary>Which limit on email a request reached.</summary>
public enum EmailLimitReached
{
    None,
    Address,
    Client,
    Day,
}

/// <summary>
/// The limits on email: links asked for per address and per client, and emails a day for the whole app. Each is counted
/// in memory, so a restart starts them afresh.
/// </summary>
public sealed class EmailLimits : IDisposable
{
    public const int PerAddress = 3;
    public static readonly TimeSpan AddressWindow = TimeSpan.FromMinutes(15);
    public const int PerClient = 10;
    public static readonly TimeSpan ClientWindow = TimeSpan.FromHours(1);

    private readonly PartitionedRateLimiter<string> addresses = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetSlidingWindowLimiter(address, _ => Window(PerAddress, AddressWindow, 3)));

    private readonly PartitionedRateLimiter<string> clients = PartitionedRateLimiter.Create<string, string>(client =>
        RateLimitPartition.GetSlidingWindowLimiter(client, _ => Window(PerClient, ClientWindow, 6)));

    private readonly SlidingWindowRateLimiter day;

    public EmailLimits(EmailSettings settings) => day = new(Window(settings.PerDay, TimeSpan.FromDays(1), 24));

    /// <summary>
    /// Counts a request for a sign-in link against its client and its address, and checks that the day has room for
    /// another email, without counting one: whether an email goes out depends on whether the address is a Person's,
    /// which the answer mustn't show.
    /// </summary>
    /// <returns>The limit reached, if any, and when to try again.</returns>
    public (EmailLimitReached Reached, TimeSpan RetryAfter) Ask(string address, string client)
    {
        using (var lease = clients.AttemptAcquire(client))
        {
            if (!lease.IsAcquired)
            {
                return (EmailLimitReached.Client, RetryAfter(lease, ClientWindow / 6));
            }
        }

        using (var lease = addresses.AttemptAcquire(address.ToLowerInvariant()))
        {
            if (!lease.IsAcquired)
            {
                return (EmailLimitReached.Address, RetryAfter(lease, AddressWindow / 3));
            }
        }

        return DayHasRoom() ? (EmailLimitReached.None, TimeSpan.Zero) : (EmailLimitReached.Day, TimeSpan.FromHours(1));
    }

    /// <summary>Whether the day has room for another email, without counting one.</summary>
    public bool DayHasRoom() => day.GetStatistics()?.CurrentAvailablePermits > 0;

    /// <summary>Counts one email against the day, just before it is sent.</summary>
    /// <returns>False when the day has none left: the email isn't sent.</returns>
    public bool TakeOneForTheDay()
    {
        using var lease = day.AttemptAcquire();
        return lease.IsAcquired;
    }

    private static SlidingWindowRateLimiterOptions Window(int permits, TimeSpan window, int segments) => new()
    {
        PermitLimit = permits,
        Window = window,
        SegmentsPerWindow = segments,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    private static TimeSpan RetryAfter(RateLimitLease lease, TimeSpan fallback) =>
        lease.TryGetMetadata(MetadataName.RetryAfter, out var after) && after > TimeSpan.Zero ? after : fallback;

    public void Dispose()
    {
        addresses.Dispose();
        clients.Dispose();
        day.Dispose();
    }
}

/// <summary>
/// Sends the emails that mustn't hold up the answer, one after another: a sign-in link asked for, which is looked up and
/// sent here, so that the answer, and how long it takes, says nothing about who has an account.
/// </summary>
public sealed class EmailOutbox(IServiceScopeFactory scopes, ILogger<EmailOutbox> log) : BackgroundService
{
    // Far more than the limits let in; past this, new requests are dropped rather than held in memory.
    private readonly Channel<string> signInRequests = Channel.CreateBounded<string>(
        new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <summary>Asks for a sign-in link to be emailed to this address, if it is a Person's.</summary>
    public void AskForSignInLink(string address)
    {
        if (!signInRequests.Writer.TryWrite(address))
        {
            log.LogWarning("Too many sign-in links asked for at once: one was dropped");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (string address in signInRequests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SignInEmails>().SendSignInLinkAsync(address, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // Not the address, which may be nobody's: who asked for what isn't the log's business.
                log.LogError(e, "A sign-in link couldn't be emailed");
            }
        }
    }
}

/// <summary>Why an email the admin asked for wasn't sent.</summary>
public enum EmailNotSent
{
    /// <summary>Email isn't set up: <c>Email:Smtp:Host</c> isn't set.</summary>
    NoEmail,

    /// <summary>The app has sent as many emails as it may in a day.</summary>
    TooManyEmails,

    /// <summary>The mail server refused it, or couldn't be reached. The server's log says why.</summary>
    SendFailed,
}

/// <summary>The emails the sign-in sends: invites, and sign-in links asked for.</summary>
public sealed class SignInEmails(
    LapillosDb db, IEmailSender sender, EmailSettings email, EmailLimits limits, SignInSettings settings, TimeProvider time,
    ILogger<SignInEmails> log)
{
    /// <summary>How long an emailed sign-in link works.</summary>
    public static readonly TimeSpan EmailedLinkLasts = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Emails a sign-in link to the Person with this address, if there is one who isn't removed and email can go out.
    /// A newer link stops older unused emailed ones working: they are deleted, so they answer <c>linkUnknown</c>.
    /// </summary>
    /// <returns>Whether an email was sent.</returns>
    public async Task<bool> SendSignInLinkAsync(string address, CancellationToken ct)
    {
        if (settings.Mode != SignInMode.Links || !email.Enabled)
        {
            return false;
        }

        var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Email == address && p.RemovedAt == null, ct);
        if (person is null)
        {
            return false;
        }

        if (!limits.TakeOneForTheDay())
        {
            log.LogWarning("A sign-in link wasn't emailed: the app has sent its {PerDay} emails for the day", email.PerDay);
            return false;
        }

        var now = time.GetUtcNow().UtcDateTime;
        string token = Tokens.New();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.SignInLinks.Where(l => l.PersonId == person.Id && l.Kind == SignInLinkKind.Emailed && l.UsedAt == null)
                .ExecuteDeleteAsync(ct);
            db.SignInLinks.Add(new SignInLink
            {
                Id = Guid.CreateVersion7(),
                TokenHash = Tokens.Hash(token),
                PersonId = person.Id,
                Kind = SignInLinkKind.Emailed,
                CreatedAt = now,
                ExpiresAt = now + EmailedLinkLasts,
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        await sender.SendAsync(SignInLinkMessage(person.Email!, settings.Link("sign-in", token)), ct);
        return true;
    }

    /// <summary>Emails an invite's link to its address, now, so that the admin hears whether it went.</summary>
    /// <returns>Null when it was sent, otherwise why not.</returns>
    public async Task<EmailNotSent?> SendInviteAsync(
        string to, string link, PersonRole role, string invitedBy, int days, CancellationToken ct)
    {
        if (!email.Enabled)
        {
            return EmailNotSent.NoEmail;
        }

        if (!limits.TakeOneForTheDay())
        {
            return EmailNotSent.TooManyEmails;
        }

        try
        {
            await sender.SendAsync(InviteMessage(to, link, role, invitedBy, days), ct);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "An invite couldn't be emailed through {Host}", email.Host);
            return EmailNotSent.SendFailed;
        }
    }

    /// <summary>The sign-in link's email: what it is, how long it works, and that it can be ignored.</summary>
    public static EmailMessage SignInLinkMessage(string to, string link) => new(to, "Your link to sign in to Lapillos",
        $"""
        Someone asked for a link to sign in to Lapillos as {to}. Open this link, then press the button on the page to sign in:

        {link}

        It works once, for the next {(int)EmailedLinkLasts.TotalMinutes} minutes.

        If you didn't ask for it, you can ignore this email. Nobody can sign in without the link. Replies to this email aren't read.
        """);

    /// <summary>The invite's email: who invited them, as what, how long it works, and that it can be ignored.</summary>
    public static EmailMessage InviteMessage(string to, string link, PersonRole role, string invitedBy, int days)
    {
        string who = Readers.Tidy(invitedBy) ?? "An admin";
        string asWhat = role == PersonRole.Admin ? "an admin" : "a reader";
        string lasts = days == 1 ? "the next day" : $"the next {days} days";
        return new(to, $"{who} invited you to Lapillos",
            $"""
            {who} invited you to Lapillos as {asWhat}. Open this link, then press the button on the page to join:

            {link}

            It works once, for {lasts}.

            If you weren't expecting it, you can ignore this email. Replies to this email aren't read.
            """);
    }
}

public static class EmailServices
{
    public static IServiceCollection AddEmail(this IServiceCollection services, EmailSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton<EmailLimits>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<EmailOutbox>();
        services.AddHostedService(s => s.GetRequiredService<EmailOutbox>());
        services.AddScoped<SignInEmails>();
        return services;
    }

    /// <summary>
    /// Who is asking, for the limit per client: the visitor's address that Cloudflare's tunnel passes on in
    /// <c>CF-Connecting-IP</c>, when the request came through the tunnel, which runs on this computer; otherwise the
    /// connection's own address. A request from anywhere else can't choose its address by sending the header.
    /// </summary>
    public static string ClientOf(HttpContext http)
    {
        var remote = http.Connection.RemoteIpAddress;
        if (remote is { IsIPv4MappedToIPv6: true })
        {
            remote = remote.MapToIPv4();
        }

        if (remote is not null && IPAddress.IsLoopback(remote)
            && IPAddress.TryParse(http.Request.Headers["CF-Connecting-IP"].ToString().Trim(), out var visitor))
        {
            return visitor.ToString();
        }

        return remote?.ToString() ?? "unknown";
    }
}
