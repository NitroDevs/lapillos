using System.Net;
using System.Text.Json;
using System.Threading.Channels;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// The sign-in's emails: sign-in links asked for, invites an admin sends, the limits on asking, and the settings for the
/// mail server. A sender that keeps what it is given stands in for the mail server.
/// </summary>
public sealed class EmailTests : IAsyncDisposable
{
    private const string Links = "http://127.0.0.1";

    private static readonly string[] Smtp =
        ["--Email:Smtp:Host", "localhost", "--Email:Smtp:Port", "1025", "--Email:Smtp:Tls", "None",
            "--Email:Smtp:From", "Lapillos <lapillos@example.com>"];

    private readonly LogRecorder logs = new();
    private readonly Clock clock = new();
    private readonly Mailbox mailbox = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_person_asks_for_a_link_by_email_and_signs_in_with_it()
    {
        var app = await StartWithAdminAsync();
        await AddReaderAsync(app, "Bea", "bea@example.com");
        var bea = NewClient(app);

        var status = await GetJsonAsync(bea, "/api/sign-in");
        var asked = await bea.PostAsJsonAsync("/api/sign-in/email", new { email = " BEA@example.com " });
        var mail = await mailbox.NextAsync();
        var signedIn = await GetJsonAsync(bea, "/api/sign-in/link", new { token = TokenIn(mail.Text) });
        var sessions = await GetJsonAsync(bea, "/api/me/sessions");

        Assert.True(status.GetProperty("emailLinks").GetBoolean());
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        Assert.Equal(("bea@example.com", "Your link to sign in to Lapillos"), (mail.To, mail.Subject));
        Assert.Contains($"{Links}/sign-in#", mail.Text);
        Assert.Contains("for the next 15 minutes", mail.Text);
        Assert.Contains("you can ignore this email", mail.Text);
        Assert.Equal(("Bea", true), (signedIn.GetProperty("name").GetString(), signedIn.GetProperty("emailConfirmed").GetBoolean()));
        // One from accepting the invite, and this one.
        Assert.Equal([false, true], sessions.EnumerateArray().Select(s => s.GetProperty("current").GetBoolean()).Order());
    }

    [Fact]
    public async Task Asking_for_an_address_nobody_has_answers_the_same_and_sends_nothing()
    {
        var app = await StartWithAdminAsync();
        var stranger = NewClient(app);

        var nobody = await stranger.PostAsJsonAsync("/api/sign-in/email", new { email = "nobody@example.com" });
        // The outbox sends in order, so the next email shows that nothing went to the first address.
        var ada = await stranger.PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });
        var mail = await mailbox.NextAsync();

        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Accepted), (nobody.StatusCode, ada.StatusCode));
        Assert.Equal(await nobody.Content.ReadAsStringAsync(), await ada.Content.ReadAsStringAsync());
        Assert.Equal("ada@example.com", mail.To);
    }

    [Fact]
    public async Task A_removed_person_is_sent_no_link()
    {
        var app = await StartWithAdminAsync();
        await AddReaderAsync(app, "Bea", "bea@example.com");
        var id = (await GetJsonAsync(app.Client, "/api/admin/people"))[1].GetProperty("id").GetGuid();
        await app.Client.DeleteAsync($"/api/admin/people/{id}");

        await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email = "bea@example.com" });
        await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });

        Assert.Equal("ada@example.com", (await mailbox.NextAsync()).To);
    }

    [Fact]
    public async Task A_newer_emailed_link_stops_the_older_one_working()
    {
        var app = await StartWithAdminAsync();
        var me = NewClient(app);
        await me.PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });
        string first = TokenIn((await mailbox.NextAsync()).Text);
        await me.PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });
        string second = TokenIn((await mailbox.NextAsync()).Text);

        var old = await me.PostAsJsonAsync("/api/sign-in/link", new { token = first });
        var newer = await me.PostAsJsonAsync("/api/sign-in/link", new { token = second });
        var again = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = second });

        Assert.Equal("linkUnknown", await CodeAsync(old));
        Assert.Equal(HttpStatusCode.OK, newer.StatusCode);
        Assert.Equal((HttpStatusCode.Gone, "linkUsed"), (again.StatusCode, await CodeAsync(again)));
    }

    [Fact]
    public async Task An_emailed_link_runs_out_after_15_minutes_but_a_copied_one_lasts_a_day()
    {
        var app = await StartWithAdminAsync();
        await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });
        string emailed = TokenIn((await mailbox.NextAsync()).Text);
        var adaId = (await GetJsonAsync(app.Client, "/api/me")).GetProperty("id").GetGuid();
        string copied = (await GetJsonAsync(app.Client, $"/api/admin/people/{adaId}/sign-in-link", new { }))
            .GetProperty("link").GetString()!.Split('#')[1];
        clock.Now += TimeSpan.FromMinutes(16);

        var late = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = emailed });
        var fine = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = copied });

        Assert.Equal((HttpStatusCode.Gone, "linkExpired"), (late.StatusCode, await CodeAsync(late)));
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [Fact]
    public async Task An_address_may_ask_three_times_in_15_minutes()
    {
        var app = await StartWithAdminAsync();
        List<HttpResponseMessage> answers = [];
        // Each from its own visitor, through the tunnel, so that only the limit per address is reached.
        for (int i = 0; i < 4; i++)
        {
            answers.Add(await AskAsync(app, "Ada@Example.com", $"203.0.113.{i + 1}"));
        }

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests],
            answers.Select(a => a.StatusCode));
        Assert.Equal("tooManyEmails", await CodeAsync(answers[3]));
        Assert.True(answers[3].Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    [Fact]
    public async Task A_client_may_ask_ten_times_an_hour_whatever_the_addresses()
    {
        var app = await StartWithAdminAsync();
        List<HttpStatusCode> answers = [];
        for (int i = 0; i < 11; i++)
        {
            answers.Add((await AskAsync(app, $"someone{i}@example.com", "198.51.100.7")).StatusCode);
        }

        var elsewhere = await AskAsync(app, "someone@example.com", "198.51.100.8");

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Accepted, 10), HttpStatusCode.TooManyRequests], answers);
        Assert.Equal(HttpStatusCode.Accepted, elsewhere.StatusCode);
    }

    [Fact]
    public void The_visitors_address_from_the_tunnel_is_believed_only_from_this_computer()
    {
        static HttpContext Request(string remote, string? header)
        {
            var http = new DefaultHttpContext();
            http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
            if (header is not null)
            {
                http.Request.Headers["CF-Connecting-IP"] = header;
            }

            return http;
        }

        Assert.Equal("203.0.113.9", EmailServices.ClientOf(Request("127.0.0.1", "203.0.113.9")));
        Assert.Equal("2001:db8::1", EmailServices.ClientOf(Request("::1", "2001:db8::1")));
        Assert.Equal("192.168.1.20", EmailServices.ClientOf(Request("192.168.1.20", "203.0.113.9")));
        Assert.Equal("192.168.1.20", EmailServices.ClientOf(Request("::ffff:192.168.1.20", null)));
        Assert.Equal("127.0.0.1", EmailServices.ClientOf(Request("127.0.0.1", "not an address")));
    }

    [Fact]
    public async Task The_app_sends_no_more_emails_a_day_than_its_limit()
    {
        var app = await StartWithAdminAsync("--Email:PerDay", "1");

        var first = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "bea@example.com", send = true });
        var second = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "cy@example.com", send = true });
        var asked = await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });

        Assert.True(first.GetProperty("sent").GetBoolean());
        Assert.Equal((false, "tooManyEmails"), (second.GetProperty("sent").GetBoolean(), second.GetProperty("notSent").GetString()));
        // The invite is still made, to copy instead.
        Assert.StartsWith($"{Links}/invite#", second.GetProperty("link").GetString());
        Assert.Equal((HttpStatusCode.TooManyRequests, "tooManyEmails"), (asked.StatusCode, await CodeAsync(asked)));
        Assert.Single(mailbox.Sent);
    }

    [Fact]
    public async Task An_admin_emails_an_invite_and_its_link_lets_them_join()
    {
        var app = await StartWithAdminAsync();

        var made = await GetJsonAsync(app.Client, "/api/admin/invites",
            new { role = "admin", email = "bea@example.com", send = true, days = 3, note = "Bea from work" });
        var mail = await mailbox.NextAsync();
        var bea = NewClient(app);
        var joined = await GetJsonAsync(bea, "/api/invites/accept", new { token = TokenIn(mail.Text), name = "Bea" });

        Assert.Equal((true, JsonValueKind.Null), (made.GetProperty("sent").GetBoolean(), made.GetProperty("notSent").ValueKind));
        Assert.Equal(("bea@example.com", "Ada invited you to Lapillos"), (mail.To, mail.Subject));
        Assert.Contains("Ada invited you to Lapillos as an admin.", mail.Text);
        Assert.Contains(made.GetProperty("link").GetString()!, mail.Text);
        Assert.Contains("for the next 3 days", mail.Text);
        // The note is the admin's own label, not for the person invited.
        Assert.DoesNotContain("Bea from work", mail.Text);
        Assert.Equal(("bea@example.com", "admin"), (joined.GetProperty("email").GetString(), joined.GetProperty("role").GetString()));
    }

    [Fact]
    public async Task An_invite_is_emailed_again_with_a_new_link()
    {
        var app = await StartWithAdminAsync();
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "bea@example.com", days = 7 });
        var id = made.GetProperty("invite").GetProperty("id").GetGuid();
        clock.Now += TimeSpan.FromDays(2.5);

        var again = await GetJsonAsync(app.Client, $"/api/admin/invites/{id}/link", new { send = true });
        var mail = await mailbox.NextAsync();
        var noAddress = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var refused = await app.Client.PostAsJsonAsync(
            $"/api/admin/invites/{noAddress.GetProperty("invite").GetProperty("id").GetGuid()}/link", new { send = true });

        Assert.False(made.GetProperty("sent").GetBoolean());
        Assert.True(again.GetProperty("sent").GetBoolean());
        Assert.Contains(again.GetProperty("link").GetString()!, mail.Text);
        Assert.Contains("for the next 4 days", mail.Text);
        Assert.Equal((HttpStatusCode.BadRequest, "emailInvalid"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task An_invite_to_send_needs_an_address()
    {
        var app = await StartWithAdminAsync();

        var refused = await app.Client.PostAsJsonAsync("/api/admin/invites", new { role = "reader", send = true });

        Assert.Equal((HttpStatusCode.BadRequest, "emailInvalid"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(0, (await GetJsonAsync(app.Client, "/api/admin/invites")).GetArrayLength());
    }

    [Fact]
    public async Task An_invite_the_mail_server_refuses_is_still_made_to_copy()
    {
        mailbox.Refuses = true;
        var app = await StartWithAdminAsync();

        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "bea@example.com", send = true });

        Assert.Equal((false, "sendFailed"), (made.GetProperty("sent").GetBoolean(), made.GetProperty("notSent").GetString()));
        Assert.Equal("open", made.GetProperty("invite").GetProperty("state").GetString());
    }

    [Fact]
    public async Task Without_a_mail_server_nothing_is_emailed()
    {
        var app = await StartWithAdminAsync(smtp: false);

        var status = await GetJsonAsync(NewClient(app), "/api/sign-in");
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "bea@example.com", send = true });
        var asked = await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });

        Assert.False(status.GetProperty("emailLinks").GetBoolean());
        Assert.Equal((false, "noEmail"), (made.GetProperty("sent").GetBoolean(), made.GetProperty("notSent").GetString()));
        Assert.Equal((HttpStatusCode.Conflict, "notInThisMode"), (asked.StatusCode, await CodeAsync(asked)));
        Assert.Empty(mailbox.Sent);
    }

    [Fact]
    public async Task Sign_in_links_are_emailed_only_in_links_mode()
    {
        var app = await StartAsync([.. Smtp]);

        var status = await GetJsonAsync(app.Client, "/api/sign-in");
        var asked = await app.Client.PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });

        Assert.False(status.GetProperty("emailLinks").GetBoolean());
        Assert.Equal((HttpStatusCode.Conflict, "notInThisMode"), (asked.StatusCode, await CodeAsync(asked)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("Ada <ada@example.com>")]
    public async Task Asking_needs_an_address(string email)
    {
        var app = await StartWithAdminAsync();

        var asked = await NewClient(app).PostAsJsonAsync("/api/sign-in/email", new { email });

        Assert.Equal((HttpStatusCode.BadRequest, "emailInvalid"), (asked.StatusCode, await CodeAsync(asked)));
    }

    [Fact]
    public async Task Asking_for_a_link_needs_the_header_the_web_app_sends()
    {
        var app = await StartWithAdminAsync();
        using var plain = new HttpClient { BaseAddress = app.Client.BaseAddress };

        var asked = await plain.PostAsJsonAsync("/api/sign-in/email", new { email = "ada@example.com" });

        Assert.Equal((HttpStatusCode.Forbidden, "requestRefused"), (asked.StatusCode, await CodeAsync(asked)));
    }

    [Theory]
    [InlineData(new[] { "Email:Smtp:From=a@example.com" }, "Email:Smtp:From is set, but Email:Smtp:Host is not")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com" }, "Email:Smtp:From is not set")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=Lapillos", }, "Email:Smtp:From is \"Lapillos\"")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=a@example.com", "Email:Smtp:UserName=resend" },
        "Email:Smtp:UserName and Email:Smtp:Password go together")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=a@example.com", "Email:Smtp:Tls=None" },
        "only for a test mail server on this computer")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=a@example.com", "Email:Smtp:Tls=Ssl" },
        "Email:Smtp:Tls is \"Ssl\"")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=a@example.com", "Email:Smtp:Port=465" },
        "Email:Smtp:Port is 465")]
    [InlineData(new[] { "Email:Smtp:Host=smtp.resend.com", "Email:Smtp:From=a@example.com", "Email:Smtp:Port=many" },
        "Email:Smtp:Port is \"many\"")]
    [InlineData(new[] { "Email:Smtp:Host=https://smtp.resend.com", "Email:Smtp:From=a@example.com" },
        "Email:Smtp:Host is \"https://smtp.resend.com\"")]
    [InlineData(new[] { "Email:PerDay=0" }, "Email:PerDay is \"0\"")]
    public void Settings_that_would_send_wrongly_are_refused(string[] settings, string message)
    {
        var problems = EmailSettings.Read(Config(settings)).Problems().ToList();

        Assert.Contains(problems, p => p.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void A_mail_server_with_a_sign_in_and_starttls_is_accepted()
    {
        var settings = EmailSettings.Read(Config(["Email:Smtp:Host=smtp.postmarkapp.com", "Email:Smtp:UserName=token",
            "Email:Smtp:Password= token ", "Email:Smtp:From=Lapillos <lapillos@example.com>"]));

        Assert.Empty(settings.Problems());
        Assert.Equal((587, SmtpTls.StartTls, " token ", "lapillos@example.com", 100),
            (settings.Port, settings.Tls, settings.Password, settings.From!.Address, settings.PerDay));
        Assert.True(settings.Enabled);
        Assert.False(EmailSettings.Read(Config([])).Enabled);
    }

    [Fact]
    public async Task The_server_wont_start_with_half_the_mail_settings()
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync("--Email:Smtp:Host", "localhost"));

        Assert.Contains("Email:Smtp:From is not set", refused.Message);
    }

    private static IConfiguration Config(string[] settings) => new ConfigurationBuilder()
        .AddInMemoryCollection(settings.Select(s => s.Split('=', 2)).Select(s => new KeyValuePair<string, string?>(s[0], s[1])))
        .Build();

    private Task<HttpResponseMessage> AskAsync(RunningApp app, string email, string visitor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/sign-in/email") { Content = JsonContent.Create(new { email }) };
        request.Headers.Add("CF-Connecting-IP", visitor);
        return app.Client.SendAsync(request);
    }

    /// <summary>The token of the one link in an email's text.</summary>
    private static string TokenIn(string text) =>
        text.Split(['\n', ' '], StringSplitOptions.TrimEntries).Single(w => w.StartsWith(Links + "/", StringComparison.Ordinal))
            .Split('#')[1];

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<TimeProvider>(clock).AddSingleton<ILoggerProvider>(logs).AddSingleton<IEmailSender>(mailbox),
            settings);
        apps.Add(app);
        return app;
    }

    /// <summary>A server in Links mode, sending email unless told not to, whose own client is Ada, the first admin.</summary>
    private async Task<RunningApp> StartWithAdminAsync(params string[] more) => await StartWithAdminAsync(true, more);

    private async Task<RunningApp> StartWithAdminAsync(bool smtp, params string[] more)
    {
        var app = await StartAsync(["--SignIn:Mode", "Links", "--SignIn:PublicUrl", Links, .. smtp ? Smtp : [], .. more]);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task AddReaderAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        await GetJsonAsync(NewClient(app), "/api/invites/accept",
            new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
    }

    private HttpClient NewClient(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        return client;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    /// <summary>Stands in for the mail server: keeps each email, in the order sent.</summary>
    private sealed class Mailbox : IEmailSender
    {
        private readonly Channel<EmailMessage> arrived = Channel.CreateUnbounded<EmailMessage>();
        public List<EmailMessage> Sent { get; } = [];
        public bool Refuses { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (Refuses)
            {
                throw new System.Net.Mail.SmtpException("The mail server said no.");
            }

            lock (Sent)
            {
                Sent.Add(message);
            }

            arrived.Writer.TryWrite(message);
            return Task.CompletedTask;
        }

        public async Task<EmailMessage> NextAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await arrived.Reader.ReadAsync(timeout.Token);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
