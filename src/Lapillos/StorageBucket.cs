using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Lapillos;

/// <summary>A file kept in a <see cref="StorageBucket"/>.</summary>
public record StoredFile(string Key, long Size, DateTimeOffset LastModified);

/// <summary>
/// A bucket of S3-compatible storage, such as Cloudflare R2: just enough of its API to put a file, get one, list files and
/// delete one. Addressed path-style, <c>endpoint/bucket/key</c>, and signed with AWS Signature Version 4, so that no AWS
/// package is needed.
/// </summary>
public sealed class StorageBucket(HttpClient http, Uri endpoint, string bucket, string region, string accessKeyId, string secretAccessKey, TimeProvider time)
{
#pragma warning disable S5332 // A name for S3's XML, never asked for.
    private static readonly XNamespace S3 = "http://s3.amazonaws.com/doc/2006-03-01/";
#pragma warning restore S5332

    /// <summary>Puts the file in the bucket under <paramref name="key"/>, replacing any file there.</summary>
    public async Task PutAsync(string key, string path, string contentType, CancellationToken ct)
    {
        string hash;
        await using (var read = File.OpenRead(path))
        {
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(read, ct));
        }

        await using var file = File.OpenRead(path);
        var content = new StreamContent(file);
        content.Headers.ContentType = new(contentType);
        content.Headers.ContentLength = file.Length;
        using var response = await SendAsync(HttpMethod.Put, ObjectPath(key), [], hash, content, ct);
        await EnsureAsync(response, $"put {key}", ct);
    }

    /// <summary>A small file, read whole, or nothing when the bucket has none under <paramref name="key"/>.</summary>
    public async Task<byte[]?> GetAsync(string key, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, ObjectPath(key), [], EmptyHash, null, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureAsync(response, $"get {key}", ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Every file whose key starts with <paramref name="prefix"/>, a page of 1000 at a time.</summary>
    public async Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken ct)
    {
        var files = new List<StoredFile>();
        string? next = null;
        do
        {
            var query = new List<(string, string)> { ("list-type", "2"), ("prefix", prefix) };
            if (next is not null)
            {
                query.Add(("continuation-token", next));
            }

            using var response = await SendAsync(HttpMethod.Get, BucketPath, query, EmptyHash, null, ct);
            await EnsureAsync(response, $"list {prefix}", ct);

            var page = XDocument.Parse(await response.Content.ReadAsStringAsync(ct)).Root!;
            files.AddRange(page.Elements(S3 + "Contents").Select(c => new StoredFile(
                (string)c.Element(S3 + "Key")!,
                (long?)c.Element(S3 + "Size") ?? 0,
                DateTimeOffset.Parse((string)c.Element(S3 + "LastModified")!, CultureInfo.InvariantCulture))));
            next = (string?)page.Element(S3 + "IsTruncated") == "true" ? (string?)page.Element(S3 + "NextContinuationToken") : null;
        }
        while (next is not null);
        return files;
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Delete, ObjectPath(key), [], EmptyHash, null, ct);
        await EnsureAsync(response, $"delete {key}", ct);
    }

    /// <summary>The SHA-256 of nothing, sent as the hash of a request without a body.</summary>
    private const string EmptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private string BucketPath => "/" + SigV4.Escape(bucket);

    private string ObjectPath(string key) => BucketPath + "/" + string.Join('/', key.Split('/').Select(SigV4.Escape));

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, List<(string Name, string Value)> query, string payloadHash, HttpContent? content,
        CancellationToken ct)
    {
        string basePath = endpoint.AbsolutePath.TrimEnd('/');
        string canonicalQuery = SigV4.CanonicalQuery(query);
        var address = new UriBuilder(endpoint) { Path = basePath + path, Query = canonicalQuery }.Uri;
        var request = new HttpRequestMessage(method, address) { Content = content };

        var now = time.GetUtcNow();
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = endpoint.IsDefaultPort ? endpoint.Host : $"{endpoint.Host}:{endpoint.Port}",
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
        };
        string authorization = SigV4.Authorization(
            method.Method, basePath + path, canonicalQuery, headers, payloadHash, now, region, accessKeyId, secretAccessKey);

        request.Headers.Add("x-amz-content-sha256", payloadHash);
        request.Headers.Add("x-amz-date", headers["x-amz-date"]);
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
        return await http.SendAsync(request, ct);
    }

    private static async Task EnsureAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        // Storage answers with an XML error naming its code, such as AccessDenied or NoSuchBucket.
        string body = await response.Content.ReadAsStringAsync(ct);
        string? code = null;
        try
        { code = (string?)XDocument.Parse(body).Root?.Element("Code"); }
        catch (System.Xml.XmlException) { /* An answer that isn't XML has no code: the status says it instead. */ }
        throw new HttpRequestException(
            $"Storage refused to {what}: {(int)response.StatusCode} {code ?? response.ReasonPhrase}", null, response.StatusCode);
    }
}

/// <summary>
/// AWS Signature Version 4, for a request to S3-compatible storage with its headers signed and its body's hash sent in
/// <c>x-amz-content-sha256</c>. Tested against AWS's own examples.
/// </summary>
public static class SigV4
{
    /// <param name="path">The path, already escaped as it is sent.</param>
    /// <param name="canonicalQuery">The query, from <see cref="CanonicalQuery"/>.</param>
    /// <param name="headers">The headers to sign, by lower-case name.</param>
    public static string Authorization(
        string method, string path, string canonicalQuery, SortedDictionary<string, string> headers, string payloadHash,
        DateTimeOffset at, string region, string accessKeyId, string secretAccessKey)
    {
        string signedHeaders = string.Join(';', headers.Keys);
        string canonicalRequest = string.Join('\n',
            method,
            path.Length == 0 ? "/" : path,
            canonicalQuery,
            string.Concat(headers.Select(h => $"{h.Key}:{h.Value.Trim()}\n")),
            signedHeaders,
            payloadHash);

        string day = at.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string scope = $"{day}/{region}/s3/aws4_request";
        string stringToSign = string.Join('\n',
            "AWS4-HMAC-SHA256",
            at.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
            scope,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        byte[] key = Encoding.UTF8.GetBytes("AWS4" + secretAccessKey);
        foreach (string? part in new[] { day, region, "s3", "aws4_request" })
        {
            key = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(part));
        }

        string signature = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(stringToSign)));

        return $"AWS4-HMAC-SHA256 Credential={accessKeyId}/{scope},SignedHeaders={signedHeaders},Signature={signature}";
    }

    /// <summary>The query as it is signed and sent: each name and value escaped, sorted by name.</summary>
    public static string CanonicalQuery(IEnumerable<(string Name, string Value)> query) => string.Join('&', query
        .Select(q => (Name: Escape(q.Name), Value: Escape(q.Value)))
        .OrderBy(q => q.Name, StringComparer.Ordinal)
        .ThenBy(q => q.Value, StringComparer.Ordinal)
        .Select(q => $"{q.Name}={q.Value}"));

    /// <summary>Escapes everything but unreserved characters, as Signature Version 4 asks, <c>/</c> included.</summary>
    public static string Escape(string text)
    {
        var escaped = new StringBuilder();
        foreach (byte b in Encoding.UTF8.GetBytes(text))
        {
            char c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~')
            {
                escaped.Append(c);
            }
            else
            {
                escaped.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return escaped.ToString();
    }
}
