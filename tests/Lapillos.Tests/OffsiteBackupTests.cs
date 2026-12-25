using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// Copies of the database in S3-compatible storage. The storage can't be reached from tests, so a bucket kept in memory
/// stands in for it, answering as S3's API does.
/// </summary>
public sealed class OffsiteBackupTests : IAsyncDisposable
{
    private const string Endpoint = "https://0123456789abcdef.r2.cloudflarestorage.com";
    private const string Bucket = "lapillos-backups";

    private readonly FakeStorage storage = new();
    private readonly Clock clock = new();
    private RunningApp? started;

    public async ValueTask DisposeAsync()
    {
        if (started is not null)
        {
            await started.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_copy_is_the_whole_database_compressed_and_named_for_when_it_was_made()
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);

        var next = await Backup(app).RunAsync(CancellationToken.None);

        Assert.Equal(
            [$"lapillos/lapillos-{clock.Now:yyyyMMdd-HHmmss}Z.db.gz", $"lapillos/lapillos-{clock.Now:yyyyMMdd-HHmmss}Z.files.sha256"],
            storage.Files.Keys);
        byte[] copy = Assert.Single(storage.Copies).Value;
        Assert.Equal(TimeSpan.FromDays(1), next);
        Assert.Equal(1L, await CountJourneysAsync(copy));
    }

    [Fact]
    public async Task A_copy_keeps_the_databases_version_so_that_putting_it_back_is_checked_too()
    {
        var app = await StartAsync();

        await Backup(app).RunAsync(CancellationToken.None);

        Assert.Equal(DataVersion.Current, await ReadAsync(Assert.Single(storage.Copies).Value, "PRAGMA user_version"));
    }

    [Fact]
    public async Task No_copy_is_made_of_a_database_the_server_holds()
    {
        string database = Path.Combine(Path.GetTempPath(), $"lapillos-held-{Guid.NewGuid()}.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={database};Pooling=false"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE Journeys (Id TEXT)";
                await command.ExecuteNonQueryAsync();
            }
            var app = await StartAsync("--Database:Path", database);

            var wait = await Backup(app).RunAsync(CancellationToken.None);

            Assert.Empty(storage.Files);
            Assert.Equal(OffsiteBackup.RetryAfter, wait);
            Assert.False(File.Exists(database + "-wal"));
        }
        finally
        {
            await DisposeAsync();
            started = null;
            SqliteConnection.ClearAllPools();
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(database) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public async Task The_next_copy_waits_until_the_newest_in_the_bucket_is_a_day_old()
    {
        var app = await StartAsync();
        await Backup(app).RunAsync(CancellationToken.None);

        clock.Now += TimeSpan.FromHours(20);
        // As after a restart: the newest copy is found in the bucket.
        var wait = await Backup(app).RunAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromHours(4), wait);
        Assert.Single(storage.Copies);

        clock.Now += wait;
        await Backup(app).RunAsync(CancellationToken.None);
        Assert.Equal(2, storage.Copies.Count());
    }

    [Fact]
    public async Task Only_the_newest_copies_are_kept_and_nothing_else_in_the_bucket_is_touched()
    {
        storage.PageSize = 2;
        storage.Files["lapillos/notes.txt"] = [1];
        storage.Files["lapillos/lapillos-before.db.gz"] = [2];
        storage.Files["elsewhere/lapillos-20200101-000000Z.db.gz"] = [3];
        var app = await StartAsync("--Backup:Keep", "2");

        // A list left by a copy that was cut off before its database was put.
        storage.Files["lapillos/lapillos-20261201-000000Z.files.sha256"] = [];

        var made = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            await Backup(app).RunAsync(CancellationToken.None);
            made.Add($"lapillos/lapillos-{clock.Now:yyyyMMdd-HHmmss}Z.db.gz");
            clock.Now += TimeSpan.FromDays(1);
        }

        Assert.Equal(
            ["elsewhere/lapillos-20200101-000000Z.db.gz", .. made[2..].SelectMany(m => new[] { m, m.Replace(".db.gz", ".files.sha256", StringComparison.Ordinal) }),
                "lapillos/lapillos-before.db.gz", "lapillos/notes.txt"],
            storage.Files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_old_copy_that_cant_be_deleted_doesnt_stop_the_new_one()
    {
        var app = await StartAsync("--Backup:Keep", "1");
        await Backup(app).RunAsync(CancellationToken.None);
        storage.RefuseDeletes = true;
        clock.Now += TimeSpan.FromDays(1);

        Assert.Equal(TimeSpan.FromDays(1), await Backup(app).RunAsync(CancellationToken.None));
        Assert.Equal(2, storage.Copies.Count());
    }

    [Fact]
    public async Task A_refusal_from_the_storage_is_said_with_its_reason()
    {
        storage.Refuse = "AccessDenied";
        var app = await StartAsync();

        var failed = await Assert.ThrowsAsync<HttpRequestException>(() => Backup(app).RunAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, failed.StatusCode);
        Assert.Contains("AccessDenied", failed.Message);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task Each_request_is_signed_path_style_with_its_bodys_hash()
    {
        var app = await StartAsync();

        await Backup(app).RunAsync(CancellationToken.None);

        Assert.Equal(["GET", "PUT", "PUT"], storage.Requests.Select(r => r.Method));
        foreach (var request in storage.Requests)
        {
            Assert.StartsWith($"{Endpoint}/{Bucket}", request.Address);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(request.Body)), request.ContentHash);
            Assert.StartsWith($"AWS4-HMAC-SHA256 Credential=backup-key/{clock.Now:yyyyMMdd}/auto/s3/aws4_request,", request.Authorization);
            Assert.DoesNotContain("backup-secret", request.Authorization);
        }
    }

    [Fact]
    public async Task Off_unless_turned_on()
    {
        await using var app = await RunningApp.StartAsync();

        Assert.Null(app.Services.GetService<OffsiteBackup>());
        Assert.False(app.Services.GetRequiredService<BackupSettings>().Enabled);
    }

    [Theory]
    [InlineData("Backup:Endpoint", "", "Backup:Endpoint is not set")]
    [InlineData("Backup:Endpoint", "http://0123456789abcdef.r2.cloudflarestorage.com", "is not an https address")]
    [InlineData("Backup:Bucket", "", "Backup:Bucket is not set")]
    [InlineData("Backup:AccessKeyId", "", "Backup:AccessKeyId is not set")]
    [InlineData("Backup:SecretAccessKey", "", "Backup:SecretAccessKey is not set")]
    [InlineData("Backup:Every", "00:10:00", "less than an hour")]
    [InlineData("Backup:Keep", "0", "At least one copy")]
    public async Task On_without_its_settings_stops_the_server_starting(string setting, string value, string message)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync($"--{setting}={value}"));

        Assert.Contains(message, refused.Message);
    }

    // AWS's own examples of Signature Version 4 for S3, with their example keys, from "Signature Calculations for the
    // Authorization Header: Transferring Payload in a Single Chunk" in the S3 API reference.
    private const string ExampleKeyId = "AKIAIOSFODNN7EXAMPLE";
    private const string ExampleSecret = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private const string Empty = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private static readonly DateTimeOffset ExampleDate = new(2013, 5, 24, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Signs_as_awss_example_of_getting_an_object()
    {
        string authorization = SigV4.Authorization("GET", "/test.txt", "", Headers(("range", "bytes=0-9")), Empty,
            ExampleDate, "us-east-1", ExampleKeyId, ExampleSecret);

        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request,"
            + "SignedHeaders=host;range;x-amz-content-sha256;x-amz-date,"
            + "Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41", authorization);
    }

    [Fact]
    public void Signs_as_awss_example_of_listing_objects()
    {
        string query = SigV4.CanonicalQuery([("prefix", "J"), ("max-keys", "2")]);

        string authorization = SigV4.Authorization("GET", "/", query, Headers(), Empty, ExampleDate, "us-east-1", ExampleKeyId, ExampleSecret);

        Assert.Equal("max-keys=2&prefix=J", query);
        Assert.EndsWith("Signature=34b48302e7b5fa45bde8084f4b7868a86f0a534bc59db6670ed5711ef69dc6f7", authorization);
    }

    [Fact]
    public void Signs_as_awss_example_of_putting_an_object()
    {
        const string hash = "44ce7dd67c959e0d3524ffac1771dfbba87d2b6b4b4e99e42034a8b803f8b072";
        var headers = Headers(("date", "Fri, 24 May 2013 00:00:00 GMT"), ("x-amz-storage-class", "REDUCED_REDUNDANCY"));
        headers["x-amz-content-sha256"] = hash;

        string authorization = SigV4.Authorization("PUT", "/" + SigV4.Escape("test$file.text"), "", headers, hash, ExampleDate,
            "us-east-1", ExampleKeyId, ExampleSecret);

        Assert.Equal(
            "AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request,"
            + "SignedHeaders=date;host;x-amz-content-sha256;x-amz-date;x-amz-storage-class,"
            + "Signature=98ad721746da40c64f1a55b78f14c238d841ea1380cd77a1b5971af0ece108bd", authorization);
    }

    [Theory]
    [InlineData("lapillos/lapillos-20261213-045254Z.db.gz", "lapillos%2Flapillos-20261213-045254Z.db.gz")]
    [InlineData("a b+c~d", "a%20b%2Bc~d")]
    [InlineData("é", "%C3%A9")]
    public void Escapes_as_signature_version_4_asks(string text, string escaped) => Assert.Equal(escaped, SigV4.Escape(text));

    private static SortedDictionary<string, string> Headers(params (string Name, string Value)[] more)
    {
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = "examplebucket.s3.amazonaws.com",
            ["x-amz-content-sha256"] = Empty,
            ["x-amz-date"] = "20130524T000000Z",
        };
        foreach (var (name, value) in more)
        {
            headers[name] = value;
        }

        return headers;
    }

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        started = await RunningApp.StartAsync(
            s => s.AddKeyedSingleton<HttpMessageHandler>(OffsiteBackup.Storage, storage).AddSingleton<TimeProvider>(clock),
            ["--Backup:Enabled", "true", "--Backup:Endpoint", Endpoint, "--Backup:Bucket", Bucket,
                "--Backup:AccessKeyId", "backup-key", "--Backup:SecretAccessKey", "backup-secret", .. settings]);
        return started;
    }

    private static OffsiteBackup Backup(RunningApp app) => app.Services.GetRequiredService<OffsiteBackup>();

    private static Task<long> CountJourneysAsync(byte[] compressed) => ReadAsync(compressed, "SELECT COUNT(*) FROM Journeys");

    private static async Task<long> ReadAsync(byte[] compressed, string query)
    {
        string file = Path.Combine(Path.GetTempPath(), $"lapillos-copy-{Guid.NewGuid()}.db");
        try
        {
            await using (var target = File.Create(file))
            await using (var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress))
            {
                await gzip.CopyToAsync(target);
            }

            await using var connection = new SqliteConnection($"Data Source={file};Pooling=false");
            await connection.OpenAsync();
            await using var count = connection.CreateCommand();
            count.CommandText = query;
            return (long)(await count.ExecuteScalarAsync())!;
        }
        finally
        {
            File.Delete(file);
        }
    }

    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 4, 52, 54, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A bucket in memory, answering path-style requests as S3's API does.</summary>
    internal sealed class FakeStorage : HttpMessageHandler
    {
        public SortedDictionary<string, byte[]> Files { get; } = [with(StringComparer.Ordinal)];
        public List<(string Method, string Address, byte[] Body, string ContentHash, string Authorization)> Requests { get; } = [];
        /// <summary>The copies of the database.</summary>
        public IEnumerable<KeyValuePair<string, byte[]>> Copies => Files.Where(f => f.Key.EndsWith(".db.gz", StringComparison.Ordinal));
        /// <summary>The Assets' files.</summary>
        public IEnumerable<KeyValuePair<string, byte[]>> Assets => Files.Where(f => f.Key.StartsWith("lapillos/assets/", StringComparison.Ordinal));
        /// <summary>What happens to a request before it is answered, by its method and key, such as a connection cut off.</summary>
        public Action<string, string>? Before { get; set; }
        public int PageSize { get; set; } = 1000;
        public string? Refuse { get; set; }
        public bool RefuseDeletes { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, body,
                request.Headers.GetValues("x-amz-content-sha256").Single(), request.Headers.GetValues("Authorization").Single()));

            if (Refuse is not null || (RefuseDeletes && request.Method == HttpMethod.Delete))
            {
                return Error(HttpStatusCode.Forbidden, Refuse ?? "AccessDenied");
            }

            string path = request.RequestUri.AbsolutePath;
            Assert.StartsWith($"/{Bucket}", path);
            string key = Uri.UnescapeDataString(path[(Bucket.Length + 1)..].TrimStart('/'));

            Before?.Invoke(request.Method.Method, key);
            if (request.Method == HttpMethod.Get && key.Length > 0)
            {
                return Files.TryGetValue(key, out byte[]? file)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }
                    : Error(HttpStatusCode.NotFound, "NoSuchKey");
            }

            if (request.Method == HttpMethod.Put)
            {
                Files[key] = body;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (request.Method == HttpMethod.Delete)
            {
                Files.Remove(key);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return List(HttpUtility.ParseQueryString(request.RequestUri.Query));
        }

        private HttpResponseMessage List(System.Collections.Specialized.NameValueCollection query)
        {
            Assert.Equal("2", query["list-type"]);
            string prefix = query["prefix"] ?? "";
            string? after = query["continuation-token"];
            var matching = Files.Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Where(f => after is null || string.CompareOrdinal(f.Key, after) > 0).ToList();
            var page = matching.Take(PageSize).ToList();
            bool truncated = matching.Count > page.Count;

            var xml = new StringBuilder($"""<?xml version="1.0" encoding="UTF-8"?><ListBucketResult xmlns="http://s3.amazonaws.com/doc/2006-03-01/"><Name>{Bucket}</Name><Prefix>{prefix}</Prefix><KeyCount>{page.Count}</KeyCount><IsTruncated>{(truncated ? "true" : "false")}</IsTruncated>""");
            if (truncated)
            {
                xml.Append($"<NextContinuationToken>{page[^1].Key}</NextContinuationToken>");
            }

            foreach (var (key, bytes) in page)
            {
                xml.Append($"<Contents><Key>{key}</Key><LastModified>{DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}</LastModified><Size>{bytes.Length}</Size></Contents>");
            }

            xml.Append("</ListBucketResult>");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml.ToString(), Encoding.UTF8, "application/xml") };
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string code) => new(status)
        {
            Content = new StringContent($"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{code}</Code><Message>Refused.</Message></Error>",
                Encoding.UTF8, "application/xml"),
        };
    }
}
